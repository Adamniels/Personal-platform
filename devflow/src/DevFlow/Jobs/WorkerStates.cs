using Dapper;

using DevFlow.Link;

using PlatformData;

namespace DevFlow.Jobs;

/// <summary>The four states a worker is in, as names, never words: Home and the Workers tab write
/// the words.</summary>
public static class WorkerStateNames
{
    /// <summary>It holds a run under way.</summary>
    public const string Working = "working";

    /// <summary>It is heard and has no card to take.</summary>
    public const string Free = "free";

    /// <summary>It is heard, the project has something to run, and something holds it back; or the
    /// project is paused, which is said either way.</summary>
    public const string OnHold = "on_hold";

    /// <summary>It should run and does not: not heard from, or its slot could not start it.</summary>
    public const string Problem = "problem";
}

/// <summary>Why a worker is on hold or has a problem, as names. A new one changes
/// contracts/display/devflow.json, the core's <c>WorkerReason</c> and the Workers tab's words with
/// it; the core shows a reason it does not know as a hold of no known kind.</summary>
public static class WorkerReasons
{
    /// <summary>Everything is paused, by the switch on Running now.</summary>
    public const string AllPaused = "all_paused";

    /// <summary>The project is paused.</summary>
    public const string Paused = "paused";

    /// <summary>Outside its schedules: <c>until</c> the next window that is on, null with none.</summary>
    public const string Schedule = "schedule";

    /// <summary>Its daily budget is reached, <c>until</c> the next midnight.</summary>
    public const string Budget = "budget";

    /// <summary>Claude's usage limit, <c>until</c> it resets.</summary>
    public const string UsageLimit = "usage_limit";

    /// <summary>The daily cap on the API key, <c>until</c> it lifts.</summary>
    public const string ApiCap = "api_cap";

    /// <summary>No Claude login is given.</summary>
    public const string NoClaudeLogin = "no_claude_login";

    /// <summary>The Claude login is past its renewal.</summary>
    public const string ClaudeLoginExpired = "claude_login_expired";

    /// <summary>Something landed that Dev flow did not put there.</summary>
    public const string Stopped = "stopped";

    /// <summary>Its default branch has not been read lately.</summary>
    public const string Unwatched = "unwatched";

    /// <summary>Runs failed outside their cards, <c>until</c> Dev flow tries again.</summary>
    public const string CannotRun = "cannot_run";

    /// <summary>The project needs setting up.</summary>
    public const string Setup = "setup";

    /// <summary>Its recipe is being checked.</summary>
    public const string Checking = "checking";

    /// <summary>The worker runs an old recipe or base image and is built again.</summary>
    public const string Rebuild = "rebuild";

    /// <summary>Its machine is starting or building it, and it has not said hello yet.</summary>
    public const string Starting = "starting";

    /// <summary>A problem: not heard from <c>since</c>, null when it never was.</summary>
    public const string NotHeard = "not_heard";

    /// <summary>A problem: its machine could not start it.</summary>
    public const string NotStarted = "not_started";

    /// <summary>Its place is lent to the owner's copy of a feature, <c>title</c>, which closes by
    /// itself <c>until</c>, null before it is up.</summary>
    public const string Trying = "trying";
}

/// <summary>What a working worker does to its card, as names: as Running now's <c>stateOf</c> says
/// it in words.</summary>
public static class WorkerDoings
{
    public const string Reading = "reading";
    public const string Building = "building";
    public const string Checking = "checking";
    public const string Reviewing = "reviewing";
    public const string Fixing = "fixing";
    public const string JoiningChanges = "joining_changes";

    /// <summary>A copy's worker running the owner's copy of a feature, its title the feature's.</summary>
    public const string Trying = "trying";

