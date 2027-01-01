using System.Globalization;

using Dapper;

using DevFlow.Api;
using DevFlow.CodeHost;
using DevFlow.Decisions;
using DevFlow.Features;
using DevFlow.Merging;
using DevFlow.Protocol;
using DevFlow.PullRequests;
using DevFlow.Recipes;
using DevFlow.Reviews;
using DevFlow.Settings;
using DevFlow.Stops;
using DevFlow.Workers;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Jobs;

/// <summary>What the fake worker is asked to do: take the project's next job, post the first lines
/// of its log, <see cref="FakeWorkerEndpoints.FirstLines"/>, and end it with the prepared result, whose worker id, branch and head commit it fills itself; for a review job the
/// prepared report is the verdict, as it is for a whole feature's review, and for a conflict job the prepared remerge diff is sent with
/// the merge commit it makes, when the result passed its check. With <paramref name="LeaveNoCommit"/>, a fix makes no commit, as
/// an agent that changed nothing, and names the commit it was handed; and a build makes none and
/// names none, as a run that failed before anything was pushed. For a build or a fix whose
/// result lists pictures, <paramref name="Pictures"/> holds their bytes by name, base64 in the
/// JSON, which it puts where a worker pushes them. With <paramref name="KeepRunning"/>, it takes the
/// job and sends nothing back, as a worker still at it, so the card stays where taking it put it; no result is
/// needed then. With <paramref name="ForCheck"/>, the prepared result is a check's and
/// ends the check or the card's recheck the worker is handed, as a check's worker sends it, or with
/// <paramref name="KeepRunning"/> too leaves it taken and running, its first lines posted; without
/// it, a check the worker is handed first is passed, as a recipe that works, and a recheck as a clean
/// bring in that works, and the next job taken, so a test of anything after setting up, or after a
/// bring in, never meets it. With <paramref name="Setup"/>, it says hello as a worker built
/// from no recipe, the base image itself, as a setup run's worker is started, and is handed the
/// project's setup jobs: a setup's run commits on the setup's branch, and what is staged on that
/// branch in the fake's world is what Dev flow validates there. Without <paramref name="SettingsWait"/>,
/// a project whose settings step is not done has its settings taken as accepted, as they are, as if
/// the owner had saved them, before the job is asked for, so a test of anything after setting up
/// never meets the step, as it never meets the check; with it, the step is left waiting. With
/// <paramref name="Trial"/>, it says hello in the project's trial slot as a worker built from the
/// commit of the trial that slot is for, and takes that trial's check: it posts its log as a check's
/// worker does, the check's lines and how it exited, and ends it with the prepared result, which
/// <paramref name="ForCheck"/> then names a check's, or passes it without one; a trial's check it
/// left running with <paramref name="KeepRunning"/> is ended so by its next run with
/// <paramref name="Trial"/>. A trial under way, as a valid setup asks for one, passes before a
/// setup's next job is asked for, as a check handed unasked does. With <paramref name="Changes"/>,
/// a build's commit writes each file by its path with its text, so the card's change touches it,
/// as one under <c>.devflow/</c> sends its check to a trial; every other commit the fake makes
/// changes no file. With <paramref name="Quiet"/>, it says hello and takes nothing, and is then
/// left as last heard from a minute past <see cref="RunStore.Silence"/> ago, as a worker gone
/// quiet, which no route makes otherwise; no result is needed then.</summary>
public sealed record FakeWorkerRun(Guid? ProjectId, ResultRequest? Result, bool? LeaveNoCommit = null, IReadOnlyDictionary<string, byte[]>? Pictures = null, bool? KeepRunning = null, bool? ForCheck = null, bool? Setup = null, bool? SettingsWait = null, bool? Trial = null, IReadOnlyDictionary<string, string>? Changes = null, bool? Quiet = null);

/// <summary>What the fake asks for: a trial of <paramref name="Commit"/> in the caller's project,
/// as the slices after this one ask for one.</summary>
public sealed record FakeTrialAsk(Guid? ProjectId, string? Commit);

/// <summary>What <c>POST /devflow/api/fake/copies/{id}</c> takes: the state the fake's machine or
/// worker moves a copy to, its address once it is up, and why it failed; and, moving it up, how many
/// minutes ago it was up, so a test shows a copy near its end, which the clock of a running platform
/// never reaches in a test's time.</summary>
public sealed record FakeCopyMove(string? State, string? Address, string? Problem, int? UpMinutesAgo = null);

/// <summary>A trial as the fake answers it, for a test to read how it ended.</summary>
public sealed record FakeTrial(Guid Id, string Commit, string State, int? ExitCode, string? Output, string? Worker);

