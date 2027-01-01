using Dapper;

using DevFlow.CodeHost;

using DevFlow.Link;

using PlatformData;

namespace DevFlow.Workers;

/// <summary>A worker that has said hello, as the project's workers route answers it.</summary>
/// <param name="Id">The id the worker made when it started.</param>
/// <param name="Name">The name it sent, its container's hostname.</param>
/// <param name="RecipeVersion">The version of its project's recipe it runs.</param>
/// <param name="BaseImage">The base image it reports.</param>
/// <param name="FirstSeenAt">When it first said hello.</param>
/// <param name="LastSeenAt">When it last said hello or asked for work.</param>
/// <param name="Rebuild">Why it needs building again, so it is given no work: <c>recipe</c> when
/// it runs another version of the recipe than Dev flow last read, <c>base_image</c> when it runs on
/// another base image than <c>DEVFLOW_WORKER_IMAGE</c>; null when it needs neither.</param>
/// <param name="MachineName">The name of the machine its slot is on.</param>
/// <param name="SlotKind">Its slot's kind, <c>worker</c> or <c>setup</c>.</param>
/// <param name="SlotNumber">Its slot's number among the project's slots of that kind on the
/// machine.</param>
/// <param name="Run">The run it holds under way, its project's page saying it works on it; null
/// when it holds none, and is free or on hold.</param>
/// <param name="Doing">Its state by <see cref="Jobs.WorkerStates"/>, as Home says it: the state of
/// its slot's last worker; null for an older worker of the same slot, which said hello there
/// before it.</param>
public sealed record Worker(Guid Id, string Name, string RecipeVersion, string BaseImage, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, string? Rebuild, string MachineName, string SlotKind, int SlotNumber, WorkerRun? Run, Jobs.WorkerDoing? Doing = null);

/// <summary>A run a worker holds under way, as its project's page names it.</summary>
/// <param name="Kind">The run's kind, <c>build</c>, <c>review</c>, <c>fix</c>, a feature's, a
/// <c>check</c> or a setup's.</param>
/// <param name="CardNumber">The card it is for, null for a feature's run, a check or a
/// setup's.</param>
/// <param name="FeatureNumber">The feature it is for, null for a card's run, a check or a
/// setup's.</param>
public sealed record WorkerRun(string Kind, int? CardNumber, int? FeatureNumber);

/// <summary>A slot of the project's, the place of one of its workers on a machine, and how it
/// stands there as the machine program last reported it.</summary>
/// <param name="Id">The slot's id.</param>
/// <param name="MachineName">The name of the machine it is on, as it last said.</param>
/// <param name="Kind"><c>worker</c> or <c>setup</c>.</param>
/// <param name="Number">Its number among the project's slots of that kind on the machine.</param>
/// <param name="Wanted">Whether a worker should run in it; one not wanted is removed once its run
/// has ended.</param>
/// <param name="State">One of <see cref="Protocol.SlotStates"/>, as last reported; null before its
/// machine first reported it.</param>
/// <param name="Problem">What is wrong, as last reported; null when nothing is.</param>
public sealed record SlotStatus(Guid Id, string MachineName, string Kind, int Number, bool Wanted, string? State, string? Problem);