    /// <summary>What a run of <paramref name="kind"/> does, <c>checking</c> once its check runs.</summary>
    public static string Of(string kind, bool checking) => checking ? Checking : kind switch
    {
        Protocol.Job.Read => Reading,
        Protocol.Job.Fix or Protocol.Job.FeatureFix => Fixing,
        Protocol.Job.Review or Protocol.Job.FeatureReview or "setup_review" => Reviewing,
        Protocol.Job.Conflict => JoiningChanges,
        Protocol.Job.RecipeCheck or Protocol.Job.Recheck => Checking,
        Protocol.Job.Try => Trying,
        _ => Building,
    };
}

/// <summary>One worker's state, by <see cref="WorkerStates.Of"/>.</summary>
/// <param name="State">One of <see cref="WorkerStateNames"/>.</param>
/// <param name="Reason">One of <see cref="WorkerReasons"/> for a worker on hold or with a problem,
/// null otherwise.</param>
/// <param name="Doing">For a working one, one of <see cref="WorkerDoings"/>; null otherwise.</param>
/// <param name="Title">For a working one, its card's or feature's title, its copy's feature's for a copy's worker, null for a check or a
/// setup's run; for a free one, the title of the project's first item that waits for the owner, or
/// null; null otherwise.</param>
/// <param name="Feature">For a working one on a card of a feature, the feature's title; null
/// otherwise.</param>
/// <param name="Since">For a working one, when its run started; for one not heard from, when it
/// last was, null when never; null otherwise. In the user's zone's offset.</param>
/// <param name="Until">For a hold that ends by itself, when, in the user's zone's offset; null
/// otherwise.</param>
/// <param name="Waiting">For a free one, the path of that item's page under Needs you, or null.</param>
public sealed record WorkerDoing(string State, string? Reason = null, string? Doing = null, string? Title = null, string? Feature = null, DateTimeOffset? Since = null, DateTimeOffset? Until = null, string? Waiting = null);

/// <summary>What the rule says of a project, for its workers.</summary>
/// <param name="Decision">The project's decision, <see cref="RunDecision.Of"/>.</param>
/// <param name="HasWork">Whether the project has something to run, were nothing in its way.</param>
/// <param name="Waiting">Its first item that waits for the owner, a card's or a feature's, its
/// title and page; null with none.</param>
public sealed record ProjectFacts(Decision Decision, bool HasWork, (string Title, string Path)? Waiting = null);

/// <summary>A run a worker holds, as its state says it.</summary>
public sealed record RunFacts(string Kind, bool Checking, string? Title, string? FeatureTitle, DateTimeOffset StartedAt);

/// <summary>The worker in a slot, the one that said hello there last.</summary>
/// <param name="LastSeen">When it last said hello or asked for work.</param>
/// <param name="Rebuild">Why it needs building again, null when it does not.</param>
/// <param name="Run">The run it holds under way, or null.</param>
public sealed record WorkerFacts(DateTimeOffset LastSeen, string? Rebuild, RunFacts? Run);

/// <summary>A slot as its state reads it.</summary>
/// <param name="State">How its machine last reported it, one of
/// <see cref="Protocol.SlotStates"/>, null before it did.</param>
/// <param name="Worker">The worker that said hello in it last, or null.</param>
/// <param name="Lent">The copy its place is lent to, or null.</param>
public sealed record SlotFacts(string? State, WorkerFacts? Worker, LentFacts? Lent = null);

/// <summary>The copy a worker slot is lent to: its feature's title, and when it closes by itself,
/// in the user's zone's offset, null before it is up.</summary>
public sealed record LentFacts(string Feature, DateTimeOffset? Until);

/// <summary>A slot of a project and its worker's state.</summary>
/// <param name="SlotId">The slot.</param>
/// <param name="Kind">Its kind, one of <see cref="Placements.WorkerSlots"/>'s.</param>
/// <param name="Wanted">Whether a worker should run in it.</param>
/// <param name="WorkerId">The worker that said hello in it last, or null.</param>
/// <param name="Doing">Its state.</param>
/// <param name="RunId">The run it holds under way, or null.</param>
/// <param name="Lent">Whether its place is lent to a copy, so it is not wanted and still shown.</param>
/// <param name="LastSeen">When that worker last said hello or asked for work, null with none.</param>
public sealed record SlotDoing(Guid SlotId, string Kind, bool Wanted, Guid? WorkerId, WorkerDoing Doing, Guid? RunId, bool Lent = false, DateTimeOffset? LastSeen = null);

