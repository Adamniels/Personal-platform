using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using Dapper;

using DevFlow.Machines;

using PlatformData;

namespace DevFlow.Workers;

/// <summary>Who a worker's request is made by: its key's slot, that slot's project, and the
/// project's user, whom everything it does runs as.</summary>
/// <param name="ProjectId">The project of the slot the key was made for.</param>
/// <param name="UserId">The project's user.</param>
/// <param name="SlotId">The slot the key was made for, the place of one worker on one
/// machine.</param>
public sealed record WorkerCaller(Guid ProjectId, Guid UserId, Guid SlotId);

/// <summary>What asking for a slot's key came to. Classes rather than records, so the key has no
/// value equality that would compare it in ordinary time, see
/// <c>TheKeyIsComparedInConstantTime</c>.</summary>
public abstract class SlotKey
{
    private SlotKey()
    {
    }

    /// <summary>A new key, which replaced the slot's last.</summary>
    public sealed class Made(string key) : SlotKey
    {
        public string Key { get; } = key;
    }

    /// <summary>The slot is the machine's and is not wanted, so no worker is to start in it.</summary>
    public sealed class NotWanted : SlotKey;

    /// <summary>No slot by that id is the machine's: another machine's, another user's, or
    /// none.</summary>
    public sealed class NotFound : SlotKey;
}

/// <summary>
/// A slot's worker key: 32 random bytes from a cryptographic generator, written as <c>dfw_</c> and
/// their base64url, and stored only as the SHA-256 of that text. The machine program asks for one
/// each time it starts a worker in a slot of its machine; making one answers it once and replaces
/// the slot's last at once, and nothing lists one or shows it again. A presented key is found by
/// its hash, never compared with a stored value: the hash is looked up outside a user in
/// <c>worker_key_lookup</c>, the one thing that may be, and then confirmed against
/// <c>worker_keys</c> through the door as the project's user, so the lookup alone opens nothing.
/// See "Workers" in devflow/README.md and "Security decisions and accepted risks" in
/// devflow/docs/devflow-architecture.md.
/// </summary>
public sealed partial class WorkerKeys(UserDb database, TimeProvider time)
{
    /// <summary>What every key begins with, so one is recognised for what it is wherever it ends
    /// up, a scanner for leaked secrets among them.</summary>
    public const string Prefix = "dfw_";

    /// <summary>
    /// A new key for the machine's slot, replacing its last one at once, when the slot is the
    /// machine's and is wanted. The slot is taken for the rest of the transaction, so a sync that
    /// deletes it waits, and finds the key it then deletes with it. The key is in the answer and
    /// nowhere else: it is never logged, and only its hash is stored.
    /// </summary>
    public async Task<SlotKey> Make(MachineCaller machine, Guid slotId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var key = Prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        // Postgres keeps microseconds, so the time is stored as it will be read.
        var now = time.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        // As the machine's user, whom row level security holds to their own slots, and of the
        // machine's own slots alone.
        return await database.InUserTransaction<SlotKey>(machine.UserId, async transaction =>
        {
            var wanted = await transaction.Connection!.QuerySingleOrDefaultAsync<bool?>(new CommandDefinition(
                "SELECT wanted FROM worker_slots WHERE id = @slotId AND machine_id = @machineId FOR UPDATE",
                new { slotId, machine.MachineId },
                transaction,
                cancellationToken: cancellationToken));
            switch (wanted)
            {
                case null:
                    return new SlotKey.NotFound();
                case false:
                    return new SlotKey.NotWanted();
            }

            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO worker_keys (slot_id, project_id, user_id, key_hash, created_at)
                SELECT id, project_id, user_id, @hash, @now FROM worker_slots WHERE id = @slotId
                ON CONFLICT (slot_id) DO UPDATE SET key_hash = EXCLUDED.key_hash, created_at = EXCLUDED.created_at
                """,
                new { slotId, hash = Hash(key), now },
                transaction,
                cancellationToken: cancellationToken));
            return new SlotKey.Made(key);
        }, cancellationToken);
    }

    /// <summary>
    /// The slot, project and user <paramref name="presented"/> is the key of, or null when it is
    /// not a key, or not one any slot has now. Found by its hash, outside a user, and confirmed as that
    /// user, so a lookup row that does not agree with the user's own keys opens nothing.
    /// </summary>
    public async Task<WorkerCaller?> Find(string presented, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(presented);
        if (!Shape().IsMatch(presented))
        {
            return null;
        }

        var hash = Hash(presented);
        var target = await database.WithoutUser(transaction => transaction.Connection!.QuerySingleOrDefaultAsync<Target>(new CommandDefinition(
            "SELECT slot_id AS SlotId, project_id AS ProjectId, user_id AS UserId FROM worker_key_lookup WHERE key_hash = @hash",
            new { hash },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        if (target is null)
        {
            return null;
        }

        var confirmed = await database.InUserTransaction(target.UserId, transaction => transaction.Connection!.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM worker_keys WHERE slot_id = @slotId AND project_id = @projectId AND key_hash = @hash)",
            new { slotId = target.SlotId, projectId = target.ProjectId, hash },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return confirmed ? new WorkerCaller(target.ProjectId, target.UserId, target.SlotId) : null;
    }

    /// <summary>The SHA-256 of the key as written. The key is 256 random bits, so a plain hash is
    /// as strong as a slow one would be: there is nothing to guess.</summary>
    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    /// <summary><c>dfw_</c> and the base64url of 32 bytes, without padding, and nothing after it:
    /// <c>\z</c>, since <c>$</c> would let a trailing newline through.</summary>
    [GeneratedRegex(@"^dfw_[A-Za-z0-9_-]{43}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    private sealed record Target(Guid SlotId, Guid ProjectId, Guid UserId);
}