/// <summary>What <c>GET /devflow/api/projects/{id}/workers</c> answers.</summary>
/// <param name="RecipeVersion">The version of the project's recipe as Dev flow last read it, the
/// commit; null before it has been read, or when the default branch has none.</param>
/// <param name="Workers">Every worker that has said hello whose slot is still there, by when it
/// first did.</param>
/// <param name="Slots">Every slot of the project, wanted or not, by machine in the Machines page's
/// order, then kind and number, with how each stands on its machine.</param>
/// <param name="Held">Why the project hands out no work whichever worker asks, the first that
/// applies: <c>all_paused</c> when its user paused everything, <c>paused</c> when its user paused
/// it, both from <see cref="Jobs.Pauses.PauseSql"/>; <c>stopped</c> when something landed on its default branch that Dev flow did not put
/// there, <c>unwatched</c> when its default branch's changes have not been read for five minutes,
/// both from <see cref="Watching.WatchStore.HoldSql"/>; then <c>no_claude_login</c> or
/// <c>claude_login_expired</c>, from <see cref="Jobs.Dispatcher.HeldFor"/>, which the list route
/// adds; or null.</param>
/// <param name="CannotRun">What the page says once the project's runs have failed outside their
/// cards six times in a row, "Dev flow cannot run &lt;project&gt;'s cards: &lt;the last
/// reason&gt;", from <see cref="Stops.ProjectWaits.CannotRunOf"/>, which the list route adds; null
/// otherwise.</param>
/// <param name="Budget">The project's daily budget once its runs reached it today, worked out by
/// <see cref="Usage.DailyBudget"/>, which holds it after a pause in <paramref name="Held"/> and
/// before every other hold there; null when it has none or used less.</param>
/// <param name="OnTheKey">While the project's jobs carry the API key, alone or continuing on it
/// while the user's subscription is limited, until when and what the key cost today, by
/// <see cref="Usage.ApiCap"/>; null while they carry the subscription.</param>
public sealed record WorkerList(string? RecipeVersion, IReadOnlyList<Worker> Workers, IReadOnlyList<SlotStatus> Slots, string? Held, string? CannotRun = null, BudgetHold? Budget = null, KeyState? OnTheKey = null);

/// <summary>A project whose jobs carry the API key, as its page says it.</summary>
/// <param name="Until">For one continuing on the key, the subscription's reset, in the user's
/// zone's own offset; null for one on the key alone.</param>
/// <param name="Spent">What its runs on the key that finished today cost, in US dollars.</param>
/// <param name="Cap">Its daily cap on the key, in whole US dollars.</param>
/// <param name="Sentence">"Running on the API key until &lt;day time&gt;", or "Running on the API
/// key" on it alone.</param>
/// <param name="Spend">"&lt;spent&gt; of &lt;cap&gt; USD today".</param>
public sealed record KeyState(DateTimeOffset? Until, decimal Spent, int Cap, string Sentence, string Spend)
{
    /// <summary>The page's state of <paramref name="state"/>, or null while the project's jobs
    /// carry the subscription.</summary>
    public static KeyState? Of(Usage.OnTheKey? state) => state is { } key
        ? new KeyState(
            key.Until,
            key.Spent,
            key.Cap,
            key.Until is { } until
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Running on the API key until {until:ddd HH:mm}")
                : "Running on the API key",
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{key.Spent:0.00} of {key.Cap} USD today"))
        : null;
}

/// <summary>A project's daily budget reached, as the project's page says it.</summary>
/// <param name="Used">The tokens its runs that finished today used, by the one definition.</param>
/// <param name="Budget">Its daily budget, in tokens.</param>
/// <param name="LiftsAt">The next midnight in the user's zone, in its own offset.</param>
/// <param name="Sentence">What the page says, the one rule's own sentence,
/// <see cref="Jobs.WaitReason.BudgetReached"/>'s: "Daily budget reached, runs again at &lt;day
/// time&gt;".</param>
public sealed record BudgetHold(long Used, long Budget, DateTimeOffset LiftsAt, string Sentence)
{
    /// <summary>The hold of <paramref name="reached"/>, or null without one.</summary>
    public static BudgetHold? Of(Jobs.WaitReason.BudgetReached? reached) =>
        reached is { } hold ? new BudgetHold(hold.Used, hold.Budget, hold.LiftsAt, hold.Sentence) : null;
}

/// <summary>Where a worker stands when it asks for work.</summary>
public enum WorkerState
{
    /// <summary>It has not said hello in its key's project.</summary>
    Unknown,

    /// <summary>It runs the recipe and the base image Dev flow expects.</summary>
    Current,