/// <summary>A project's workers' states.</summary>
/// <param name="ProjectId">The project.</param>
/// <param name="Name">Its repository's name.</param>
/// <param name="Next">How many of its cards come next: queued, reviewing or fixing, with no run
/// under way.</param>
/// <param name="Slots">Each of its slots, by machine, kind and number.</param>
public sealed record ProjectWorkers(Guid ProjectId, string Name, int Next, IReadOnlyList<SlotDoing> Slots);

/// <summary>
/// Each worker's state, worked out in this one place for Home and the project's Workers tab: working
/// on a run, free, on hold and why until when, or a problem. Read from the one rule,
/// <see cref="RunDecision.ReadForPage"/>, so what they say and what the dispatcher does never
/// disagree, and from each slot and the worker that said hello in it last. See "Workers" in
/// devflow/README.md.
/// </summary>
public static class WorkerStates
{
    /// <summary>
    /// The state of the worker in <paramref name="slot"/> of a project the rule says
    /// <paramref name="project"/> of, at <paramref name="now"/>: working while it holds a run under
    /// way, whatever holds the project; a problem when its slot could not start it; for one heard
    /// from within <see cref="RunStore.Silence"/>, on hold while the project is paused or it needs building
    /// again, which are said whatever there is to run, and, when the project has something to run,
    /// while the rule holds the project, and free otherwise; one not heard from is starting while its machine starts or
    /// builds it, and else a problem.
    /// </summary>
    public static WorkerDoing Of(ProjectFacts project, SlotFacts slot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(slot);
        if (slot.Worker?.Run is { } run)
        {
            return new WorkerDoing(WorkerStateNames.Working, Doing: WorkerDoings.Of(run.Kind, run.Checking), Title: run.Title, Feature: run.FeatureTitle, Since: run.StartedAt);
        }

        // Lent to a copy, it finishes its run first, and is on hold for the copy after, also once
        // its machine removed it.
        if (slot.Lent is { } lent)
        {
            return new WorkerDoing(WorkerStateNames.OnHold, WorkerReasons.Trying, Title: lent.Feature, Until: lent.Until);
        }

        if (slot.State == Protocol.SlotStates.Failed)
        {
            return new WorkerDoing(WorkerStateNames.Problem, WorkerReasons.NotStarted);
        }

        var worker = slot.Worker;
        if (worker is null || worker.LastSeen < now - RunStore.Silence)
        {
            return slot.State is Protocol.SlotStates.Starting or Protocol.SlotStates.Building or Protocol.SlotStates.Rebuilding or Protocol.SlotStates.Waiting
                ? new WorkerDoing(WorkerStateNames.OnHold, WorkerReasons.Starting)
                : new WorkerDoing(WorkerStateNames.Problem, WorkerReasons.NotHeard, Since: worker?.LastSeen);
        }

        var hold = project.Decision is Decision.Wait { Reason: var reason } ? HoldOf(reason) : null;
        if (hold is { Reason: WorkerReasons.AllPaused or WorkerReasons.Paused })
        {
            return new WorkerDoing(WorkerStateNames.OnHold, hold.Value.Reason, Until: hold.Value.Until);
        }

        if (worker.Rebuild is not null)
        {
            return new WorkerDoing(WorkerStateNames.OnHold, WorkerReasons.Rebuild);
        }

        if (project.HasWork && hold is { } held)
        {
            return new WorkerDoing(WorkerStateNames.OnHold, held.Reason, Until: held.Until);
        }

        return new WorkerDoing(WorkerStateNames.Free, Title: project.Waiting?.Title, Waiting: project.Waiting?.Path);
    }

