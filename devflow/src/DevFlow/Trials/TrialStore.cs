using Dapper;

using DevFlow.Jobs;
using DevFlow.Machines;
using DevFlow.Placements;
using DevFlow.Workers;

using Npgsql;

using PlatformData;

namespace DevFlow.Trials;

/// <summary>A trial the caller's trial slot is for, when it is the one its worker was built
/// from.</summary>
/// <param name="Id">The trial.</param>
/// <param name="Commit">The commit it tries, which its worker reported as its recipe version.</param>
public sealed record DueTrial(Guid Id, string Commit);

/// <summary>A trial's check taken by its worker: its run, and the commit it checks.</summary>
public sealed record ClaimedTrial(Guid RunId, Guid TrialId, string Commit);

/// <summary>What a worker of a slot finds about trials when it asks for work.</summary>
public abstract record TrialSlot
{
    private TrialSlot()
    {
    }

    /// <summary>Its slot is no trial slot: it asks as any worker does.</summary>
    public sealed record NotOne : TrialSlot;

    /// <summary>Its slot is a trial slot, with no trial for it: nothing to hand it.</summary>
    public sealed record NoneDue : TrialSlot;

    /// <summary>Its slot is a trial slot, and <paramref name="Trial"/> waits for its check.</summary>
    public sealed record Due(DueTrial Trial) : TrialSlot;
}

