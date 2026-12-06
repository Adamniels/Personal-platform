using Dapper;

using Npgsql;

using PlatformData.Testing;

namespace DevFlow.Tests.Cards;

/// <summary>
/// A change to a card's or a feature's row made on a connection of its own and held open, so a read
/// that stores meanwhile has already seen the row as it was and then waits on its lock. It commits
/// only once Postgres shows another backend waiting on a lock this one holds, so the interleaving is
/// forced rather than timed: the read's select sees the old row, its write meets the new one.
/// </summary>
internal sealed class HeldChange : IAsyncDisposable
{
    /// <summary>How long the store has to reach the held row before the test fails rather than
    /// hangs.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly TestDatabase database;
    private readonly NpgsqlConnection connection;
    private readonly NpgsqlTransaction transaction;
    private readonly int pid;

    private HeldChange(TestDatabase database, NpgsqlConnection connection, NpgsqlTransaction transaction, int pid)
    {
        this.database = database;
        this.connection = connection;
        this.transaction = transaction;
        this.pid = pid;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Runs <paramref name="sql"/> as the superuser in a transaction left open.</summary>
    public static async Task<HeldChange> Make(TestDatabase database, string sql, object parameters)
    {
        ArgumentNullException.ThrowIfNull(database);
        var connection = await database.OpenAdmin(Ct);
        var pid = await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT pg_backend_pid()", cancellationToken: Ct));
        var transaction = await connection.BeginTransactionAsync(Ct);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction, cancellationToken: Ct));
        return new HeldChange(database, connection, transaction, pid);
    }

    /// <summary>
    /// Starts <paramref name="store"/>, commits the change once a backend waits on a lock it holds,
    /// and waits for the store to end. Fails when the store ends without having waited, which means
    /// it never met the held row, or when it does not reach it in time.
    /// </summary>
    public async Task CommitOnceWaitedOn(Func<Task> store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var running = Task.Run(store, Ct);
        var deadline = DateTime.UtcNow + Patience;

        // pg_stat_activity is a snapshot per transaction, so it is watched from a connection of its
        // own, each look in a transaction of its own.
        await using var watcher = await database.OpenAdmin(Ct);
        while (!await WaitedOn(watcher))
        {
            if (running.IsCompleted)
            {
                await running;
                Assert.Fail("The store ended without waiting on the held row");
            }

            if (DateTime.UtcNow > deadline)
            {
                await transaction.RollbackAsync(Ct);
                await running;
                Assert.Fail($"The store did not wait on the held row within {Patience}");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
        }

        await transaction.CommitAsync(Ct);
        await running;
    }

    private Task<bool> WaitedOn(NpgsqlConnection watcher) =>
        watcher.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND @pid = ANY (pg_blocking_pids(pid)))",
            new { pid },
            cancellationToken: Ct));

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        await connection.DisposeAsync();
    }
}