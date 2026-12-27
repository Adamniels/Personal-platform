using System.Text.RegularExpressions;

using Dapper;

using DevFlow.Machines;
using DevFlow.Placements;
using DevFlow.Workers;

using Npgsql;

using PlatformData;

namespace DevFlow.Copies;

/// <summary>A copy the caller's try slot is for, when its worker was built from its commit and its
/// one run is still to be handed out.</summary>
/// <param name="Id">The copy.</param>
/// <param name="Commit">The commit it runs, which its worker reported as its recipe version.</param>
/// <param name="Branch">Its feature's branch.</param>
/// <param name="Origin">Where people open it.</param>
public sealed record DueCopy(Guid Id, string Commit, string Branch, string Origin);

/// <summary>What a worker of a slot finds about copies when it asks for work.</summary>
public abstract record CopySlot
{
    private CopySlot()
    {
    }

    /// <summary>Its slot is no try slot: it asks as any worker does.</summary>
    public sealed record NotOne : CopySlot;

    /// <summary>Its slot is a try slot, with nothing for it: no copy, a copy already handed out, a
    /// worker built from another commit, or no origin yet.</summary>
    public sealed record NoneDue : CopySlot;

    /// <summary>Its slot is a try slot, and <paramref name="Copy"/> waits for its run.</summary>
    public sealed record Due(DueCopy Copy) : CopySlot;
}

/// <summary>
/// A copy running: the worker of its try slot, built from the copy's commit, is handed one job of
/// kind <see cref="Protocol.Job.Try"/>, on a run of that kind naming the copy; the copy is
/// <c>starting</c> once it is handed out, <c>up</c> once its worker says the project answers, and
/// ends with its run: <c>failed</c>, with why, when the project did not start, stopped by itself or
/// its worker went quiet; and when the copy ends first, closed or replaced, its run is asked to stop,
/// as "Stop now" asks, and ends <c>ended</c>. A copy's run is no work: it is in no card's story and
/// no usage, takes no fix round and makes no project wait. See "Trying a feature" in
/// devflow/README.md.
/// </summary>
public sealed partial class CopyStore
{
    /// <summary>The minutes a copy's run carries: the half hour a first start may take, and the two
    /// hours it is up. Its worker keeps it running until it is told to stop, whatever they say.</summary>
    public const int RunMinutes = 150;

    /// <summary>Why a copy ends when its worker went quiet.</summary>
    public const string WorkerLost = "Its worker stopped answering, so the copy was lost";

    /// <summary>Why a copy ends when its run ended without a reason, as a stop it was not asked
    /// for.</summary>
    public const string RunEndedAlone = "Its worker ended it without being asked to";