    /// <summary>It runs an older recipe or another base image, and is given no work.</summary>
    NeedsRebuild,

    /// <summary>Its slot is not wanted, or gone, so it is given no work, as a worker needing a
    /// rebuild is; a run it holds still finishes. Its machine removes it once that run
    /// ended.</summary>
    NotWanted,
}

/// <summary>What a worker reports when it says hello.</summary>
public sealed record WorkerHello(Guid WorkerId, string Name, string RecipeVersion, string BaseImage);

/// <summary>
/// The workers of each project: a worker saying hello, asking for work, and the user's list of
/// them. A worker's calls run as its project's user, through the door, from the
/// <see cref="WorkerCaller"/> its key led to; every write names the project through the user's own
/// <c>projects</c>, so a worker can only ever be recorded in its own project. See "Workers" in
/// devflow/README.md.
/// </summary>
public sealed class WorkerStore(UserDb database, TimeProvider time)
{
    /// <summary>
    /// Records the worker under its key's slot, or brings it up to date when it has said hello
    /// before: its slot, what it reports now, and now as when it was last seen, keeping when it was
    /// first. False when the project is gone, which a key that was just found makes rare.
    /// </summary>
    public async Task<bool> Hello(WorkerCaller caller, WorkerHello hello, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(hello);
        var now = Now();
        return await database.InUserTransaction(caller.UserId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO workers (project_id, id, user_id, slot_id, name, recipe_version, base_image, first_seen_at, last_seen_at)
            SELECT id, @workerId, user_id, @slotId, @name, @recipeVersion, @baseImage, @now, @now FROM projects WHERE id = @projectId
            ON CONFLICT (project_id, id) DO UPDATE SET
                slot_id = EXCLUDED.slot_id,
                name = EXCLUDED.name,
                recipe_version = EXCLUDED.recipe_version,
                base_image = EXCLUDED.base_image,
                last_seen_at = EXCLUDED.last_seen_at
            """,
            new { projectId = caller.ProjectId, slotId = caller.SlotId, hello.WorkerId, hello.Name, hello.RecipeVersion, hello.BaseImage, now },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken) > 0;
    }

    /// <summary>Marks the worker seen now, and says whether its key's slot is still wanted, and
    /// then whether it needs building again, by <see cref="RebuildSql"/> with
    /// <paramref name="image"/> as the base image released.</summary>
    public async Task<WorkerState> Seen(WorkerCaller caller, Guid workerId, string image, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var now = Now();
        var seen = await database.InUserTransaction(caller.UserId, transaction => transaction.Connection!.QueryAsync<SeenRow>(new CommandDefinition(
            $"""
            UPDATE workers w SET last_seen_at = @now FROM projects p
            WHERE w.project_id = @projectId AND w.id = @workerId AND p.id = w.project_id
            RETURNING {RebuildSql},
                EXISTS (SELECT 1 FROM worker_slots s WHERE s.id = @slotId AND s.wanted) AS Wanted
            """,
            new { projectId = caller.ProjectId, slotId = caller.SlotId, workerId, now, image },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return seen.ToList() switch
        {
            [] => WorkerState.Unknown,
            [{ Wanted: false }] => WorkerState.NotWanted,
            [{ Rebuild: null }] => WorkerState.Current,
            _ => WorkerState.NeedsRebuild,
        };
    }

    /// <summary>
    /// Why a worker <c>w</c> of project <c>p</c> needs building again, compared in SQL with the
    /// base image released as <c>@image</c>: <c>recipe</c> when Dev flow has read a version of the
    /// recipe and the worker's is another, then <c>base_image</c>, or null. A project whose recipe
    /// has not been read judges its workers by their base image alone, so a worker is never held
    /// back for what Dev flow does not know. Compared in the database rather than here, so no code
    /// in this namespace compares strings, see <c>TheKeyIsComparedInConstantTime</c>.
    /// A worker built from no recipe, <see cref="Protocol.WorkerApi.NoVersion"/>, the base image
    /// itself as a setup run starts it, needs one only once its project's <c>.devflow/</c> is valid
    /// and no failed check of it was sent back to a setup not done: until then it is the worker the
    /// setup's jobs go to. A trial's worker is built from its trial's commit, and a copy's from its
    /// copy's, not the project's recipe, so each is judged by its base image alone. See "Setting up a project" and "Trying a
    /// recipe" in devflow/README.md.
    /// </summary>
    internal const string RebuildSql = $"""
        CASE
            WHEN w.recipe_version = '{Protocol.WorkerApi.NoVersion}' AND p.devflow_valid AND NOT {Setup.SetupRunStore.SentBackPending} THEN 'recipe'
            WHEN w.recipe_version <> '{Protocol.WorkerApi.NoVersion}' AND p.recipe_version IS NOT NULL AND w.recipe_version <> p.recipe_version
                 AND NOT EXISTS (SELECT 1 FROM worker_slots ts WHERE ts.id = w.slot_id AND ts.kind IN ('{Placements.WorkerSlots.Trial}', '{Placements.WorkerSlots.Try}')) THEN 'recipe'
            WHEN w.base_image <> @image THEN 'base_image'
        END AS Rebuild
        """;

    /// <summary>The name of the repository of the user's project, or null when they have no
    /// project by that id.</summary>
    public async Task<string?> ProjectName(Guid userId, Guid projectId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "SELECT name FROM projects WHERE id = @projectId",
            new { projectId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>The repository of the worker's project, or null when the project is gone.</summary>
    public Task<Repository?> RepositoryOf(WorkerCaller caller, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return RepositoryOf(caller.UserId, caller.ProjectId, cancellationToken);
    }

    /// <summary>The repository of the user's project, or null when they have no project by that
    /// id.</summary>
    public async Task<Repository?> RepositoryOf(Guid userId, Guid projectId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<Repository>(new CommandDefinition(
            """
            SELECT installation_id AS Installation, repository_id AS Id, owner AS Owner, name AS Name
            FROM projects WHERE id = @projectId
            """,
            new { projectId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>Records <paramref name="version"/> as the version of the worker's project's recipe,
    /// the commit it was just read at.</summary>
    public async Task RecipeRead(WorkerCaller caller, string version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        await RecipeRead(database, caller.UserId, caller.ProjectId, version, cancellationToken);
    }

    /// <summary>Records <paramref name="version"/> as the version of the project's recipe, the
    /// commit it was just read at, as its user.</summary>
    public Task RecipeRead(Guid userId, Guid projectId, string version, CancellationToken cancellationToken) =>
        RecipeRead(database, userId, projectId, version, cancellationToken);

    /// <summary>Records the version of the project's recipe as last read, through the door as its
    /// user: the commit it was read at, or null when its default branch has none. The loop's reader
    /// records it too, see <see cref="Reading.ProjectReader"/>. A change brings the project's slots
    /// up to date in the same transaction, since a recipe found or lost moves what it wants, see
    /// <see cref="Placements.WorkerSlots"/>; the update holds the project's row, as
    /// <see cref="Placements.WorkerSlots.Lock"/> would.</summary>
    public static async Task RecipeRead(UserDb database, Guid userId, Guid projectId, string? version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        await database.InUserTransaction(userId, async transaction =>
        {
            if (await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    "UPDATE projects SET recipe_version = @version WHERE id = @projectId AND recipe_version IS DISTINCT FROM @version",
                    new { projectId, version },
                    transaction,
                    cancellationToken: cancellationToken)) > 0)
            {
                await Placements.WorkerSlots.Sync(transaction, projectId, cancellationToken);
            }

            return true;
        }, cancellationToken);
    }

    /// <summary>The project's workers, each judged against <paramref name="image"/>, the base
    /// image released, and the version of its recipe; or null when the user has no
    /// project by that id, another user's included.</summary>
    public async Task<WorkerList?> List(Guid userId, Guid projectId, string image, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, async transaction =>
        {
            var project = await transaction.Connection!.QuerySingleOrDefaultAsync<ProjectRow>(new CommandDefinition(
                $"SELECT p.name AS Name, p.recipe_version AS RecipeVersion, coalesce({Jobs.Pauses.PauseSql}, {Watching.WatchStore.HoldSql}) AS Held FROM projects p WHERE p.id = @projectId",
                new { projectId, watchedSince = time.GetUtcNow() - Watching.BranchWatch.UnwatchedAfter },
                transaction,
                cancellationToken: cancellationToken));
            if (project is null)
            {
                return null;
            }

            var budget = await Usage.DailyBudget.ReachedIn(transaction, projectId, time.GetUtcNow(), cancellationToken);
            var limited = await Stops.SubscriptionLimits.UntilIn(transaction, time.GetUtcNow(), cancellationToken);
            var onTheKey = await Usage.ApiCap.StateIn(transaction, projectId, limited, time.GetUtcNow(), cancellationToken);
            var rows = await transaction.Connection!.QueryAsync<Row>(new CommandDefinition(
                $"""
                SELECT w.id AS Id, w.name AS Name, w.recipe_version AS RecipeVersion, w.base_image AS BaseImage,
                       w.first_seen_at AS FirstSeenAt, w.last_seen_at AS LastSeenAt, {RebuildSql},
                       m.name AS MachineName, s.kind AS SlotKind, s.number AS SlotNumber,
                       r.kind AS RunKind, r.card_number AS RunCard, r.feature_number AS RunFeature
                FROM workers w JOIN projects p ON p.id = w.project_id
                JOIN worker_slots s ON s.id = w.slot_id
                JOIN machines m ON m.id = s.machine_id
                LEFT JOIN LATERAL (
                    SELECT u.kind, u.card_number, u.feature_number FROM runs u
                    WHERE u.project_id = w.project_id AND u.worker_id = w.id AND u.finished_at IS NULL
                    ORDER BY u.started_at DESC LIMIT 1) r ON true
                WHERE w.project_id = @projectId
                ORDER BY w.first_seen_at, w.id
                """,
                new { projectId, image },
                transaction,
                cancellationToken: cancellationToken));
            var slots = await transaction.Connection!.QueryAsync<SlotStatus>(new CommandDefinition(
                """
                SELECT s.id AS Id, m.name AS MachineName, s.kind AS Kind, s.number AS Number, s.wanted AS Wanted,
                       s.state AS State, s.problem AS Problem
                FROM worker_slots s JOIN machines m ON m.id = s.machine_id
                WHERE s.project_id = @projectId
                ORDER BY m.first_seen_at, m.id, s.kind, s.number
                """,
                new { projectId },
                transaction,
                cancellationToken: cancellationToken));
            return new WorkerList(
                project.RecipeVersion,
                [.. rows.Select(row => new Worker(row.Id, row.Name, row.RecipeVersion, row.BaseImage, GitHubLink.Utc(row.FirstSeenAt), GitHubLink.Utc(row.LastSeenAt), row.Rebuild, row.MachineName, row.SlotKind, row.SlotNumber, row.RunKind is null ? null : new WorkerRun(row.RunKind, row.RunCard, row.RunFeature)))],
                [.. slots],
                project.Held,
                Budget: BudgetHold.Of(budget),
                OnTheKey: KeyState.Of(onTheKey));
        }, cancellationToken);

    /// <summary>Now, as Postgres keeps it, to the microsecond.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    private sealed record Row(Guid Id, string Name, string RecipeVersion, string BaseImage, DateTime FirstSeenAt, DateTime LastSeenAt, string? Rebuild, string MachineName, string SlotKind, int SlotNumber, string? RunKind, int? RunCard, int? RunFeature);

    private sealed record SeenRow(string? Rebuild, bool Wanted);

    private sealed record ProjectRow(string Name, string? RecipeVersion, string? Held);
}