    /// <summary>The hold a project's reason is, and until when it ends by itself; null for one that
    /// is no hold of the project's: a worker not seen, which each slot says itself, a rebuild, which
    /// each worker says by its own, and a card's own waits.</summary>
    public static (string Reason, DateTimeOffset? Until)? HoldOf(WaitReason reason) => reason switch
    {
        WaitReason.AllPaused => (WorkerReasons.AllPaused, null),
        WaitReason.Paused => (WorkerReasons.Paused, null),
        WaitReason.OutsideSchedule schedule => (WorkerReasons.Schedule, schedule.NextStart),
        WaitReason.BudgetReached budget => (WorkerReasons.Budget, budget.LiftsAt),
        WaitReason.UsageLimit limit => (WorkerReasons.UsageLimit, limit.Until),
        WaitReason.ApiCapReached cap => (WorkerReasons.ApiCap, cap.LiftsAt),
        WaitReason.NoClaudeLogin { Expired: true } => (WorkerReasons.ClaudeLoginExpired, null),
        WaitReason.NoClaudeLogin => (WorkerReasons.NoClaudeLogin, null),
        WaitReason.ProjectStopped => (WorkerReasons.Stopped, null),
        WaitReason.Unwatched => (WorkerReasons.Unwatched, null),
        WaitReason.CannotRun cannot => (WorkerReasons.CannotRun, cannot.Until),
        WaitReason.NeedsSetup { Checking: true } => (WorkerReasons.Checking, null),
        WaitReason.NeedsSetup => (WorkerReasons.Setup, null),
        _ => null,
    };

    /// <summary>How long a worker not heard from is still among a project's workers, as the
    /// Workers tab lists them and the Projects page counts them; one older is folded away there,
    /// <c>OLD_MS</c> in web/src/project.tsx.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromDays(1);

    /// <summary>
    /// A project's workers counted by their states at <paramref name="now"/>, as the Workers tab
    /// counts them: each slot's worker seen within <see cref="Recent"/>, online when it is working,
    /// free or on hold, and a problem when it is one; and whether one of them is working.
    /// </summary>
    public static (int Online, bool Working, int Problems) Counted(IEnumerable<SlotDoing> slots, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var recent = slots.Where(slot => slot.WorkerId is not null && slot.LastSeen is { } seen && seen > now - Recent).ToList();
        return (
            recent.Count(slot => slot.Doing.State is WorkerStateNames.Working or WorkerStateNames.Free or WorkerStateNames.OnHold),
            recent.Any(slot => slot.Doing.State == WorkerStateNames.Working),
            recent.Count(slot => slot.Doing.State == WorkerStateNames.Problem));
    }

    /// <summary>Whether a project in <paramref name="situation"/> has something to run, were
    /// nothing in its way: a card's next job, one an override of its schedules covers, a check due
    /// or a setup's job.</summary>
    public static bool HasWork(ProjectSituation situation)
    {
        ArgumentNullException.ThrowIfNull(situation);
        return situation.NextKind is not null
            || situation.RunNowKind is not null
            || situation.Setup == SetupGate.CheckDue
            || (situation.Setup == SetupGate.NotSetUp && situation.SetupKind is not null);
    }