/// <summary>What the fake worker did: the job it took, its kind, its card, or for a conflict or a
/// reading its feature, null for a check, the commit it left on the branch, or for a review the commit it reviewed,
/// null for a build or a conflict that left none and for a reading; and the brief the job carried,
/// so a test reads what the agent would have been asked.</summary>
public sealed record FakeWorkerRan(Guid JobId, string Kind, int? Card, string Branch, string? HeadCommit, string Brief);

/// <summary>
/// The fake worker, in the fake mode only, under the <c>Api</c> policy and the origin check, acting
/// on the caller's own project: one call says hello in the project as a worker on the image
/// expected, takes its next job through the same <see cref="Dispatcher"/> a real worker asks, makes
/// a commit on the job's branch in the fake code host for a build, on its head for a fix, of a card
/// or of a whole feature, the second only when its result passed, a merge
/// commit of the default branch's on a feature's branch for a conflict, or none for a review of a
/// card or of a whole feature, which names the commit it was handed, and completes the job with the prepared result through the same code a
/// real worker's result goes through. So an acceptance test drives the whole chain without a
/// container. Left out of the schema, as every fake address is. See "Jobs"
/// in devflow/README.md.
/// </summary>
public static class FakeWorkerEndpoints
{
    /// <summary>The fake worker's id, the same in every project.</summary>
    public static readonly Guid WorkerId = Guid.Parse("0190a8f0-0000-7000-8000-00000000fa4e");

    /// <summary>Its name, as its project's workers list it.</summary>
    public const string Name = "devflow-fake-worker";

    /// <summary>The name of its machine, one per user, as the Machines page lists it.</summary>
    public const string MachineName = "devflow-fake-machine";

    /// <summary>The program version its machine is stored with. It tells the fake's machine apart
    /// from one the user enrolled under the same name: the fake's has no key, so no hello ever
    /// replaces it, and the fake never takes the user's.</summary>
    private const string MachineVersion = "fake";

    /// <summary>Why a job ends when the fake's git made no commit on its branch.</summary>
    public const string NoCommit = "The fake's git made no commit on the job's branch";

    /// <summary>The lines every job the fake worker takes posts to its log, at
    /// <paramref name="now"/>: the worker's own line, then what the agent wrote and a tool it
    /// called, as a real run's first post holds them.</summary>
    public static LogRequest FirstLines(Job job, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(job);
        return new LogRequest(WorkerId,
        [
            new LogLine(1, now, LogKinds.System, $"Cloning {job.Repository.Owner}/{job.Repository.Name} at {job.Base}"),
            new LogLine(2, now, LogKinds.Text, "Reading the card and the code it touches."),
            new LogLine(3, now, LogKinds.Tool, "Read README.md"),
        ]);
    }

    public static IEndpointRouteBuilder MapFakeWorker(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        routes.MapPost("/devflow/api/fake/worker/run", Run)
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .ExcludeFromDescription();
        // Callers of trials come in later slices; until then, the fake asks for one and reads it.
        routes.MapPost("/devflow/api/fake/trials", AskTrial)
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .ExcludeFromDescription();
        routes.MapGet("/devflow/api/fake/trials/{id:guid}", ReadTrial)
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .ExcludeFromDescription();
        // The machine and the worker that build, start and report a copy come in later cards; until
        // then, the fake takes a copy through its states, as they will report them.
        routes.MapPost("/devflow/api/fake/copies/{id:guid}", MoveCopy)
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .ExcludeFromDescription();
        return routes;
    }