    /// <summary>
    /// Sets where the user's copy <paramref name="copyId"/> is opened, <paramref name="origin"/>, a
    /// scheme, <c>http</c> or <c>https</c>, and a host with an optional port and no path, while it has
    /// not ended: its job is handed out only once it has one. The machine's address sets it, the next
    /// card of "Try a feature before it is merged"; until then, a test does. False for no such copy
    /// not ended.
    /// </summary>
    public async Task<bool> Origin(Guid userId, Guid copyId, string origin, CancellationToken cancellationToken)
    {
        if (!IsOrigin(origin))
        {
            throw new ArgumentException("an origin is a scheme, http or https, and a host with an optional port, and no path", nameof(origin));
        }

        return await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "UPDATE copies SET origin = @origin WHERE id = @copyId AND ended_at IS NULL",
            new { copyId, origin },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken) > 0;
    }

    /// <summary>Whether <paramref name="origin"/> is an origin: <c>http</c> or <c>https</c>, a host
    /// and an optional port, no user, path, query or fragment, at most 200 characters.</summary>
    public static bool IsOrigin(string? origin) =>
        origin is { Length: > 0 and <= 200 } && OriginPattern().IsMatch(origin)
        && Uri.TryCreate(origin, UriKind.Absolute, out var parsed) && parsed.UserInfo.Length == 0 && parsed.AbsolutePath == "/";

    /// <summary>Where a copy opens once it is up: <paramref name="origin"/> with the path and query of
    /// the project's <paramref name="url"/>, so a project that answers under a path opens there.</summary>
    public static string Address(string origin, string url)
    {
        ArgumentNullException.ThrowIfNull(origin);
        var path = Uri.TryCreate(url, UriKind.Absolute, out var parsed) ? parsed.PathAndQuery : "/";
        return path == "/" ? origin : origin + path;
    }

    /// <summary>
    /// The machine of <paramref name="caller"/> took the key of its slot <paramref name="slotId"/>
    /// to start its worker: for a try slot, its copy, still <c>waiting</c>, is <c>building</c>.
    /// Nothing for any other slot.
    /// </summary>
    public async Task Building(MachineCaller caller, Guid slotId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        await database.InUserTransaction(caller.UserId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            UPDATE copies c SET state = 'building'
            FROM worker_slots s
            WHERE s.id = @slotId AND s.machine_id = @machineId AND s.kind = '{WorkerSlots.Try}' AND s.wanted
              AND c.project_id = s.project_id AND c.machine_id = s.machine_id AND c.ended_at IS NULL AND c.state = 'waiting'
            """,
            new { slotId, caller.MachineId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
    }

    /// <summary>
    /// What the worker <paramref name="workerId"/> of <paramref name="caller"/>'s slot finds: no try
    /// slot, a try slot with nothing for it, or the copy its slot is for, when that copy has an
    /// origin, its run has never been handed out and the worker was built from its commit, by the
    /// version it said hello with.
    /// </summary>
    public static async Task<CopySlot> For(UserDb database, WorkerCaller caller, Guid workerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(caller);
        return await database.InUserTransaction<CopySlot>(caller.UserId, async transaction =>
        {
            var kind = await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                "SELECT kind FROM worker_slots WHERE id = @slotId AND project_id = @projectId",
                new { slotId = caller.SlotId, projectId = caller.ProjectId },
                transaction,
                cancellationToken: cancellationToken));
            if (kind != WorkerSlots.Try)
            {
                return new CopySlot.NotOne();
            }

            var due = await transaction.Connection!.QuerySingleOrDefaultAsync<DueCopy>(new CommandDefinition(
                """
                SELECT c.id AS Id, c.commit AS Commit, coalesce(f.branch, '') AS Branch, c.origin AS Origin
                FROM copies c
                JOIN worker_slots s ON s.id = @slotId AND s.project_id = c.project_id AND s.machine_id = c.machine_id
                JOIN features f ON f.project_id = c.project_id AND f.id = c.feature_id
                JOIN workers w ON w.project_id = c.project_id AND w.id = @workerId AND w.recipe_version = c.commit
                WHERE c.project_id = @projectId AND c.ended_at IS NULL AND c.origin IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM runs r WHERE r.project_id = c.project_id AND r.copy_id = c.id)
                """,
                new { slotId = caller.SlotId, projectId = caller.ProjectId, workerId },
                transaction,
                cancellationToken: cancellationToken));
            return due is null ? new CopySlot.NoneDue() : new CopySlot.Due(due);
        }, cancellationToken);
    }

    /// <summary>
    /// Takes the run of <paramref name="copy"/> for the worker, inside
    /// <paramref name="transaction"/>, which runs as the project's user under its lock: a run of kind
    /// <see cref="Protocol.Job.Try"/> on the feature's branch, of the copy's commit, and the copy
    /// <c>starting</c> with the project's <paramref name="url"/>, only while it has not ended and has no
    /// run. The run's id, or null.
    /// </summary>
    internal static async Task<Guid?> Claim(NpgsqlTransaction transaction, Guid projectId, Guid userId, Guid workerId, DueCopy copy, string defaultBranch, string url, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(copy);
        var taken = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE copies SET state = 'starting', url = @url
            WHERE id = @copyId AND project_id = @projectId AND ended_at IS NULL AND commit = @commit
              AND NOT EXISTS (SELECT 1 FROM runs r WHERE r.project_id = @projectId AND r.copy_id = @copyId)
            """,
            new { copyId = copy.Id, projectId, copy.Commit, url },
            transaction,
            cancellationToken: cancellationToken));
        if (taken == 0)
        {
            return null;
        }

        var runId = Guid.CreateVersion7(now);
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO runs (id, project_id, user_id, worker_id, kind, branch, base, started_at, run_minutes, from_commit, copy_id)
            VALUES (@runId, @projectId, @userId, @workerId, '{Protocol.Job.Try}', @branch, @base, @now, {RunMinutes}, @commit, @copyId)
            """,
            new { runId, projectId, userId, workerId, branch = copy.Branch.Length > 0 ? copy.Branch : defaultBranch, @base = defaultBranch, now, copy.Commit, copyId = copy.Id },
            transaction,
            cancellationToken: cancellationToken));
        return runId;
    }

    /// <summary>
    /// The worker holding the copy's run <paramref name="runId"/> says its project answers: the copy
    /// is <c>up</c>, at its origin with the path of the project's url its run was handed out with,
    /// from now until <see cref="Lasts"/> later, when it was <c>starting</c>. As the user, through the
    /// door. False when the worker holds no such run under way.
    /// </summary>
    public static async Task<bool> Up(UserDb database, Guid userId, Guid projectId, Guid runId, Guid workerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction(userId, async transaction =>
        {
            var copy = await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid Id, string? Origin, string? Url)?>(new CommandDefinition(
                $"""
                SELECT c.id, c.origin, c.url FROM runs r JOIN copies c ON c.id = r.copy_id AND c.project_id = r.project_id
                WHERE r.id = @runId AND r.project_id = @projectId AND r.worker_id = @workerId AND r.kind = '{Protocol.Job.Try}' AND r.finished_at IS NULL
                FOR UPDATE OF c
                """,
                new { runId, projectId, workerId },
                transaction,
                cancellationToken: cancellationToken));
            if (copy is not { Origin: { } origin, Url: { } url } found)
            {
                return false;
            }

            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE copies SET state = 'up', address = @address, up_at = @now, close_at = @closeAt
                WHERE id = @copyId AND ended_at IS NULL AND state = 'starting'
                """,
                new { copyId = found.Id, address = Address(origin, url), now, closeAt = now + Lasts },
                transaction,
                cancellationToken: cancellationToken));
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Ends the copy's run <paramref name="runId"/> by its worker's result, inside the transaction
    /// that records it, under the project's lock: <c>ended</c> when it stopped as it was told,
    /// <c>failed</c> with the worker's reason otherwise, the project not starting or stopping by
    /// itself. A copy not ended yet ends with it, failed with that reason, or failed with
    /// <see cref="RunEndedAlone"/> for a stop it was not asked for, and gives its place back. No
    /// usage, no wait and no card.
    /// </summary>
    internal static async Task RunEnded(NpgsqlTransaction transaction, Guid projectId, Guid runId, bool stopped, string? reason, long durationMs, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var why = stopped ? null : Problem(reason ?? RunEndedAlone);
        var copyId = await transaction.Connection!.QuerySingleAsync<Guid>(new CommandDefinition(
            """
            UPDATE runs SET finished_at = @now, result = @result, reason = @why, duration_ms = @durationMs, usage = '{}'::jsonb
            WHERE id = @runId AND project_id = @projectId
            RETURNING copy_id
            """,
            new { runId, projectId, now, result = stopped ? "ended" : "failed", why, durationMs },
            transaction,
            cancellationToken: cancellationToken));
        await EndIn(transaction, copyId, projectId, CopyStates.Failed, why ?? RunEndedAlone, now, cancellationToken);
    }

    /// <summary>Inside the sweep of lost runs, under the project's lock: the copy of the lost run
    /// <paramref name="runId"/>, when it has not ended, ends failed with <see cref="WorkerLost"/>
    /// and gives its place back.</summary>
    internal static async Task RunLost(NpgsqlTransaction transaction, Guid projectId, Guid runId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var copyId = await transaction.Connection!.QuerySingleAsync<Guid>(new CommandDefinition(
            "SELECT copy_id FROM runs WHERE id = @runId AND project_id = @projectId",
            new { runId, projectId },
            transaction,
            cancellationToken: cancellationToken));
        await EndIn(transaction, copyId, projectId, CopyStates.Failed, WorkerLost, now, cancellationToken);
    }

    /// <summary>
    /// The machine of <paramref name="caller"/> could not build the image of the copy
    /// <paramref name="copyId"/>, for <paramref name="output"/>, the build's last lines: the copy,
    /// not ended, ends failed with their end, and gives its place back. Only a copy on that machine;
    /// one already ended keeps how it ended. False for no such copy on the machine.
    /// </summary>
    public async Task<bool> BuildFailed(MachineCaller caller, Guid copyId, string output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(output);
        var now = Now();
        return await database.InUserTransaction(caller.UserId, async transaction =>
        {
            await LockAll(transaction, cancellationToken);
            var projectId = await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                "SELECT project_id FROM copies WHERE id = @copyId AND machine_id = @machineId",
                new { copyId, caller.MachineId },
                transaction,
                cancellationToken: cancellationToken));
            if (projectId is not { } project)
            {
                return false;
            }

            await EndIn(transaction, copyId, project, CopyStates.Failed, Problem($"Its image did not build: {output.Trim()}"), now, cancellationToken);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// The machine of <paramref name="caller"/> says the Tailscale node beside the copy
    /// <paramref name="copyId"/> failed, for <paramref name="reason"/>, in words with its last lines:
    /// the copy, not ended, ends failed with it, and gives its place back. Only a copy on that
    /// machine; one already ended keeps how it ended. False for no such copy on the machine.
    /// </summary>
    public async Task<bool> NodeFailed(MachineCaller caller, Guid copyId, string reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(reason);
        var now = Now();
        return await database.InUserTransaction(caller.UserId, async transaction =>
        {
            await LockAll(transaction, cancellationToken);
            var projectId = await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                "SELECT project_id FROM copies WHERE id = @copyId AND machine_id = @machineId",
                new { copyId, caller.MachineId },
                transaction,
                cancellationToken: cancellationToken));
            if (projectId is not { } project)
            {
                return false;
            }

            await EndIn(transaction, copyId, project, CopyStates.Failed, Problem(reason), now, cancellationToken);
            return true;
        }, cancellationToken);
    }

    /// <summary>Ends the user's copy <paramref name="copyId"/>, not handed out, failed with
    /// <paramref name="why"/>: its commit's <c>.devflow/project.json</c> is missing or not valid, or
    /// has nothing to start, which starting it again finds the same. Gives its place back.</summary>
    public async Task Unusable(Guid userId, Guid copyId, string why, CancellationToken cancellationToken)
    {
        var now = Now();
        await database.InUserTransaction(userId, async transaction =>
        {
            await LockAll(transaction, cancellationToken);
            if (await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                    "SELECT project_id FROM copies WHERE id = @copyId AND ended_at IS NULL",
                    new { copyId },
                    transaction,
                    cancellationToken: cancellationToken)) is { } projectId)
            {
                await EndIn(transaction, copyId, projectId, CopyStates.Failed, Problem(why), now, cancellationToken);
            }

            return 0;
        }, cancellationToken);
    }

    /// <summary>A copy's problem, at most 500 characters, as the table keeps it: a longer one keeps
    /// its start, where it says what failed, and its end, the last lines, with an ellipsis
    /// between.</summary>
    internal static string Problem(string why)
    {
        ArgumentNullException.ThrowIfNull(why);
        var text = why.Trim().Length == 0 ? RunEndedAlone : why.Trim();
        const int Most = 500;
        return text.Length <= Most ? text : text[..120] + "…" + text[^(Most - 121)..];
    }

    [GeneratedRegex(@"^https?://[^/\s?#@]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex OriginPattern();
}