    /// <summary>
    /// Every project of <paramref name="userId"/>'s, or the one <paramref name="only"/> names, with
    /// each of its slots' states at <paramref name="now"/>, with <paramref name="image"/> the base
    /// image released, and <paramref name="waiting"/> its first item that waits for the owner, read
    /// meanwhile by the caller and awaited only once the states are read, so the two reads run at
    /// once. Read in a fixed number of queries per project, whatever its workers: the projects,
    /// their cards next, and every slot with its last worker and that worker's run in one
    /// transaction, then every project's situation by the rule, <see cref="RunDecision.ReadForPages"/>,
    /// in one more.
    /// </summary>
    public static async Task<IReadOnlyList<ProjectWorkers>> For(UserDb database, Guid userId, string image, DateTimeOffset now, Task<IReadOnlyDictionary<Guid, (string Title, string Path)>>? waiting, CancellationToken cancellationToken, Guid? only = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        var (projects, slots, zone) = await database.InUserTransaction(userId, async transaction =>
        {
            var projects = (await transaction.Connection!.QueryAsync<ProjectRow>(new CommandDefinition(
                """
                SELECT p.id AS Id, p.name AS Name,
                       (SELECT count(*)::int FROM cards c
                        WHERE c.project_id = p.id AND c.state IN ('queued', 'reviewing', 'fixing')
                          AND NOT EXISTS (SELECT 1 FROM runs u WHERE u.project_id = c.project_id AND u.card_number = c.number AND u.finished_at IS NULL)) AS Next
                FROM projects p WHERE @only::uuid IS NULL OR p.id = @only ORDER BY p.created_at, p.id
                """,
                new { only },
                transaction,
                cancellationToken: cancellationToken))).ToList();
            var slots = await Slots(transaction, only, image, cancellationToken);
            return (projects, slots, await DevFlowTime.ZoneOf(transaction, cancellationToken));
        }, cancellationToken);

        DateTimeOffset Zoned(DateTime at) => TimeZoneInfo.ConvertTime(GitHubLink.Utc(at), zone);

        var situations = await RunDecision.ReadForPages(database, userId, [.. projects.Select(project => project.Id)], image, now, cancellationToken);
        var firsts = waiting is null ? null : await waiting;
        var all = new List<ProjectWorkers>();
        foreach (var project in projects)
        {
            if (!situations.TryGetValue(project.Id, out var situation))
            {
                continue;
            }

            var facts = new ProjectFacts(
                RunDecision.Of(situation),
                HasWork(situation),
                firsts is not null && firsts.TryGetValue(project.Id, out var first) ? first : null);
            var own = slots
                .Where(slot => slot.ProjectId == project.Id)
                .Select(slot =>
                {
                    var run = slot.RunKind is { } kind
                        ? new RunFacts(kind, slot.RunChecking ?? false, slot.RunTitle, slot.RunFeatureTitle, Zoned(slot.RunStartedAt!.Value))
                        : null;
                    var worker = slot.LastSeenAt is { } seen ? new WorkerFacts(Zoned(seen), slot.Rebuild, run) : null;
                    var lent = slot.LentFor is { } feature ? new LentFacts(feature, slot.LentUntil is { } until ? Zoned(until) : null) : null;
                    return new SlotDoing(slot.SlotId, slot.Kind, slot.Wanted, slot.WorkerId, Of(facts, new SlotFacts(slot.State, worker, lent), now), slot.RunId, lent is not null, worker?.LastSeen);
                })
                .ToList();
            all.Add(new ProjectWorkers(project.Id, project.Name, project.Next, own));
        }

        return all;
    }