    /// <summary>
    /// The project's next job for the fake worker, as <see cref="Dispatcher.Next"/> hands it. A
    /// claim skips a row another transaction holds, which is right for a real worker, who asks again
    /// a moment later, but the fake asks once, for a test. So when nothing is handed, it waits for
    /// whoever holds the rows of the project's cards, features and setups, by locking them without
    /// skipping in a transaction of its own that it ends at once, and asks exactly once more. No
    /// sleep and no loop: with nothing held, the second ask answers as the first. Fake mode only.
    /// </summary>
    private static async Task<NextJob> Next(UserDb database, Dispatcher dispatcher, WorkerCaller caller, CancellationToken cancellationToken)
    {
        var next = await dispatcher.Next(caller, WorkerId, cancellationToken);
        if (next is NextJob.Handed)
        {
            return next;
        }

        await database.InUserTransaction(caller.UserId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            SELECT 1 FROM cards WHERE project_id = @projectId FOR UPDATE;
            SELECT 1 FROM features WHERE project_id = @projectId FOR UPDATE;
            SELECT 1 FROM setups WHERE project_id = @projectId FOR UPDATE;
            """,
            new { projectId = caller.ProjectId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return await dispatcher.Next(caller, WorkerId, cancellationToken);
    }

    /// <summary>
    /// The fake worker's slot in the project, on a machine of its own, so it takes jobs as the
    /// worker of a slot, as every worker does, and the e2e suite needs no machine and no machine
    /// program. The machine is the user's, made at its first run and seen at each, and the slot,
    /// worker, setup or trial as the run asks, number 1, is made wanted at each run: no placement wants
    /// it, so a change to what the project wants marks it not wanted, and the fake's next run
    /// wants it again. The machine never syncs, so the slot is never deleted. Fake mode only.
    /// </summary>
    private static Task<Guid> SlotOf(UserDb database, Guid userId, Guid projectId, string kind, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.InUserTransaction(userId, async transaction =>
        {
            // One machine per user, however many runs ask for it at once.
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_xact_lock(hashtextextended('devflow-fake-machine:' || @userId::text, 0))",
                new { userId },
                transaction,
                cancellationToken: cancellationToken));
            var machine = await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                "UPDATE machines SET last_seen_at = @now WHERE name = @name AND program_version = @version RETURNING id",
                new { name = MachineName, version = MachineVersion, now },
                transaction,
                cancellationToken: cancellationToken))
                ?? await transaction.Connection!.QuerySingleAsync<Guid>(new CommandDefinition(
                    """
                    INSERT INTO machines (id, user_id, name, os, arch, program_version, docker, first_seen_at, last_seen_at)
                    VALUES (uuidv7(), @userId, @name, 'linux', 'arm64', @version, 'running', @now, @now)
                    RETURNING id
                    """,
                    new { userId, name = MachineName, version = MachineVersion, now },
                    transaction,
                    cancellationToken: cancellationToken));
            return await transaction.Connection!.QuerySingleAsync<Guid>(new CommandDefinition(
                """
                INSERT INTO worker_slots (id, project_id, machine_id, user_id, kind, number, wanted)
                VALUES (uuidv7(), @projectId, @machine, @userId, @kind, 1, true)
                ON CONFLICT (project_id, machine_id, kind, number) DO UPDATE SET wanted = true
                RETURNING id
                """,
                new { projectId, machine, userId, kind },
                transaction,
                cancellationToken: cancellationToken));
        }, cancellationToken);

    private static async Task<Results<Ok<FakeWorkerRan>, NoContent, ProblemHttpResult>> Run(
        FakeWorkerRun request,
        HttpContext context,
        [FromServices] FakeCodeHost fake,
        [FromServices] Dispatcher dispatcher,
        [FromServices] WorkerStore workers,
        [FromServices] WorkerImage image,
        [FromServices] UserDb database,
        [FromServices] Values.ProjectValues values,
        [FromServices] PullRequestOpener opener,
        [FromServices] ReviewPoster poster,
        [FromServices] MergeChecker merger,
        [FromServices] DecisionIssues decisions,
        [FromServices] LandedCards landed,
        [FromServices] FeatureEnds ends,
        [FromServices] FeatureReadiness readiness,
        [FromServices] StopMarker marker,
        [FromServices] Readings.QuestionComments questions,
        [FromServices] Readings.RefusalMarker refusals,
        [FromServices] Setup.SetupLoop setups,
        [FromServices] RunLogFeed feed,
        [FromServices] Trials.TrialStore trials,
        [FromServices] TimeProvider time)
    {
        var cancellationToken = context.RequestAborted;
        var keepRunning = request.KeepRunning == true;
        if (request.ProjectId is not { } projectId || (request.Result is null && !keepRunning && request.Trial != true && request.Quiet != true))
        {
            return Invalid("project_id and result are both required, unless keep_running, trial or quiet is true");
        }

        // The prepared result is checked before a job is taken, with stand ins for what the fake
        // fills, so a result that breaks a rule leaves the card where it was.
        var forCheck = request.ForCheck == true;
        if (request.Result is { } given && JobEndpoints.Errors(given with { WorkerId = WorkerId, Branch = "devflow/0", HeadCommit = null }, forCheck ? Job.RecipeCheck : null) is { Count: > 0 } errors)
        {
            return Invalid(string.Join("; ", errors.Select(pair => $"result.{pair.Key} {pair.Value[0]}")));
        }

        var userId = context.UserId();
        if (await workers.List(userId, projectId, image.Name, cancellationToken) is not { } list)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such project", detail: "the project does not exist");
        }

        if (request.Trial == true)
        {
            return await RunTrial(request, projectId, userId, database, dispatcher, workers, image, values, feed, fake, trials, setups, time, cancellationToken);
        }

        // A trial under way, such as the one a valid setup asked for, passes before a setup's next
        // job is asked for, as a check handed unasked does, so a test of what follows a setup run
        // never meets it; a test of the trial runs it with trial.
        if (request.Setup == true && await trials.CurrentCommit(userId, projectId, cancellationToken) is not null)
        {
            await RunTrial(new FakeWorkerRun(projectId, null), projectId, userId, database, dispatcher, workers, image, values, feed, fake, trials, setups, time, cancellationToken);
        }

        var kind = request.Setup == true ? Placements.WorkerSlots.Setup : Placements.WorkerSlots.Worker;
        var caller = new WorkerCaller(projectId, userId, await SlotOf(database, userId, projectId, kind, Now(time), cancellationToken));
        if (request.SettingsWait != true)
        {
            await Projects.ProjectSettingsStore.AcceptAsTheyAre(database, userId, projectId, Now(time), cancellationToken);
        }

        await workers.Hello(caller, new WorkerHello(WorkerId, Name, request.Setup == true ? WorkerApi.NoVersion : list.RecipeVersion ?? "fake", image.Name), cancellationToken);
        if (request.Quiet == true)
        {
            // Heard from last a minute past the silence that makes a worker a problem, as one gone
            // quiet; it takes nothing.
            await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE workers SET last_seen_at = @heard WHERE project_id = @projectId AND id = @worker",
                new { heard = Now(time) - RunStore.Silence - TimeSpan.FromMinutes(1), projectId, worker = WorkerId },
                transaction,
                cancellationToken: cancellationToken)), cancellationToken);
            return TypedResults.NoContent();
        }

        // Whether a finished feature needs its review, or is ready, is decided on the minute, and an
        // approved card due for it is checked for a merge; a worker asks after a minute has, so the
        // fake does both first, and a test that reads a project and then asks finds its feature's
        // review as a worker would, or stages CI on a card's head and asks to have it checked.
        await merger.CheckPending(projectId, userId, cancellationToken);
        await readiness.DecidePending(projectId, userId, cancellationToken);
        if (await Next(database, dispatcher, caller, cancellationToken) is not NextJob.Handed { Job: var job }
            || await workers.RepositoryOf(caller, cancellationToken) is not { } repository)
        {
            return TypedResults.NoContent();
        }

        if (job.Kind == Job.RecipeCheck && !forCheck)
        {
            // Not the job the test prepared a result for: the check passes, as a recipe that works
            // would, and the worker asks again.
            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, PassedCheck(job.Branch), Now(time), cancellationToken);
            if (await Next(database, dispatcher, caller, cancellationToken) is not NextJob.Handed { Job: var next })
            {
                return TypedResults.NoContent();
            }

            job = next;
        }

        if (job.Kind == Job.Recheck && !forCheck)
        {
            // Not the job the test prepared a result for: the recheck of a clean bring in passes, as
            // the check of a merge that works would, its card is checked for a merge as on the next
            // minute, and the worker asks again.
            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, PassedCheck(job.Branch), Now(time), cancellationToken);
            await merger.CheckPending(projectId, userId, cancellationToken);
            if (await Next(database, dispatcher, caller, cancellationToken) is not NextJob.Handed { Job: var after })
            {
                return TypedResults.NoContent();
            }

            job = after;
        }

        // The first lines of its log are posted as a worker posts them, through the same code, so a
        // run the fake ends has its log as a real worker's has.
        await JobEndpoints.Hear(database, values, feed, caller, job.JobId, WorkerId, FirstLines(job, Now(time)), Now(time), cancellationToken);
        if (forCheck)
        {
            if (job.Kind is not (Job.RecipeCheck or Job.Recheck))
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Not a check", detail: $"the job handed out is a {job.Kind}, not a check; it was taken and is left running");
            }

            if (keepRunning)
            {
                // A check taken and still running, as a worker at it: nothing comes back.
                return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, null, job.Brief));
            }

            // A check and a recheck read the commit they were handed and push nothing, so they name
            // no commit; a recheck's card is checked for a merge, or a fix, on the next minute for a
            // real worker, and the fake waits for it.
            var checkedOne = request.Result! with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = null };
            if (JobEndpoints.Read(checkedOne, job.Kind) is not { } checkResult)
            {
                return Invalid(string.Join("; ", JobEndpoints.Errors(checkedOne, job.Kind).Select(pair => $"result.{pair.Key} {pair.Value[0]}")));
            }

            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, checkResult, Now(time), cancellationToken);
            if (job.Kind == Job.Recheck)
            {
                await merger.CheckPending(projectId, userId, cancellationToken);
            }

            return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, job.ToRecheck?.Commit, job.Brief));
        }

        if (keepRunning)
        {
            // Taken and still running, its first lines posted: nothing is pushed and no result
            // comes back.
            return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, null, job.Brief));
        }

        // Checked above: a result is given unless the job keeps running.
        var prepared = request.Result!;
        var now = time.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        if (job.ToRead is not null)
        {
            // A reading reads the code and changes nothing, so it names no commit.
            var read = prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = null };
            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, JobEndpoints.Read(read)!, now, cancellationToken);
            // The questions' comment is posted, a refused card marked and a stopped card marked, on
            // the next minute for a real worker; the fake worker waits for each, and the label of a
            // card queued again comes off.
            await questions.PostPending(projectId, userId, cancellationToken);
            await refusals.MarkPending(projectId, userId, cancellationToken);
            await marker.MarkPending(projectId, userId, cancellationToken);
            return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, null, job.Brief));
        }

        if (job.ToReview is { } toReview)
        {
            // A review reads the commit it was handed and changes nothing.
            var reviewed = prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = prepared.Outcome == ResultRequest.Succeeded ? toReview.Commit : null };
            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, JobEndpoints.Read(reviewed)!, now, cancellationToken);
            // Its copy is posted, an approved card checked for a merge, its decisions' issues opened,
            // a landed card's issue told, the end of a feature whose cards are now all done run, and
            // a stopped card marked, on the next minute or right after for a real worker; the fake
            // worker waits for all of it.
            await poster.PostPending(projectId, userId, cancellationToken);
            await merger.CheckPending(projectId, userId, cancellationToken);
            await decisions.OpenPending(projectId, userId, cancellationToken);
            await landed.TellPending(projectId, userId, cancellationToken);
            await ends.EndPending(projectId, userId, cancellationToken);
            await readiness.DecidePending(projectId, userId, cancellationToken);
            await marker.MarkPending(projectId, userId, cancellationToken);
            await setups.TendPending(projectId, userId, cancellationToken);
            return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, toReview.Commit, job.Brief));
        }

        if (job.ToReviewFeature is { } toReviewFeature)
        {
            // A whole feature's review reads the commit it was handed and changes nothing.
            var reviewed = prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = prepared.Outcome == ResultRequest.Succeeded ? toReviewFeature.Commit : null };
            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, JobEndpoints.Read(reviewed)!, now, cancellationToken);
            // Its copy is posted and whether the feature is ready read, on the next minute for a
            // real worker; the fake worker waits for both.
            await poster.PostPending(projectId, userId, cancellationToken);
            await readiness.DecidePending(projectId, userId, cancellationToken);
            return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, toReviewFeature.Commit, job.Brief));
        }

        var committer = new Committer(job.Committer.Name, job.Committer.Email);

        if (job.Kind == Job.Setup)
        {
            // A setup commits on its branch, a fix from the commit it was handed and a first run
            // from the default branch, as the worker pushes whatever its agent left; what it pushed
            // is validated as a real result is, and its pull request opened as on the minute.
            if (!await fake.HasBranch(userId, repository, job.Base, cancellationToken))
            {
                await fake.CommitOnBranch(userId, repository, job.Base, job.Base, "The first commit, by the fake worker", committer, cancellationToken);
            }

            var from = job.ToFix is not null || await fake.HasBranch(userId, repository, job.Branch, cancellationToken) ? job.Branch : job.Base;
            var setupCommit = request.LeaveNoCommit == true
                ? job.ToFix?.Commit
                : await fake.CommitOnBranch(userId, repository, job.Branch, from, "Set up Dev flow, by the fake worker", committer, cancellationToken);
            var setupResult = JobEndpoints.Read(prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = setupCommit, Check = null })!;
            if (await Setup.SetupFiles.Validated(fake, userId, repository, setupResult, cancellationToken) is not { } validated)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The fake did not answer", detail: "what the setup pushed could not be read to validate it; the job is left running");
            }

            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, validated, now, cancellationToken);
            await setups.TendPending(projectId, userId, cancellationToken);
            return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, null, job.Branch, setupCommit, job.Brief));
        }

        if (job.ToResolve is { } toResolve)
        {
            // A conflict brings the default branch's commit into the feature's branch as one merge
            // commit, pushed, as a worker pushes it, only when the agent succeeded and its check
            // passed; the remerge diff is the prepared one.
            var passed = prepared.Outcome == ResultRequest.Succeeded && prepared.Check is { ExitCode: 0 } && request.LeaveNoCommit != true;
            var merged = passed
                ? await fake.MergeOnBranch(userId, repository, job.Branch, toResolve.FeatureCommit, toResolve.DefaultCommit,
                    string.Create(CultureInfo.InvariantCulture, $"Merge {job.Base} into {job.Branch}, by the fake worker"), committer, cancellationToken)
                : null;
            var resolved = passed && merged is null
                ? prepared with { WorkerId = WorkerId, Outcome = ResultRequest.Failed, Report = null, Failure = new RunFailure(NoCommit, false), Check = null, Branch = job.Branch, HeadCommit = null, RemergeDiff = null }
                : prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = merged, RemergeDiff = merged is null ? null : prepared.RemergeDiff };
            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, JobEndpoints.Read(resolved)!, now, cancellationToken);
            // The feature's end goes on, and its review is decided, on the next minute for a real
            // worker; the fake waits for both.
            await ends.EndPending(projectId, userId, cancellationToken);
            await readiness.DecidePending(projectId, userId, cancellationToken);
            return passed && merged is null
                ? TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The fake's git failed", detail: "no merge commit was made on the feature's branch, so the job ended as a failure outside it and the feature is resolving again")
                : TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, merged, job.Brief));
        }

        // Each picture the result lists, on pr-screenshots under the commit's folder, as a worker
        // pushes them; one the request gave no bytes for stays missing.
        void PutPictures(ResultRequest sent, string commit)
        {
            foreach (var name in sent.Screenshots?.Names ?? [])
            {
                if (request.Pictures?.GetValueOrDefault(name) is { } bytes)
                {
                    fake.PutFile(userId, repository, $"{PageShots.Folder(job.Card!.Number, commit)}/{name}.png", PageShots.Branch, bytes);
                }
            }
        }

        if (job.ToFix is { } feature && job.Kind == Job.FeatureFix)
        {
            // A feature's fix continues the feature's branch from the commit it was handed, pushed
            // by the app, listed among the branch's changes as GitHub lists a push, only when the agent succeeded with a done report and
            // its check passed; with leave_no_commit it names the commit it was handed, as an agent that changed nothing.
            // A fix the owner stopped pushes what it did, as a worker does.
            var passed = (prepared.Outcome == ResultRequest.Succeeded
                && prepared.Report is { } report && Report.TryRead(report, out var read, out _) && read.Outcome == ReportOutcome.Done
                && prepared.Check is { ExitCode: 0 }) || prepared.Outcome == ResultRequest.Stopped;
            var pushed = request.LeaveNoCommit == true ? feature.Commit
                : passed ? await fake.Push(userId, repository, job.Branch, string.Create(CultureInfo.InvariantCulture, $"Fix the feature #{job.Card!.Number}, by the fake worker"), FakeCodeHost.AppLogin, cancellationToken)
                : null;
            var lost = passed && request.LeaveNoCommit != true && pushed is null;
            var answered = lost
                ? prepared with { WorkerId = WorkerId, Outcome = ResultRequest.Failed, Report = null, Failure = new RunFailure(NoCommit, false), Check = null, Branch = job.Branch, HeadCommit = null }
                : prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = pushed };
            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, JobEndpoints.Read(answered)!, now, cancellationToken);
            // Whether the feature is reviewed again is decided on the minute, once its watch has
            // read the push; the fake worker runs it, as for a review.
            await readiness.DecidePending(projectId, userId, cancellationToken);
            return lost
                ? TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The fake's git failed", detail: "no commit was made on the feature's branch, so the job ended as a failure outside it and the feature is fixing again")
                : TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, pushed, job.Brief));
        }

        if (job.ToFix is { } toFix)
        {
            // A fix continues the card's branch from the commit it was handed, as a push would.
            var fixedUp = request.LeaveNoCommit == true
                ? toFix.Commit
                : await fake.CommitOnBranch(userId, repository, job.Branch, job.Branch, string.Create(CultureInfo.InvariantCulture, $"Fix #{job.Card!.Number}, by the fake worker"), committer, cancellationToken);
            var result = fixedUp is null
                ? prepared with { WorkerId = WorkerId, Outcome = ResultRequest.Failed, Report = null, Failure = new RunFailure(NoCommit, false), Check = null, Branch = job.Branch, HeadCommit = null }
                : prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = fixedUp };
            if (fixedUp is not null)
            {
                PutPictures(result, fixedUp);
            }

            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, JobEndpoints.Read(result)!, now, cancellationToken);
            await marker.MarkPending(projectId, userId, cancellationToken);
            return fixedUp is null
                ? TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The fake's git failed", detail: "no commit was made on the job's branch, so the job ended as a failure outside the card and the card is fixing again")
                : TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, fixedUp, job.Brief));
        }

        var message = string.Create(CultureInfo.InvariantCulture, $"Build #{job.Card!.Number}, by the fake worker");
        // A repository has a commit on its default branch before anything is built on it, so a
        // pull request has a base to go into; the fake's own git starts empty.
        if (!await fake.HasBranch(userId, repository, job.Base, cancellationToken))
        {
            await fake.CommitOnBranch(userId, repository, job.Base, job.Base, "The first commit, by the fake worker", committer, cancellationToken);
        }

        if (request.LeaveNoCommit == true)
        {
            // Nothing pushed, as a run that failed before it got that far: the branch stays where
            // it was, and the result names no commit.
            var unpushed = prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = null };
            await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, JobEndpoints.Read(unpushed)!, now, cancellationToken);
            await marker.MarkPending(projectId, userId, cancellationToken);
            return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, null, job.Brief));
        }

        var commit = await fake.CommitOnBranch(userId, repository, job.Branch, job.Base, message, committer, cancellationToken, request.Changes);
        // With no commit the chain did not get as far as the prepared result says, so the job ends
        // as a failure outside the card instead: the card goes back to queued, as it would for a
        // real worker whose push failed, rather than moving on with nothing on its branch.
        var sent = commit is null
            ? prepared with { WorkerId = WorkerId, Outcome = ResultRequest.Failed, Report = null, Failure = new RunFailure(NoCommit, false), Check = null, Branch = job.Branch, HeadCommit = null }
            : prepared with { WorkerId = WorkerId, Branch = job.Branch, HeadCommit = commit };
        if (commit is not null)
        {
            PutPictures(sent, commit);
        }

        await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, JobEndpoints.Read(sent)!, now, cancellationToken);
        // A real worker's result is answered without waiting for GitHub, and its pull request opens
        // on the next minute; the fake worker waits for it, so a test sees it as soon as it answers.
        await opener.OpenPending(projectId, userId, cancellationToken);
        await marker.MarkPending(projectId, userId, cancellationToken);
        return commit is null
            ? TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The fake's git failed", detail: "no commit was made on the job's branch, so the job ended as a failure outside the card and the card is queued again")
            : TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, job.Card?.Number, job.Branch, commit, job.Brief));
    }

    /// <summary>
    /// The fake worker as a trial's: in the project's trial slot, saying hello as built from the
    /// commit of the trial the slot is for, it takes that trial's check through the dispatcher,
    /// posts the check's log, its first line, each line of the check's output and how it exited, as
    /// a check's worker posts them, and ends it with the prepared result, or a passed check. A
    /// trial's check it left running with <c>keep_running</c> is ended by its next run so, with no
    /// new check taken. The project's setup is tended after, as after a setup's run, so a setup
    /// whose trial passed opens its pull request.
    /// </summary>
    private static async Task<Results<Ok<FakeWorkerRan>, NoContent, ProblemHttpResult>> RunTrial(
        FakeWorkerRun request, Guid projectId, Guid userId, UserDb database, Dispatcher dispatcher, WorkerStore workers, WorkerImage image,
        Values.ProjectValues values, RunLogFeed feed, ICodeHost fake, Trials.TrialStore trials, Setup.SetupLoop setups, TimeProvider time, CancellationToken cancellationToken)
    {
        if (await trials.CurrentCommit(userId, projectId, cancellationToken) is not { } commit)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "No trial", detail: "no trial of the project waits");
        }

        var caller = new WorkerCaller(projectId, userId, await SlotOf(database, userId, projectId, Placements.WorkerSlots.Trial, Now(time), cancellationToken));
        var held = await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<(Guid, string)?>(new CommandDefinition(
            $"SELECT id, branch FROM runs WHERE project_id = @projectId AND kind = '{Trials.TrialStore.RunKind}' AND finished_at IS NULL AND worker_id = @workerId",
            new { projectId, workerId = WorkerId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        Job? job = null;
        string branch;
        if (held is var (_, heldBranch))
        {
            branch = heldBranch;
        }
        else
        {
            await workers.Hello(caller, new WorkerHello(WorkerId, Name, commit, image.Name), cancellationToken);
            if (await Next(database, dispatcher, caller, cancellationToken) is not NextJob.Handed { Job: var handed })
            {
                return TypedResults.NoContent();
            }

            (job, branch) = (handed, handed.Branch);
        }

        var prepared = request.ForCheck == true && request.Result is { } given ? given : null;
        var result = (prepared ?? new ResultRequest(WorkerId, ResultRequest.Succeeded, null, null, new CheckResult(0, PassedOutput), branch, null, null,
            System.Text.Json.JsonSerializer.SerializeToElement(new { }), 0, "")) with
        { WorkerId = WorkerId, Branch = branch, HeadCommit = null };
        if (JobEndpoints.Read(result, Job.RecipeCheck) is not { } checkResult)
        {
            return Invalid(string.Join("; ", JobEndpoints.Errors(result, Job.RecipeCheck).Select(pair => $"result.{pair.Key} {pair.Value[0]}")));
        }

        if (job is null)
        {
            var heldId = held!.Value.Item1;
            await JobEndpoints.Complete(database, values, feed, fake, caller, heldId, WorkerId, checkResult, Now(time), cancellationToken);
            await setups.TendPending(projectId, userId, cancellationToken);
            return TypedResults.Ok(new FakeWorkerRan(heldId, Job.RecipeCheck, null, branch, commit, ""));
        }

        var now = Now(time);
        var lines = new List<LogLine> { new(1, now, LogKinds.System, $"Checking {job.Repository.Owner}/{job.Repository.Name} at {commit}, a trial of its recipe") };
        foreach (var text in (checkResult.CheckOutput ?? "").Split('\n'))
        {
            lines.Add(new(lines.Count + 1, now, LogKinds.Check, text.Length == 0 ? " " : text));
        }

        lines.Add(new(lines.Count + 1, now, LogKinds.System, checkResult.CheckExitCode is { } exit
            ? string.Create(CultureInfo.InvariantCulture, $"The check exited with {exit}.")
            : "The check did not run."));
        await JobEndpoints.Hear(database, values, feed, caller, job.JobId, WorkerId, new LogRequest(WorkerId, lines), now, cancellationToken);
        if (request.KeepRunning == true)
        {
            return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, null, job.Branch, commit, job.Brief));
        }

        await JobEndpoints.Complete(database, values, feed, fake, caller, job.JobId, WorkerId, checkResult, now, cancellationToken);
        await setups.TendPending(projectId, userId, cancellationToken);
        return TypedResults.Ok(new FakeWorkerRan(job.JobId, job.Kind, null, job.Branch, commit, job.Brief));
    }

    private static async Task<Results<Ok<FakeTrial>, ProblemHttpResult>> AskTrial(FakeTrialAsk request, HttpContext context, [FromServices] Trials.TrialStore trials)
    {
        if (request.ProjectId is not { } projectId || !WorkerApi.IsCommitId(request.Commit))
        {
            return Invalid("project_id, and commit, a full commit id, are both required");
        }

        return await trials.Ask(context.UserId(), projectId, request.Commit!, context.RequestAborted) is { } id
            && await trials.Read(context.UserId(), id, context.RequestAborted) is { } trial
            ? TypedResults.Ok(trial)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such project", detail: "the project does not exist");
    }

    private static async Task<Results<Ok<FakeTrial>, ProblemHttpResult>> ReadTrial(Guid id, HttpContext context, [FromServices] Trials.TrialStore trials) =>
        await trials.Read(context.UserId(), id, context.RequestAborted) is { } trial
            ? TypedResults.Ok(trial)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such trial", detail: "the trial does not exist");

    private static async Task<Results<NoContent, ProblemHttpResult>> MoveCopy(Guid id, FakeCopyMove request, HttpContext context, [FromServices] Copies.CopyStore copies, [FromServices] TimeProvider time)
    {
        if (request.State is not { } state || !(Copies.CopyStates.Forward.Contains(state) || state == Copies.CopyStates.Failed))
        {
            return Invalid("state is one of waiting, building, starting, up and failed");
        }

        if (request.UpMinutesAgo is < 0 or > 600)
        {
            return Invalid("up_minutes_ago is 0 to 600");
        }

        return await copies.Move(context.UserId(), id, state, request.Address, request.Problem, context.RequestAborted,
            request.UpMinutesAgo is { } ago ? time.GetUtcNow() - TimeSpan.FromMinutes(ago) : null) switch
        {
            Copies.CopyMoved.Moved => TypedResults.NoContent(),
            Copies.CopyMoved.NoCopy => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such copy", detail: "the copy does not exist"),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Not now", detail: "the copy has ended, or does not move to that state from where it is: up takes an address, failed a problem"),
        };
    }

    /// <summary>What the fake sends for a check it passes unasked: the check ran and exited 0, and
    /// the project has no pages to show.</summary>
    public const string PassedOutput = "The fake's check passed";

    private static RunResult PassedCheck(string branch) =>
        new(true, null, null, false, 0, PassedOutput, branch, null, null, System.Text.Json.JsonSerializer.SerializeToElement(new { }), 0, "", Screenshots: new ResultScreenshots([], PageShots.NoPages));

    /// <summary>Now, as Postgres keeps it, to the microsecond.</summary>
    private static DateTimeOffset Now(TimeProvider time)
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    private static ProblemHttpResult Invalid(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "The request breaks a rule", detail: detail);
}