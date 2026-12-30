using System.Globalization;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Link;
using DevFlow.Machines;
using DevFlow.Placements;
using DevFlow.Setup;

using Npgsql;

using PlatformData;

namespace DevFlow.Copies;

/// <summary>The states of a copy, as names, never words.</summary>
public static class CopyStates
{
    /// <summary>Waiting for its place, or for its machine to begin it.</summary>
    public const string Waiting = "waiting";

    /// <summary>Its machine builds it.</summary>
    public const string Building = "building";

    /// <summary>Its machine starts it.</summary>
    public const string Starting = "starting";

    /// <summary>It runs, at its address.</summary>
    public const string Up = "up";

    /// <summary>It could not be built or started, and says why.</summary>
    public const string Failed = "failed";

    /// <summary>Closed, or ended with its machine.</summary>
    public const string Ended = "ended";

    /// <summary>The order a copy moves through before it is up.</summary>
    public static readonly IReadOnlyList<string> Forward = [Waiting, Building, Starting, Up];
}

/// <summary>A copy of a feature, as <c>GET /devflow/api/copy</c> answers it.</summary>
/// <param name="Id">The copy.</param>
/// <param name="ProjectId">Its project.</param>
/// <param name="Project">Its project's repository's name.</param>
/// <param name="Feature">Its feature's number, the parent issue's.</param>
/// <param name="FeatureTitle">Its feature's title as it was picked.</param>
/// <param name="Commit">The commit it is of, which never moves.</param>
/// <param name="Machine">The name of the machine chosen for it, null once that was removed.</param>
/// <param name="Borrows">Whether it takes the place of one of its project's workers, lent to it,
/// since no machine had room beside them.</param>
/// <param name="WaitsForPlace">Whether it waits for the worker it borrows from to finish its card
/// and be gone.</param>
/// <param name="State">One of <see cref="CopyStates"/>.</param>
/// <param name="Address">Where it opens, once it is up; null before.</param>
/// <param name="Problem">Why it failed, or why it ended when it was not closed; null
/// otherwise.</param>
/// <param name="AskedAt">When it was asked for.</param>
/// <param name="UpAt">When it was up, null before.</param>
/// <param name="CloseAt">When it closes by itself, from when it was up; null before.</param>
/// <param name="EndedAt">When it failed or ended, null while it holds its place.</param>
/// <param name="CommitTitle">The first line of its commit's message, null when the code host did not
/// answer it.</param>
/// <param name="CommitAt">When its commit was committed, null with no title.</param>
/// <param name="Login">The made up account its project's start creates, from the commit's
/// <c>.devflow/project.json</c>, null for a project that names none.</param>
/// <param name="LatestCloseAt">The latest it may close, <see cref="CopyStore.LastsAtMost"/> after it
/// was up, however much more time is given; null before.</param>
public sealed record Copy(
    Guid Id,
    Guid ProjectId,
    string Project,
    int Feature,
    string FeatureTitle,
    string Commit,
    string? Machine,
    bool Borrows,
    bool WaitsForPlace,
    string State,
    string? Address,
    string? Problem,
    DateTimeOffset AskedAt,
    DateTimeOffset? UpAt,
    DateTimeOffset? CloseAt,
    DateTimeOffset? EndedAt,
    string? CommitTitle = null,
    DateTimeOffset? CommitAt = null,
    ProjectLogin? Login = null,
    DateTimeOffset? LatestCloseAt = null);

/// <summary>What a feature to try is, before a place is looked for.</summary>
public abstract record CopyTarget
{
    private CopyTarget()
    {
    }

    /// <summary>The feature can be tried: its repository, its row and the commit its branch is at as
    /// Dev flow last recorded it.</summary>
    public sealed record Found(Repository Repository, Guid FeatureId, string Commit) : CopyTarget;

    /// <summary>The user has no such project.</summary>
    public sealed record NoProject : CopyTarget;

    /// <summary>The project has no such feature.</summary>
    public sealed record NoFeature : CopyTarget;

