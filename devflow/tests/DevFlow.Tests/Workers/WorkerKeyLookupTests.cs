using Dapper;

using DevFlow.Settings;

using Npgsql;

using PlatformData;
using PlatformData.Testing;

using ReadingSupport = DevFlow.Tests.Reading.Reading;

namespace DevFlow.Tests.Workers;

/// <summary>
/// The tables of migrations 0007 and 0067: <c>worker_keys</c>, a slot's key, tied to its slot,
/// the slot's project and their user by one foreign key, and <c>workers</c>, tied to their
/// project's user, both guarded like every table; and <c>worker_key_lookup</c>, the second table
/// Dev flow leaves without row level security, which leads a worker's key, as its hash, to its
/// slot, project and user. A trigger on <c>worker_keys</c> keeps it, and the app role reads it and
/// never writes it, as <c>poll_targets</c>. See "Security
/// decisions and accepted risks" in devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class WorkerKeyLookupTests
{
    private static readonly Guid Alice = Guid.Parse("0190a8f0-0000-7000-8000-00000000a11c");
    private static readonly Guid Bob = Guid.Parse("0190a8f0-0000-7000-8000-000000000b0b");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AKeyIsLookedUpUntilItIsReplacedOrItsSlotGoes()
    {
        await using var database = await Databases.DevFlow.Migrated(Ct);
        await using var door = await Door(database);
        var project = await ReadingSupport.InsertProject(door, Alice);
        var slot = await InsertSlot(door, Alice, project);
        var first = Hash(1);

        await PutKey(door, Alice, slot, first);
        Assert.Equal([(Hex(first), slot, project, Alice)], await Lookup(database));

        // Replaced: only the new hash leads anywhere.
        var second = Hash(2);
        await PutKey(door, Alice, slot, second);
        Assert.Equal([(Hex(second), slot, project, Alice)], await Lookup(database));

        // The slot gone, as a sync deletes it: its key goes with it, and its lookup with the key.
        await door.InUserTransaction(Alice, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "DELETE FROM worker_slots WHERE id = @slot", new { slot }, transaction, cancellationToken: Ct)), Ct);
        Assert.Empty(await Lookup(database));

        // So does the project's, when the project is disconnected.
        var again = await InsertSlot(door, Alice, project);
        await PutKey(door, Alice, again, Hash(3));
        await door.InUserTransaction(Alice, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "DELETE FROM projects WHERE id = @project", new { project }, transaction, cancellationToken: Ct)), Ct);
        Assert.Empty(await Lookup(database));
    }

    [Fact]
    public async Task TheLookupHoldsOnlyTheHashTheSlotTheProjectAndTheUser()
    {
        await using var database = await Databases.DevFlow.Migrated(Ct);
        await using var admin = await database.OpenAdmin(Ct);

        var columns = await admin.QueryAsync<(string, string, string)>(new CommandDefinition(
            """
            SELECT column_name, data_type, is_nullable FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'worker_key_lookup' ORDER BY column_name
            """,
            cancellationToken: Ct));
        Assert.Equal([("key_hash", "bytea", "NO"), ("project_id", "uuid", "NO"), ("slot_id", "uuid", "NO"), ("user_id", "uuid", "NO")], columns);
    }

    [Fact]
    public async Task TheAppRoleReadsTheLookupAndCannotWriteIt()
    {
        await using var database = await Databases.DevFlow.Migrated(Ct);
        await using var door = await Door(database);
        var project = await ReadingSupport.InsertProject(door, Alice);
        await PutKey(door, Alice, await InsertSlot(door, Alice, project), Hash(1));

        foreach (var sql in new[]
        {
            "INSERT INTO worker_key_lookup (key_hash, slot_id, project_id, user_id) VALUES (@hash, gen_random_uuid(), gen_random_uuid(), @bob)",
            "UPDATE worker_key_lookup SET user_id = @bob",
            "DELETE FROM worker_key_lookup",
            "TRUNCATE worker_key_lookup",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => door.InUserTransaction(Alice, transaction =>
                transaction.Connection!.ExecuteAsync(new CommandDefinition(sql, new { bob = Bob, hash = Hash(9) }, transaction, cancellationToken: Ct)), Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
            refused = await Assert.ThrowsAsync<PostgresException>(() => door.WithoutUser(transaction =>
                transaction.Connection!.ExecuteAsync(new CommandDefinition(sql, new { bob = Bob, hash = Hash(9) }, transaction, cancellationToken: Ct)), Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        // Read without a user, as a worker's request does, while the keys themselves stay closed.
        Assert.Equal([project], await door.WithoutUser(transaction => transaction.Connection!.QueryAsync<Guid>(new CommandDefinition(
            "SELECT project_id FROM worker_key_lookup WHERE key_hash = @hash", new { hash = Hash(1) }, transaction, cancellationToken: Ct)), Ct));
        Assert.Equal(0, await door.WithoutUser(transaction => transaction.Connection!.QuerySingleAsync<long>(new CommandDefinition(
            "SELECT count(*) FROM worker_keys", transaction: transaction, cancellationToken: Ct)), Ct));
        await using var app = await database.OpenApp(Ct);
        Assert.Equal("devflow_owner", await app.QuerySingleAsync<string>(new CommandDefinition(
            "SELECT pg_get_userbyid(proowner) FROM pg_proc WHERE proname = 'sync_worker_key_lookup'", cancellationToken: Ct)));
    }

    [Fact]
    public async Task AKeyOrAWorkerCannotNameAnotherUsersProjectOrSlot()
    {
        await using var database = await Databases.DevFlow.Migrated(Ct);
        await using var door = await Door(database);
        var bobs = await ReadingSupport.InsertProject(door, Bob);
        var bobsSlot = await InsertSlot(door, Bob, bobs);
        var alices = await ReadingSupport.InsertProject(door, Alice);

        // As Alice, naming Bob's slot or project as hers, or her own project with Bob's slot: the
        // foreign keys on the slot, its project and their user refuse it, whatever row level
        // security lets through.
        foreach (var sql in new[]
        {
            "INSERT INTO worker_keys (slot_id, project_id, user_id, key_hash, created_at) VALUES (@bobsSlot, @bobs, @alice, @hash, now())",
            "INSERT INTO worker_keys (slot_id, project_id, user_id, key_hash, created_at) VALUES (@bobsSlot, @alices, @alice, @hash, now())",
            """
            INSERT INTO workers (project_id, id, user_id, name, recipe_version, base_image, first_seen_at, last_seen_at)
            VALUES (@bobs, gen_random_uuid(), @alice, 'w', '3', 'b', now(), now())
            """,
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => door.InUserTransaction(Alice, transaction =>
                transaction.Connection!.ExecuteAsync(new CommandDefinition(sql, new { bobs, bobsSlot, alices, alice = Alice, hash = Hash(1) }, transaction, cancellationToken: Ct)), Ct));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);
        }

        Assert.Empty(await Lookup(database));
    }

    private static Task<UserDb> Door(TestDatabase database) =>
        UserDb.Open(DevFlowSettings.Service, database.App(), DevFlowSettings.AppDatabaseUrl, Ct);

    private static byte[] Hash(byte seed) => [.. Enumerable.Repeat(seed, 32)];

    /// <summary>A machine of the user's and a wanted worker slot of the project on it, as
    /// placing the project makes one. Answers the slot.</summary>
    private static Task<Guid> InsertSlot(UserDb door, Guid user, Guid project) =>
        door.InUserTransaction(user, transaction => transaction.Connection!.QuerySingleAsync<Guid>(new CommandDefinition(
            """
            WITH machine AS (
                INSERT INTO machines (id, user_id, name, os, arch, first_seen_at, last_seen_at)
                VALUES (gen_random_uuid(), @user, 'mac-mini', 'macos', 'arm64', now(), now())
                RETURNING id)
            INSERT INTO worker_slots (id, project_id, machine_id, user_id, kind, number, wanted)
            SELECT gen_random_uuid(), @project, machine.id, @user, 'worker', 1, true FROM machine
            RETURNING id
            """,
            new { project, user },
            transaction,
            cancellationToken: Ct)), Ct);

    private static Task<int> PutKey(UserDb door, Guid user, Guid slot, byte[] hash) =>
        door.InUserTransaction(user, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO worker_keys (slot_id, project_id, user_id, key_hash, created_at)
            SELECT id, project_id, user_id, @hash, now() FROM worker_slots WHERE id = @slot
            ON CONFLICT (slot_id) DO UPDATE SET key_hash = EXCLUDED.key_hash, created_at = EXCLUDED.created_at
            """,
            new { slot, hash },
            transaction,
            cancellationToken: Ct)), Ct);

    /// <summary>The lookup's rows, each hash in lowercase hex.</summary>
    private static async Task<List<(string, Guid, Guid, Guid)>> Lookup(TestDatabase database)
    {
        await using var admin = await database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<(string, Guid, Guid, Guid)>(new CommandDefinition(
            "SELECT encode(key_hash, 'hex'), slot_id, project_id, user_id FROM worker_key_lookup ORDER BY slot_id", cancellationToken: Ct))];
    }

    private static string Hex(byte[] hash) => Convert.ToHexStringLower(hash);
}