    /// <summary>
    /// Each of <paramref name="userId"/>'s projects' workers counted by their states at
    /// <paramref name="now"/>, as <see cref="Counted"/> counts them, for the Projects page's summary:
    /// each slot's state by the same rule, <see cref="Of"/>, read from every slot and its last worker
    /// in one query. What the rule says of a project only tells free from on hold, both online, so
    /// the project's situation, the costly read Home and the Workers tab need for their words, is
    /// not read here; a project with no slot is not in the answer.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, (int Online, bool Working, int Problems)>> CountedFor(UserDb database, Guid userId, string image, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var slots = await database.InUserTransaction(userId, transaction => Slots(transaction, null, image, cancellationToken), cancellationToken);
        var unheld = new ProjectFacts(new Decision.Idle(), false);
        return slots
            .GroupBy(slot => slot.ProjectId)
            .ToDictionary(
                project => project.Key,
                project => Counted(
                    project.Select(slot =>
                    {
                        DateTimeOffset? seen = slot.LastSeenAt is { } at ? GitHubLink.Utc(at) : null;
                        var run = slot.RunKind is { } kind
                            ? new RunFacts(kind, slot.RunChecking ?? false, null, null, GitHubLink.Utc(slot.RunStartedAt!.Value))
                            : null;
                        var worker = seen is { } last ? new WorkerFacts(last, slot.Rebuild, run) : null;
                        var lent = slot.LentFor is { } feature ? new LentFacts(feature, slot.LentUntil is { } until ? GitHubLink.Utc(until) : null) : null;
                        return new SlotDoing(slot.SlotId, slot.Kind, slot.Wanted, slot.WorkerId, Of(unheld, new SlotFacts(slot.State, worker, lent), now), slot.RunId, lent is not null, seen);
                    }),
                    now));
    }

    /// <summary>Every slot of the caller's, or of the project <paramref name="only"/> names, with its
    /// last worker and that worker's run under way, by machine, kind and number.</summary>
    private static async Task<List<SlotRow>> Slots(Npgsql.NpgsqlTransaction transaction, Guid? only, string image, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<SlotRow>(new CommandDefinition(
            $"""
            SELECT s.project_id AS ProjectId, s.id AS SlotId, s.kind AS Kind, s.wanted AS Wanted, s.state AS State,
                   w.id AS WorkerId, w.last_seen_at AS LastSeenAt, w.rebuild AS Rebuild,
                   r.id AS RunId, r.kind AS RunKind, r.checking_at IS NOT NULL AS RunChecking, r.started_at AS RunStartedAt,
                   coalesce(c.title, f.title, tf.picked_title, tf.title) AS RunTitle, cf.title AS RunFeatureTitle,
                   lent.feature_title AS LentFor, lent.close_at AS LentUntil
            FROM worker_slots s
            JOIN machines m ON m.id = s.machine_id
            JOIN projects p ON p.id = s.project_id
            LEFT JOIN LATERAL (
                SELECT w.id, w.last_seen_at, {Workers.WorkerStore.RebuildSql} FROM workers w
                WHERE w.project_id = s.project_id AND w.slot_id = s.id
                ORDER BY w.last_seen_at DESC, w.id
                LIMIT 1) w ON true
            LEFT JOIN LATERAL (
                SELECT u.* FROM runs u
                WHERE u.project_id = s.project_id AND u.worker_id = w.id AND u.finished_at IS NULL
                ORDER BY u.started_at DESC, u.id
                LIMIT 1) r ON true
            LEFT JOIN cards c ON c.project_id = r.project_id AND c.number = r.card_number
            LEFT JOIN features f ON f.project_id = r.project_id AND f.number = r.feature_number
            LEFT JOIN features cf ON cf.project_id = c.project_id AND cf.id = c.feature_id
            LEFT JOIN copies tc ON tc.project_id = r.project_id AND tc.id = r.copy_id
            LEFT JOIN features tf ON tf.project_id = tc.project_id AND tf.id = tc.feature_id
            LEFT JOIN LATERAL {Placements.WorkerSlots.LentSql} lent ON true
            WHERE @only::uuid IS NULL OR s.project_id = @only
            ORDER BY m.first_seen_at, m.id, s.kind, s.number
            """,
            new { only, image },
            transaction,
            cancellationToken: cancellationToken))).ToList();

    private sealed record ProjectRow(Guid Id, string Name, int Next);

    private sealed class SlotRow
    {
        public Guid ProjectId { get; init; }

        public Guid SlotId { get; init; }

        public string Kind { get; init; } = "";

        public bool Wanted { get; init; }

        public string? State { get; init; }

        public Guid? WorkerId { get; init; }

        public DateTime? LastSeenAt { get; init; }

        public string? Rebuild { get; init; }

        public Guid? RunId { get; init; }

        public string? RunKind { get; init; }

        public bool? RunChecking { get; init; }

        public DateTime? RunStartedAt { get; init; }

        public string? RunTitle { get; init; }

        public string? RunFeatureTitle { get; init; }

        public string? LentFor { get; init; }

        public DateTime? LentUntil { get; init; }
    }
}