    /// <summary>The feature cannot be tried, for <paramref name="Why"/>.</summary>
    public sealed record NotTryable(string Why) : CopyTarget;
}

/// <summary>What asking for a copy came to.</summary>
public abstract record CopyAsked
{
    private CopyAsked()
    {
    }

    /// <summary>The user's copy: made now, or the one they had of the same feature at the same
    /// commit, when <paramref name="Made"/> is false.</summary>
    public sealed record Asked(Copy Copy, bool Made) : CopyAsked;

    /// <summary>No machine has a place for it, for <paramref name="Why"/>; nothing changed, the
    /// copy the user had among it.</summary>
    public sealed record NoPlace(string Why) : CopyAsked;

    /// <summary>The user has no such project, or it has no such feature any more.</summary>
    public sealed record NoProject : CopyAsked;
}

/// <summary>What moving a copy to a state came to.</summary>
public enum CopyMoved
{
    /// <summary>Moved.</summary>
    Moved,

    /// <summary>The user has no such copy.</summary>
    NoCopy,

    /// <summary>It has ended, or the state is not one it moves to from where it is.</summary>
    NotNow,
}

/// <summary>
/// Copies of a feature, to try it before it is merged, through the door as the user: one at a time
/// for each user, of a feature's branch at the commit Dev flow last recorded it at, on a machine
/// with room, chosen once. Memory decides: what a copy needs is its project's memory per worker, and
/// what a machine has is Docker's memory less what is placed there, every wanted slot, and less
/// what it keeps free. The choice, among machines online: the one with the most room, also one with
/// no worker; else, on one where the project has a worker, that worker's place, an idle one's
/// before a busy one's, lent to the copy; else none, saying what is missing. A lent worker slot is
/// not wanted while it is lent, so its worker finishes the card it holds and its machine removes
/// it, and the copy's own slot is wanted once that worker is gone; when the copy ends, the slot is
/// wanted again as its placement says. A copy is not work: no pause, schedule, budget or limit
/// holds it, and it counts in none. Every change takes the user's projects first, as removing a
/// machine does, so two askings at once follow one another. See "Trying a feature" in
/// devflow/README.md.
/// </summary>
public sealed partial class CopyStore(UserDb database, TimeProvider time)
{
    /// <summary>How long a copy is up before it closes by itself.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromHours(2);

    /// <summary>How much later "Keep it two more hours" moves its end.</summary>
    public static readonly TimeSpan MoreTime = TimeSpan.FromHours(2);

    /// <summary>The longest a copy is open after it was up, however much more time is given.</summary>
    public static readonly TimeSpan LastsAtMost = TimeSpan.FromHours(8);

    /// <summary>A gigabyte as the Machines page counts memory, 2^30 bytes.</summary>
    public const long Gigabyte = 1L << 30;

    /// <summary>Why a copy ends when its machine is removed.</summary>
    public const string MachineRemoved = "Its machine was removed";

    /// <summary>The feature <paramref name="number"/> of the user's project, when it can be tried:
    /// it has a branch with something on it, the commit its watch last recorded differing from the
    /// one it was made at, and is neither merged nor closed.</summary>
    public async Task<CopyTarget> Target(Guid userId, Guid projectId, int number, CancellationToken cancellationToken) =>
        await database.InUserTransaction<CopyTarget>(userId, async transaction =>
        {
            var project = await transaction.Connection!.QuerySingleOrDefaultAsync<ProjectRow>(new CommandDefinition(
                "SELECT installation_id AS Installation, repository_id AS RepositoryId, owner AS Owner, name AS Name FROM projects WHERE id = @projectId",
                new { projectId },
                transaction,
                cancellationToken: cancellationToken));
            if (project is null)
            {
                return new CopyTarget.NoProject();
            }

            var feature = await transaction.Connection!.QuerySingleOrDefaultAsync<FeatureRow>(new CommandDefinition(
                $"""
                SELECT features.id AS Id, features.state AS State, features.branch AS Branch, features.branch_base_commit AS Base,
                       {Jobs.JobStore.FeatureHeadOf} AS Head
                FROM features WHERE features.project_id = @projectId AND features.number = @number
                """,
                new { projectId, number },
                transaction,
                cancellationToken: cancellationToken));
            return feature switch
            {
                null => new CopyTarget.NoFeature(),
                { State: "merged" } => new CopyTarget.NotTryable("It is merged already"),
                { State: "closed" or "ignored" } => new CopyTarget.NotTryable("It is closed"),
                { Branch: null } or { Base: null } or { Head: null } => new CopyTarget.NotTryable("It has no branch yet"),
                _ when feature.Head == feature.Base => new CopyTarget.NotTryable("Its branch has nothing on it yet"),
                _ => new CopyTarget.Found(new Repository(project.Installation, project.RepositoryId, project.Owner, project.Name), feature.Id, feature.Head!),
            };
        }, cancellationToken);