/// <summary>
/// Trials of a recipe: a request for one check of a commit on a worker built from that commit's
/// <c>.devflow/</c>, so a recipe is tried before it is merged. A trial is <c>(project,
/// commit)</c>, a row of <c>recipe_trials</c>. While one of a project has not ended, the project
/// wants a slot of kind <see cref="WorkerSlots.Trial"/> on its setup machine, which its machine's
/// <c>sync</c> answers with the oldest such trial and its commit; one trial at a time per project,
/// a second waits, <c>wanted</c>. The machine taking the slot's key begins its building; its worker,
/// built from the recipe at the commit and reporting the commit as its version, is handed that
/// commit's check, as a <see cref="Protocol.Job.RecipeCheck"/> job on a run of kind
/// <see cref="RunKind"/>, and nothing else; its result, or its image failing to build, or its run
/// lost, ends it and moves the slot on, in the transaction that records it. A setup whose pushed
/// head is valid asks for one, and moves when it ends; so does a card's build, fix or recheck whose
/// change touches <c>.devflow/</c>, see <see cref="CardTrials"/>. See "Trying a recipe" in devflow/README.md and "Workers" in
/// devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class TrialStore(UserDb database, TimeProvider time)
{
    /// <summary>The kind of a trial's run, the one run of its one check.</summary>
    public const string RunKind = "trial";

    /// <summary>The most characters a trial's output keeps, beside its 200 lines: a build's or a
    /// check's lines are rarely more, and a longer one keeps its end.</summary>
    public const int MostOutput = Protocol.TrialBuildFailedRequest.MostOutput;

    /// <summary>How long a trial may stay <c>building</c>, from its machine taking its slot's key,
    /// before it ends <c>lost</c>: well past the machine's 30 minute build limit and its worker's
    /// start and hello, so only a worker that will never ask for the check is left by it.</summary>
    public static readonly TimeSpan BuildingLimit = TimeSpan.FromHours(1);

    /// <summary>Why a trial whose worker never took its check ended. The hour counts from the
    /// key being taken, so it includes any time the project's own holds kept the check back,
    /// and the reason names that beside the recipe and the machine: lost is no verdict on the
    /// recipe.</summary>
    public const string NeverTaken = "Its worker did not take the check within an hour of its building starting: the recipe may keep the worker program from starting or from reporting this commit as its version, its machine could not start the worker or went away, or the project's holds, such as a pause or its daily budget, kept the check back";

    /// <summary>The trial a project's trial slot is for, as SQL for project <paramref name="project"/>:
    /// the oldest not ended, with its <c>id</c> and <c>commit</c>.</summary>
    internal static string CurrentSql(string project) => $"""
        (SELECT t.id, t.commit, t.state FROM recipe_trials t
         WHERE t.project_id = {project} AND t.ended_at IS NULL
         ORDER BY t.asked LIMIT 1)
        """;

    /// <summary>
    /// Asks for a trial of <paramref name="commit"/>, a full commit id, in the user's project: a
    /// trial <c>wanted</c>, and the project's slots brought up to date in the same transaction,
    /// under the project's row, so a trial slot is wanted on its setup machine while it is placed
    /// on one. Its id, or null when the user has no such project.
    /// </summary>
    public async Task<Guid?> Ask(Guid userId, Guid projectId, string commit, CancellationToken cancellationToken)
    {
        if (!Protocol.WorkerApi.IsCommitId(commit))
        {
            throw new ArgumentException("a trial's commit is a full commit id, 40 or 64 lowercase hex digits", nameof(commit));
        }

        var now = Now();
        return await database.InUserTransaction<Guid?>(userId, async transaction =>
        {
            if (!await WorkerSlots.Lock(transaction, projectId, cancellationToken))
            {
                return null;
            }

            return await AskIn(transaction, projectId, commit, now, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>
    /// Asks for a trial of <paramref name="commit"/> inside <paramref name="transaction"/>, which
    /// runs as the project's user and holds the project's lock, as <see cref="Ask"/> takes it: a
    /// trial <c>wanted</c>, and the project's slots brought up to date. Its id. A setup whose
    /// pushed head is valid asks for one so, in the transaction that records its run.
    /// </summary>
    internal static async Task<Guid> AskIn(NpgsqlTransaction transaction, Guid projectId, string commit, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var id = await transaction.Connection!.QuerySingleAsync<Guid>(new CommandDefinition(
            """
            INSERT INTO recipe_trials (id, project_id, user_id, commit, state, asked_at)
            SELECT @id, id, user_id, @commit, 'wanted', @now FROM projects WHERE id = @projectId
            RETURNING id
            """,
            new { id = Guid.CreateVersion7(now), projectId, commit, now },
            transaction,
            cancellationToken: cancellationToken));
        await WorkerSlots.Sync(transaction, projectId, cancellationToken);
        return id;
    }

    /// <summary>
    /// What follows a trial of the project ending, inside the transaction that ended it, under the
    /// project's lock: the setup waiting for it moves by how it ended, see
    /// <see cref="Setup.SetupRunStore.TrialEnded"/>, and so does a card's run whose check it is, see
    /// <see cref="Jobs.RunStore.TrialEnded"/>; and the project's slots are brought up to date,
    /// so its trial slot is the next trial's, or not wanted. Every way a trial ends comes here.
    /// </summary>
    private static async Task Ended(NpgsqlTransaction transaction, Guid projectId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await Setup.SetupRunStore.TrialEnded(transaction, projectId, now, cancellationToken);
        await Jobs.RunStore.TrialEnded(transaction, projectId, now, cancellationToken);
        await WorkerSlots.Sync(transaction, projectId, cancellationToken);
    }

    /// <summary>
    /// The machine of <paramref name="caller"/> took the key of its slot <paramref name="slotId"/>
    /// to start its worker: for a trial slot, the trial it is for begins building, when it was
    /// still <c>wanted</c>, from now. Under the project's row, as a trial's end takes it, so the two
    /// never wait on each other the other way round. Nothing for any other slot.
    /// </summary>
    public async Task Building(MachineCaller caller, Guid slotId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var now = Now();
        await database.InUserTransaction(caller.UserId, async transaction =>
        {
            if (await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                    $"SELECT project_id FROM worker_slots WHERE id = @slotId AND machine_id = @machineId AND kind = '{WorkerSlots.Trial}' AND wanted",
                    new { slotId, caller.MachineId },
                    transaction,
                    cancellationToken: cancellationToken)) is not { } projectId
                || !await WorkerSlots.Lock(transaction, projectId, cancellationToken))
            {
                return 0;
            }

            return await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                $"""
                UPDATE recipe_trials SET state = 'building', started_at = @now
                WHERE id = (SELECT c.id FROM {CurrentSql("@projectId")} c) AND state = 'wanted'
                """,
                new { projectId, now },
                transaction,
                cancellationToken: cancellationToken));
        }, cancellationToken);
    }

    /// <summary>
    /// What the worker <paramref name="workerId"/> of <paramref name="caller"/>'s slot finds: no
    /// trial slot, a trial slot with nothing for it, or the trial its slot is for, when that has not
    /// been handed out and the worker was built from its commit, by the version it said hello with.
    /// A worker of the slot built from another commit, such as the last trial's, is handed nothing.
    /// </summary>
    public static async Task<TrialSlot> For(UserDb database, WorkerCaller caller, Guid workerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(caller);
        return await database.InUserTransaction<TrialSlot>(caller.UserId, async transaction =>
        {
            var kind = await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                "SELECT kind FROM worker_slots WHERE id = @slotId AND project_id = @projectId",
                new { slotId = caller.SlotId, projectId = caller.ProjectId },
                transaction,
                cancellationToken: cancellationToken));
            if (kind != WorkerSlots.Trial)
            {
                return new TrialSlot.NotOne();
            }

            var due = await transaction.Connection!.QuerySingleOrDefaultAsync<DueTrial>(new CommandDefinition(
                $"""
                SELECT c.id AS Id, c.commit AS Commit
                FROM {CurrentSql("@projectId")} c
                JOIN workers w ON w.project_id = @projectId AND w.id = @workerId AND w.recipe_version = c.commit
                WHERE c.state IN ('wanted', 'building')
                """,
                new { projectId = caller.ProjectId, workerId },
                transaction,
                cancellationToken: cancellationToken));
            return due is null ? new TrialSlot.NoneDue() : new TrialSlot.Due(due);
        }, cancellationToken);
    }

    /// <summary>
    /// Takes the check of <paramref name="trial"/> for the worker, inside
    /// <paramref name="transaction"/>, which runs as the project's user under the project's lock:
    /// the trial moves to <c>checking</c>, naming the worker, and a run of kind
    /// <see cref="RunKind"/> is recorded on <paramref name="branch"/>, the default branch, of its
    /// commit, with the project's check minutes, <paramref name="checkMinutes"/>, as its run's, only while it is still the slot's and not handed out.
    /// Null when it is not.
    /// </summary>
    public static async Task<ClaimedTrial?> Claim(NpgsqlTransaction transaction, Guid projectId, Guid userId, Guid workerId, DueTrial trial, string branch, string check, int checkMinutes, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(trial);
        var taken = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            UPDATE recipe_trials SET state = 'checking', started_at = coalesce(started_at, @now),
                worker = (SELECT w.name FROM workers w WHERE w.project_id = @projectId AND w.id = @workerId)
            WHERE id = @trialId AND commit = @commit AND state IN ('wanted', 'building')
              AND id = (SELECT c.id FROM {CurrentSql("@projectId")} c)
            """,
            new { projectId, workerId, trialId = trial.Id, trial.Commit, now },
            transaction,
            cancellationToken: cancellationToken));
        if (taken == 0)
        {
            return null;
        }

        var runId = Guid.CreateVersion7(now);
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO runs (id, project_id, user_id, worker_id, kind, branch, base, started_at, run_minutes, from_commit, check_command, trial_id)
            VALUES (@runId, @projectId, @userId, @workerId, '{RunKind}', @branch, @branch, @now, @minutes, @commit, @check, @trialId)
            """,
            new { runId, projectId, userId, workerId, branch, now, minutes = checkMinutes, trial.Commit, check, trialId = trial.Id },
            transaction,
            cancellationToken: cancellationToken));
        return new ClaimedTrial(runId, trial.Id, trial.Commit);
    }

    /// <summary>
    /// Ends the trial whose check ran on <paramref name="runId"/>, inside the transaction that
    /// records the run's end, under the project's lock: <c>passed</c> when its check exited 0,
    /// <c>failed</c> for any other exit code, each with the exit code and the check's last 200
    /// lines; and <c>lost</c>, with why, when the check did not run, was stopped by the owner, or
    /// its run was lost. Then what follows any trial's end, <see cref="Ended"/>.
    /// </summary>
    internal static async Task End(NpgsqlTransaction transaction, Guid projectId, Guid runId, int? exitCode, string output, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE recipe_trials t SET state = CASE WHEN @exitCode IS NULL THEN 'lost' WHEN @exitCode = 0 THEN 'passed' ELSE 'failed' END,
                exit_code = @exitCode, output = @output, ended_at = @now
            FROM runs r
            WHERE r.id = @runId AND r.project_id = @projectId AND t.id = r.trial_id AND t.ended_at IS NULL
            """,
            new { projectId, runId, exitCode, output = Cut(output), now },
            transaction,
            cancellationToken: cancellationToken));
        await Ended(transaction, projectId, now, cancellationToken);
    }

    /// <summary>
    /// Ends the project's trial that has been <c>building</c> for <see cref="BuildingLimit"/> without
    /// its check being handed out, <c>lost</c> with <see cref="NeverTaken"/>, and brings the
    /// project's slots up to date, so its slot is the next trial's, or not wanted, and its machine
    /// removes the worker and its image. A trial still <c>wanted</c> is left: its machine has not
    /// begun it, as it has begun none of its workers. Called on each read of the project, as its
    /// user, under the project's lock as a trial's end takes it. The trials ended, which may be none.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> SweepNeverTaken(UserDb database, Guid userId, Guid projectId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction<IReadOnlyList<Guid>>(userId, async transaction =>
        {
            if (!await WorkerSlots.Lock(transaction, projectId, cancellationToken))
            {
                return [];
            }

            var ended = (await transaction.Connection!.QueryAsync<Guid>(new CommandDefinition(
                """
                UPDATE recipe_trials SET state = 'lost', output = @why, ended_at = @now
                WHERE project_id = @projectId AND state = 'building' AND started_at <= @startedBefore
                RETURNING id
                """,
                new { projectId, why = NeverTaken, now, startedBefore = now - BuildingLimit },
                transaction,
                cancellationToken: cancellationToken))).ToList();
            if (ended.Count > 0)
            {
                await Ended(transaction, projectId, now, cancellationToken);
            }

            return ended;
        }, cancellationToken);
    }

    /// <summary>What ending the trial of a build that failed came to.</summary>
    public enum BuildFailure
    {
        /// <summary>Recorded, or the trial had ended already, which changes nothing.</summary>
        Recorded,

        /// <summary>No trial of a trial slot on the machine, another machine's or user's among them.</summary>
        NotFound,
    }

    /// <summary>
    /// The machine of <paramref name="caller"/> could not build the image of
    /// <paramref name="trialId"/>, for <paramref name="output"/>, the build's last lines: the trial,
    /// still waiting or building, ends <c>failed</c> with them and no exit code, and the project's
    /// slots are brought up to date. Only a trial of a project with a trial slot on that machine, and
    /// only the one its slot is for, since a trial waiting behind it was never built; one already
    /// ended keeps how it ended.
    /// </summary>
    public async Task<BuildFailure> BuildFailed(MachineCaller caller, Guid trialId, string output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(output);
        var now = Now();
        return await database.InUserTransaction(caller.UserId, async transaction =>
        {
            if (await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                    $"""
                    SELECT t.project_id FROM recipe_trials t
                    WHERE t.id = @trialId
                      AND EXISTS (SELECT 1 FROM worker_slots s WHERE s.project_id = t.project_id AND s.machine_id = @machineId AND s.kind = '{WorkerSlots.Trial}')
                      AND (t.ended_at IS NOT NULL OR t.id = (SELECT c.id FROM {CurrentSql("t.project_id")} c))
                    """,
                    new { trialId, caller.MachineId },
                    transaction,
                    cancellationToken: cancellationToken)) is not { } projectId
                || !await WorkerSlots.Lock(transaction, projectId, cancellationToken))
            {
                return BuildFailure.NotFound;
            }

            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE recipe_trials SET state = 'failed', output = @output, ended_at = @now, started_at = coalesce(started_at, @now)
                WHERE id = @trialId AND state IN ('wanted', 'building')
                """,
                new { trialId, output = Cut(output), now },
                transaction,
                cancellationToken: cancellationToken));
            await Ended(transaction, projectId, now, cancellationToken);
            return BuildFailure.Recorded;
        }, cancellationToken);
    }

    /// <summary>
    /// Ends a trial whose commit cannot be checked, its <c>.devflow/project.json</c> missing or not
    /// valid there, <c>failed</c> with <paramref name="why"/>: the recipe it tries is broken, and
    /// trying again finds the same. Under the project's lock, while it is not handed out.
    /// </summary>
    public async Task Unusable(Guid userId, Guid projectId, Guid trialId, string why, CancellationToken cancellationToken)
    {
        var now = Now();
        await database.InUserTransaction(userId, async transaction =>
        {
            if (!await WorkerSlots.Lock(transaction, projectId, cancellationToken))
            {
                return 0;
            }

            var ended = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE recipe_trials SET state = 'failed', output = @why, ended_at = @now, started_at = coalesce(started_at, @now)
                WHERE id = @trialId AND project_id = @projectId AND state IN ('wanted', 'building')
                """,
                new { projectId, trialId, why = Cut(why), now },
                transaction,
                cancellationToken: cancellationToken));
            await Ended(transaction, projectId, now, cancellationToken);
            return ended;
        }, cancellationToken);
    }

    /// <summary>The commit of the trial the project's trial slot is for, or null when none is; for
    /// the fake worker, which says hello as a trial's worker built from it.</summary>
    internal async Task<string?> CurrentCommit(Guid userId, Guid projectId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            $"SELECT c.commit FROM {CurrentSql("@projectId")} c",
            new { projectId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>The user's trial <paramref name="trialId"/> as the fake answers it, or null when
    /// they have none by that id.</summary>
    internal async Task<Jobs.FakeTrial?> Read(Guid userId, Guid trialId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<Jobs.FakeTrial>(new CommandDefinition(
            "SELECT id AS Id, commit AS Commit, state AS State, exit_code AS ExitCode, output AS Output, worker AS Worker FROM recipe_trials WHERE id = @trialId",
            new { trialId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>The last 200 lines of <paramref name="text"/>, its end kept within
    /// <see cref="MostOutput"/>.</summary>
    private static string Cut(string text)
    {
        var tail = RunStore.Tail(text);
        return tail.Length > MostOutput ? tail[^MostOutput..] : tail;
    }

    /// <summary>Now, as Postgres keeps it, to the microsecond.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }
}