    /// <summary>
    /// Asks for a copy of the user's feature <paramref name="featureId"/> at
    /// <paramref name="commit"/>: the copy they have of it at that commit, or a new one, which ends
    /// the one they had, of any of their projects, and takes a place: on the machine with the most
    /// room, or in a worker's place lent to it; or, for the copy they have of the same feature at
    /// another commit, started again, the place that copy had, on the same machine while it is online. With no place,
    /// nothing changes and why is said. The
    /// user's projects are taken first, so two askings at once follow one another and make one
    /// copy. A new copy keeps <paramref name="url"/>, where its commit's project answers inside its
    /// container, which the Tailscale node beside it serves, and to show once it is up the
    /// made up account <paramref name="login"/> its project's start creates and the commit's
    /// <paramref name="summary"/>, its title and age, each null when not known.
    /// </summary>
    public async Task<CopyAsked> Ask(
        Guid userId, Guid projectId, Guid featureId, string commit, CancellationToken cancellationToken, string? url = null, ProjectLogin? login = null, CommitSummary? summary = null)
    {
        var now = Now();
        return await database.InUserTransaction<CopyAsked>(userId, async transaction =>
        {
            await LockAll(transaction, cancellationToken);
            var project = await transaction.Connection!.QuerySingleOrDefaultAsync<(string Name, int Memory)?>(new CommandDefinition(
                """
                SELECT p.name, coalesce(ps.worker_memory_gb, @memory)
                FROM projects p JOIN features f ON f.project_id = p.id AND f.id = @featureId
                LEFT JOIN project_settings ps ON ps.project_id = p.id
                WHERE p.id = @projectId
                """,
                new { projectId, featureId, memory = Projects.WorkerMemory.Default },
                transaction,
                cancellationToken: cancellationToken));
            if (project is not { } found)
            {
                return new CopyAsked.NoProject();
            }

            var current = await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid Id, Guid ProjectId, Guid FeatureId, string Commit)?>(new CommandDefinition(
                "SELECT id, project_id, feature_id, commit FROM copies WHERE ended_at IS NULL",
                transaction: transaction,
                cancellationToken: cancellationToken));
            if (current is { } same && same.FeatureId == featureId && same.Commit == commit)
            {
                return new CopyAsked.Asked((await ReadIn(transaction, same.Id, cancellationToken))!, Made: false);
            }

            Guid machine;
            Guid? slot;
            DateTimeOffset? placeFreeAt = null;

            // Started again with the newest commit of the same feature: the new copy takes the
            // place of the one it replaces, its machine and any worker's place it borrows, as free
            // as it was, and its time starts anew once it is up. Only while that machine is online:
            // one that is gone would keep the new copy waiting, so it is placed anew instead.
            var kept = current is { } replaced && replaced.FeatureId == featureId
                ? await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid Machine, Guid? Slot, DateTime? FreeAt)?>(new CommandDefinition(
                    """
                    SELECT c.machine_id, c.slot_id, c.place_free_at
                    FROM copies c JOIN machines m ON m.id = c.machine_id
                    WHERE c.id = @id AND m.last_seen_at > @since
                    """,
                    new { id = replaced.Id, since = now - MachineStore.OnlineFor },
                    transaction,
                    cancellationToken: cancellationToken))
                : null;
            if (current is { } again && kept is { } keeps)
            {
                (machine, slot, placeFreeAt) = (keeps.Machine, keeps.Slot, Utc(keeps.FreeAt));
                await EndIn(transaction, again.Id, again.ProjectId, CopyStates.Ended, null, now, cancellationToken, sync: false);
            }
            else
            {
                // The copy the user had ends before a place is looked for, so its own place counts
                // as free; with no place for the new one, it is kept as it was.
                await transaction.SaveAsync("ask", cancellationToken);
                if (current is { } before)
                {
                    await EndIn(transaction, before.Id, before.ProjectId, CopyStates.Ended, null, now, cancellationToken);
                }

                var place = await Choose(transaction, projectId, found.Name, found.Memory, cancellationToken);
                if (place is Place.None { Why: var why })
                {
                    await transaction.RollbackAsync("ask", cancellationToken);
                    return new CopyAsked.NoPlace(why);
                }

                (machine, slot) = place switch
                {
                    Place.Beside beside => (beside.Machine, (Guid?)null),
                    Place.Borrow borrow => (borrow.Machine, (Guid?)borrow.Slot),
                    _ => throw new InvalidOperationException("a place of no known kind"),
                };
            }

            var id = Guid.CreateVersion7(now);
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO copies (id, project_id, user_id, feature_id, commit, machine_id, slot_id, place_free_at, state, asked_at, url,
                                    commit_title, commit_at, login_user, login_password)
                SELECT @id, p.id, p.user_id, @featureId, @commit, @machine, @slot, @placeFreeAt, 'waiting', @now, @url,
                       @title, @at, @user, @password
                FROM projects p WHERE p.id = @projectId
                """,
                new
                {
                    id,
                    projectId,
                    featureId,
                    commit,
                    machine,
                    slot,
                    placeFreeAt,
                    now,
                    url = string.IsNullOrWhiteSpace(url) ? null : url,
                    title = summary is { Title: { Length: > 0 } title } ? (title.Length > 500 ? title[..500] : title) : null,
                    at = summary?.At,
                    user = login?.User,
                    password = login?.Password,
                },
                transaction,
                cancellationToken: cancellationToken));
            await WorkerSlots.Sync(transaction, projectId, cancellationToken);
            return new CopyAsked.Asked((await ReadIn(transaction, id, cancellationToken))!, Made: true);
        }, cancellationToken);
    }

    /// <summary>The user's newest copy, whatever its state, or null when they never asked for
    /// one.</summary>
    public async Task<Copy?> Read(Guid userId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, async transaction =>
        {
            var id = await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                "SELECT id FROM copies ORDER BY ended_at IS NULL DESC, asked DESC LIMIT 1",
                transaction: transaction,
                cancellationToken: cancellationToken));
            return id is { } found ? await ReadIn(transaction, found, cancellationToken) : null;
        }, cancellationToken);

    /// <summary>Closes the user's copy that has not ended, giving its place back; false when they
    /// have none.</summary>
    public async Task<bool> Close(Guid userId, CancellationToken cancellationToken)
    {
        var now = Now();
        return await database.InUserTransaction(userId, async transaction =>
        {
            await LockAll(transaction, cancellationToken);
            var current = await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid Id, Guid ProjectId)?>(new CommandDefinition(
                "SELECT id, project_id FROM copies WHERE ended_at IS NULL",
                transaction: transaction,
                cancellationToken: cancellationToken));
            if (current is not { } open)
            {
                return false;
            }

            await EndIn(transaction, open.Id, open.ProjectId, CopyStates.Ended, null, now, cancellationToken);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Moves the user's copy <paramref name="copyId"/> on, as its machine and its worker report it:
    /// forward through <see cref="CopyStates.Forward"/>, up only with <paramref name="address"/>,
    /// from now, or from <paramref name="upAt"/> when it is given, until <see cref="Lasts"/> later; or
    /// <see cref="CopyStates.Failed"/> with <paramref name="problem"/> from any state before it ends,
    /// which gives its place back. The fake's machine and worker move it so until the real ones do,
    /// and a test of its end gives it an earlier <paramref name="upAt"/>.
    /// </summary>
    public async Task<CopyMoved> Move(Guid userId, Guid copyId, string state, string? address, string? problem, CancellationToken cancellationToken, DateTimeOffset? upAt = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var now = Now();
        var up = upAt is { } given ? given.AddTicks(-(given.Ticks % 10)) : now;
        return await database.InUserTransaction(userId, async transaction =>
        {
            await LockAll(transaction, cancellationToken);
            var copy = await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid ProjectId, string State, DateTime? EndedAt)?>(new CommandDefinition(
                "SELECT project_id, state, ended_at FROM copies WHERE id = @copyId",
                new { copyId },
                transaction,
                cancellationToken: cancellationToken));
            if (copy is not { } found)
            {
                return CopyMoved.NoCopy;
            }

            if (found.EndedAt is not null)
            {
                return CopyMoved.NotNow;
            }

            if (state == CopyStates.Failed)
            {
                if (string.IsNullOrWhiteSpace(problem))
                {
                    return CopyMoved.NotNow;
                }

                await EndIn(transaction, copyId, found.ProjectId, CopyStates.Failed, problem, now, cancellationToken);
                return CopyMoved.Moved;
            }

            var from = CopyStates.Forward.ToList().IndexOf(found.State);
            var to = CopyStates.Forward.ToList().IndexOf(state);
            if (to <= from || (state == CopyStates.Up && string.IsNullOrWhiteSpace(address)))
            {
                return CopyMoved.NotNow;
            }

            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE copies SET state = @state,
                    address = CASE WHEN @state = 'up' THEN @address ELSE address END,
                    up_at = CASE WHEN @state = 'up' THEN @now ELSE up_at END,
                    close_at = CASE WHEN @state = 'up' THEN @closeAt ELSE close_at END
                WHERE id = @copyId
                """,
                new { copyId, state, address, now = up, closeAt = up + Lasts },
                transaction,
                cancellationToken: cancellationToken));
            return CopyMoved.Moved;
        }, cancellationToken);
    }

    /// <summary>
    /// Inside the machine's <c>sync</c>, once its slots no longer wanted and gone are deleted: each
    /// copy on the machine that borrows a slot whose worker is gone from it, no container of it in
    /// <paramref name="reported"/>, has its place free from now. The projects whose copy's slot is
    /// to be wanted, which the caller brings up to date each in a transaction of its own, under the
    /// project's lock, as every change to what is wanted is.
    /// </summary>
    internal static async Task<IReadOnlyList<Guid>> PlacesFreed(NpgsqlTransaction transaction, Guid machineId, IReadOnlyCollection<Guid> reported, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(reported);
        return [.. await transaction.Connection!.QueryAsync<Guid>(new CommandDefinition(
            """
            UPDATE copies SET place_free_at = @now
            WHERE machine_id = @machineId AND ended_at IS NULL AND slot_id IS NOT NULL AND place_free_at IS NULL
              AND NOT (slot_id = ANY(@reported))
            RETURNING project_id
            """,
            new { machineId, reported = reported.ToArray(), now },
            transaction,
            cancellationToken: cancellationToken))];
    }

    /// <summary>Inside the transaction that removes the user's machine, under every project's
    /// lock: each copy on it ends, saying so. The projects whose slots the caller brings up to
    /// date.</summary>
    internal static async Task<IReadOnlyList<Guid>> MachineGone(NpgsqlTransaction transaction, Guid machineId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return [.. await transaction.Connection!.QueryAsync<Guid>(new CommandDefinition(
            """
            WITH ended AS (UPDATE copies SET state = 'ended', problem = @problem, ended_at = @now WHERE machine_id = @machineId AND ended_at IS NULL RETURNING id, project_id),
                 stopping AS (UPDATE runs r SET stop_requested_at = coalesce(r.stop_requested_at, @now) FROM ended e WHERE r.project_id = e.project_id AND r.copy_id = e.id AND r.finished_at IS NULL)
            SELECT project_id FROM ended
            """,
            new { machineId, problem = MachineRemoved, now },
            transaction,
            cancellationToken: cancellationToken))];
    }

    /// <summary>Takes every project of the user's, by id, as removing a machine does, so every
    /// change to a copy follows the last, and none waits on a placement the other way round.</summary>
    private static Task<int> LockAll(NpgsqlTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "SELECT id FROM projects ORDER BY id FOR NO KEY UPDATE",
            transaction: transaction,
            cancellationToken: cancellationToken));

    /// <summary>Ends the copy, <paramref name="state"/> ended or failed, and brings its project's
    /// slots up to date, so a slot it borrowed is wanted again as its placement says, or not, and
    /// its own is not wanted; and asks its run under way to stop, as "Stop now" asks, so
    /// its worker ends the project at its next post to the run's log. Without <paramref name="sync"/>
    /// the slots are left for the caller, which brings them up to date once a new copy took its
    /// place.</summary>
    private static async Task EndIn(NpgsqlTransaction transaction, Guid copyId, Guid projectId, string state, string? problem, DateTimeOffset now, CancellationToken cancellationToken, bool sync = true)
    {
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "UPDATE copies SET state = @state, problem = coalesce(@problem, problem), ended_at = @now WHERE id = @copyId AND ended_at IS NULL",
            new { copyId, state, problem, now },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "UPDATE runs SET stop_requested_at = coalesce(stop_requested_at, @now) WHERE project_id = @projectId AND copy_id = @copyId AND finished_at IS NULL",
            new { copyId, projectId, now },
            transaction,
            cancellationToken: cancellationToken));
        if (sync)
        {
            await WorkerSlots.Sync(transaction, projectId, cancellationToken);
        }
    }

    /// <summary>Where a copy goes.</summary>
    private abstract record Place
    {
        private Place()
        {
        }

        public sealed record Beside(Guid Machine) : Place;

        public sealed record Borrow(Guid Machine, Guid Slot) : Place;

        public sealed record None(string Why) : Place;
    }

    /// <summary>The place for a copy of the project, which needs <paramref name="memory"/> GB, among
    /// the user's machines online: the one with the most room, Docker's memory less every wanted
    /// slot's and less what it keeps free; else a worker slot of the project on one, an idle
    /// worker's before a busy one's, then by the Machines page's order and the highest number; else
    /// none, saying what is missing.</summary>
    private Task<Place> Choose(NpgsqlTransaction transaction, Guid projectId, string project, int memory, CancellationToken cancellationToken) =>
        ChooseAt(transaction, projectId, project, memory, time.GetUtcNow(), cancellationToken);

    /// <summary><see cref="Choose"/> as it chooses at <paramref name="now"/>, which the feature's page
    /// asks too, to say before a copy is asked for whether it would take a worker's place.</summary>
    private static async Task<Place> ChooseAt(NpgsqlTransaction transaction, Guid projectId, string project, int memory, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now - MachineStore.OnlineFor;
        var online = (await transaction.Connection!.QueryAsync<(Guid Id, long? Room)>(new CommandDefinition(
            $"""
            SELECT m.id,
                   m.docker_memory_bytes - ({MachineStore.PlacedGbSql} + m.keep_free_gb)::bigint * {Gigabyte}
            FROM machines m
            WHERE m.last_seen_at > @since
            ORDER BY m.first_seen_at, m.id
            """,
            new { since, memory = Projects.WorkerMemory.Default },
            transaction,
            cancellationToken: cancellationToken))).ToList();
        if (online.Count == 0)
        {
            return new Place.None("No machine is online");
        }

        var roomiest = online.Where(machine => machine.Room >= memory * Gigabyte).OrderByDescending(machine => machine.Room).FirstOrDefault();
        if (roomiest.Id != Guid.Empty)
        {
            return new Place.Beside(roomiest.Id);
        }

        var lend = await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid Machine, Guid Slot)?>(new CommandDefinition(
            $"""
            SELECT s.machine_id, s.id
            FROM worker_slots s JOIN machines m ON m.id = s.machine_id
            WHERE s.project_id = @projectId AND s.kind = '{WorkerSlots.Worker}' AND s.wanted AND m.last_seen_at > @since
            ORDER BY EXISTS (SELECT 1 FROM runs r JOIN workers w ON w.project_id = r.project_id AND w.id = r.worker_id
                             WHERE w.slot_id = s.id AND r.finished_at IS NULL),
                     m.first_seen_at, m.id, s.number DESC
            LIMIT 1
            """,
            new { projectId, since },
            transaction,
            cancellationToken: cancellationToken));
        return lend is { } lent
            ? new Place.Borrow(lent.Machine, lent.Slot)
            : new Place.None(string.Create(CultureInfo.InvariantCulture, $"No machine online has {memory} GB free for a copy of {project}, its memory per worker, and none runs a worker of {project} to lend its place"));
    }

    private static async Task<Copy?> ReadIn(NpgsqlTransaction transaction, Guid copyId, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<CopyRow>(new CommandDefinition(
            """
            SELECT c.id AS Id, c.project_id AS ProjectId, p.name AS Project, f.number AS Feature, coalesce(f.picked_title, f.title) AS FeatureTitle,
                   c.commit AS Commit, m.name AS Machine, c.slot_id IS NOT NULL AS Borrows,
                   c.slot_id IS NOT NULL AND c.place_free_at IS NULL AND c.ended_at IS NULL AS WaitsForPlace,
                   c.state AS State, c.address AS Address, c.problem AS Problem,
                   c.asked_at AS AskedAt, c.up_at AS UpAt, c.close_at AS CloseAt, c.ended_at AS EndedAt,
                   c.commit_title AS CommitTitle, c.commit_at AS CommitAt, c.login_user AS LoginUser, c.login_password AS LoginPassword
            FROM copies c
            JOIN projects p ON p.id = c.project_id
            JOIN features f ON f.project_id = c.project_id AND f.id = c.feature_id
            LEFT JOIN machines m ON m.id = c.machine_id
            WHERE c.id = @copyId
            """,
            new { copyId },
            transaction,
            cancellationToken: cancellationToken));
        return row is null ? null : new Copy(
            row.Id, row.ProjectId, row.Project, row.Feature, row.FeatureTitle, row.Commit, row.Machine, row.Borrows, row.WaitsForPlace, row.State,
            row.Address, row.Problem, GitHubLink.Utc(row.AskedAt), Utc(row.UpAt), Utc(row.CloseAt), Utc(row.EndedAt),
            row.CommitTitle, Utc(row.CommitAt), row is { LoginUser: { } user, LoginPassword: { } password } ? new ProjectLogin(user, password) : null,
            Utc(row.UpAt) + LastsAtMost);
    }

    private static DateTimeOffset? Utc(DateTime? at) => at is { } value ? GitHubLink.Utc(value) : null;

    /// <summary>Now, to the microsecond Postgres keeps.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    private sealed record ProjectRow(long Installation, long RepositoryId, string Owner, string Name);

    private sealed record FeatureRow(Guid Id, string State, string? Branch, string? Base, string? Head);

    private sealed record CopyRow(
        Guid Id, Guid ProjectId, string Project, int Feature, string FeatureTitle, string Commit, string? Machine, bool Borrows, bool WaitsForPlace,
        string State, string? Address, string? Problem, DateTime AskedAt, DateTime? UpAt, DateTime? CloseAt, DateTime? EndedAt,
        string? CommitTitle, DateTime? CommitAt, string? LoginUser, string? LoginPassword);
}