using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using DevFlow.Protocol;
using DevFlow.Worker.Agents;

namespace DevFlow.Worker.Build;

/// <summary>
/// One build job, from the job Dev flow handed out to the result it gets back, as Settled in the
/// slice "The worker builds and pushes"; a fix job is carried the same way, on the card's branch
/// from the commit it was handed, see "Fixing" in devflow/README.md; and a conflict job too, on the
/// feature's branch from the commit it was handed, with the default branch's commit beside it, held
/// to one merge commit of the two and pushed only once its check passed, see "A conflict" there; and
/// a whole feature's fix as a card's fix, on the feature's branch, pushed only once its agent reported
/// it done and its check passed, see "Fixing a feature" there; and a setup job as a build with no
/// card and no check, on the setup's branch, whose files Dev flow validates, see "Setting up a
/// project" there. Root clones the repository with the push key into a bare
/// repository of its own; the agent clones that, through a bundle root writes in a folder only root
/// can write, into its working copy, and works
/// there as <c>agent</c> within the time limit; what it left uncommitted is committed in its copy,
/// as it; root fetches its branch back; the check runs as <c>agent</c> on a clean clone of that
/// commit; root pushes it, never forced, and for a card's build or fix only when it holds a commit
/// beyond its base; the result goes to Dev flow; and the job's folders are
/// removed. See "The worker" in devflow/README.md, and "Workers" in
/// devflow/docs/devflow-architecture.md for why.
/// </summary>
internal sealed partial class BuildJob(DevFlowClient devFlow, Guid workerId, JobTools tools, TimeProvider time, WorkerLog log)
    : WorkerJob(devFlow, workerId, tools, time, log)
{
    /// <summary>The message of the commit the worker makes of what the agent left uncommitted.</summary>
    public const string LeftUncommitted = "Work the agent left uncommitted";

    /// <summary>The message of the commit the worker makes of what the copy held when the owner
    /// stopped the run.</summary>
    public const string StoppedWork = "Work in progress, stopped by the owner";

    /// <summary>The longest the check may take when the job says nothing, from a Dev flow before the
    /// project's <c>check_minutes</c>.</summary>
    public static readonly TimeSpan CheckLimit = TimeSpan.FromMinutes(30);

    /// <summary>The longest <paramref name="job"/>'s check may take: the project's check minutes the
    /// job carried, or <see cref="CheckLimit"/> when it carried none, or none above zero.</summary>
    internal static TimeSpan CheckLimitOf(Job job) =>
        job.Limits.CheckMinutes is > 0 and var minutes ? TimeSpan.FromMinutes(minutes) : CheckLimit;

    /// <summary>The variable every check finds its cache in, <see cref="AgentUser.Cache"/>, which it
    /// may use to keep its build caches between checks on the worker, or ignore.</summary>
    public const string CacheDirVariable = "DEVFLOW_CACHE_DIR";

    /// <summary>The variable a card's check finds the commit its branch was made from in, so it can
    /// scope itself to what the card changed; see <see cref="BaseOf"/>.</summary>
    public const string BaseCommitVariable = "DEVFLOW_BASE_COMMIT";

    /// <summary>How often the worker says again that the check runs, which marks it seen: under
    /// Dev flow's 10 minutes, after which a run handed out its minutes and 10 more ago is lost.</summary>
    public static readonly TimeSpan SeenEvery = TimeSpan.FromMinutes(5);

    /// <summary>Runs the job <paramref name="answer"/> holds to its end and sends its result. Only
    /// stopping ends it early, with the folders removed and no result, so Dev flow finds the run
    /// lost and hands the card out again.</summary>
    public async Task Run(JsonElement answer, CancellationToken stopping)
    {
        Job? job;
        try
        {
            job = answer.Deserialize<Job>(WorkerApi.Json);
        }
        catch (JsonException)
        {
            job = null;
        }

        // The project's values the job carried are scrubbed from every line logged while it runs,
        // and forgotten with it.
        using var hidden = Log.Hiding(job?.Values);
        if (job is { Kind: Job.RecipeCheck, ToCheck: { } toCheck })
        {
            await RunCheck(job, toCheck, stopping);
            return;
        }

        if (job is { Kind: Job.Recheck, ToRecheck: { } toRecheck })
        {
            await RunRecheck(job, toRecheck, stopping);
            return;
        }

        // A setup is no card's: it sets the project up on a branch of its own.
        var setup = job is { Kind: Job.Setup, Card: null };
        if (job is null || !(setup || (job.Card is not null && (job.Kind == Job.Build || (job.Kind is Job.Fix or Job.FeatureFix && job.ToFix is not null) || (job.Kind == Job.Conflict && job.ToResolve is not null)))))
        {
            Log.Write("The job is not a build, a fix, a conflict, a setup or a check job this worker can read; it is left.");
            return;
        }

        await using var sending = Sending(job);
        Log.Write(job.Kind switch
        {
            Job.Setup when job.ToFix is not null => $"Fixing the project's setup on {job.Branch}, job {job.JobId}.",
            Job.Setup => $"Setting the project up on {job.Branch}, job {job.JobId}.",
            Job.Fix => $"Fixing card #{job.Card!.Number} on {job.Branch}, job {job.JobId}.",
            Job.FeatureFix => $"Fixing feature #{job.Card!.Number} on its branch {job.Branch}, job {job.JobId}.",
            Job.Conflict => $"Bringing {job.Base} into {job.Branch}, the branch of #{job.Card!.Number}, job {job.JobId}.",
            _ => $"Building card #{job.Card!.Number} on {job.Branch}, job {job.JobId}.",
        });
        var started = Time.GetTimestamp();
        Outcome outcome;
        if (ProtocolError(job) is { } broken)
        {
            Log.Write($"Refused: {broken}.");
            outcome = Outcome.Failed(new AgentFailure(FailureSide.OutsideCard, broken), null);
        }
        else if (Refusal(job) is { } refused)
        {
            Log.Write($"Refused: {refused}.");
            outcome = Outcome.Failed(new AgentFailure(FailureSide.Card, refused), null);
        }
        else
        {
            var paths = Tools.Folders.For(job.JobId);
            try
            {
                outcome = await Work(job, paths, stopping);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Whatever went wrong, Dev flow hears of it, so the card is not left building.
                outcome = Outcome.Failed(new AgentFailure(FailureSide.OutsideCard, $"The worker failed: {e.GetType().Name}: {e.Message}"), null);
            }
            finally
            {
                await Remove(paths);
            }
        }

        await Send(job, sending, outcome.Failure, outcome.Agent, outcome.Check, outcome.Head, Time.GetElapsedTime(started), stopping, outcome.Screenshots, outcome.RemergeDiff);
    }

    /// <summary>Why the job is refused before anything runs, or null. A job onto the default
    /// branch is never run, whatever Dev flow sent, and a branch git could read as anything but a
    /// branch name is not either.</summary>
    internal static string? Refusal(Job job)
    {
        if (job.Branch == job.Repository.DefaultBranch || job.Branch == job.Base)
        {
            return $"The job's branch, {job.Branch}, is the repository's default branch, which a worker never pushes to";
        }

        return SafeBranch(job.Branch) && SafeBranch(job.Base) ? null : "The job's branch or base is not a branch name the worker takes";
    }

    /// <summary>The job's work, step by step; a step that cannot go on ends it with its
    /// failure.</summary>
    private async Task<Outcome> Work(Job job, JobPaths paths, CancellationToken stopping)
    {
        if (job.ToResolve is { } conflict)
        {
            return await Resolve(job, conflict, paths, stopping);
        }

        string? start = null;
        AgentResult? result = null;
        try
        {
            start = await Fetch(job, paths, stopping);
            result = await RunAgent(job, paths.Copy, AgentAccess.Write, stopping);
            if (result.WasStopped || Stop.IsCancellationRequested)
            {
                throw new StoppedByOwner();
            }

            await KeepUncommitted(paths, LeftUncommitted, stopping);
            var head = await FetchBack(job, paths, start, stopping);
            // A feature's branch is shared, and the head of its pull request to the default branch:
            // only a fix whose agent succeeded with a done report and whose check passed is pushed
            // there. A stopped report or one out of form is no fix, whatever its check would say,
            // so the check is not run for it.
            var featureFixDone = job.Kind != Job.FeatureFix || ReportedDone(result);
            CheckResult? check = null;
            // A setup runs on a worker started from the base image, which cannot install the
            // project's tools, so it runs no check: what it pushed is validated by Dev flow.
            if (result.Succeeded && featureFixDone && job.Kind != Job.Setup)
            {
                await Progress(job, stopping);
                check = await Check(job, paths, stopping);
            }

            if (job.Kind == Job.FeatureFix && !(result.Succeeded && featureFixDone && check is { ExitCode: 0 }))
            {
                Log.Write("The fix did not pass, so nothing is pushed to the feature's branch.");
                return new Outcome(result.Failure, result, check, null);
            }

            // A card's build or fix pushes only a branch with a commit beyond its base, as a stop
            // does, so a run that made nothing leaves no branch at its base's commit behind.
            if (job.Kind is Job.Build or Job.Fix && !await BeyondBase(job, paths, head, stopping))
            {
                return Stop.IsCancellationRequested ? Outcome.WasStopped(result, null) : new Outcome(result.Failure, result, check, null);
            }

            var pushed = await Push(job, paths, head, stopping);
            if (pushed is { } refused)
            {
                return Outcome.Failed(Combined(result.Failure, refused), result, check);
            }

            // Pictures only of a card's work that passed its check and was pushed: of any other,
            // a feature's fix among them, nobody reads them, and taking them would spend minutes of
            // a worker. A stop while they are taken ends the project's start; what was pushed stays.
            ResultScreenshots? screenshots = null;
            if (result.Succeeded && check is { ExitCode: 0 } && job.Kind is not (Job.FeatureFix or Job.Setup))
            {
                using var pictures = CancellationTokenSource.CreateLinkedTokenSource(stopping, Stop);
                var agent = result;
                try
                {
                    screenshots = await WhileSeen(job, () => Screenshots(job, paths, head, agent, pictures.Token), stopping);
                }
                catch (OperationCanceledException) when (Stop.IsCancellationRequested && !stopping.IsCancellationRequested)
                {
                    Log.Write("The pictures were not finished: the run was stopped.");
                    return Outcome.WasStopped(result, head);
                }
            }

            return Stop.IsCancellationRequested ? Outcome.WasStopped(result, head) : new Outcome(result.Failure, result, check, head, screenshots);
        }
        catch (StoppedByOwner) when (start is not null)
        {
            return await Stopped(job, paths, start, result, stopping);
        }
        catch (StepFailed failed)
        {
            Log.Write($"The job ended: {failed.Message}.");
            return Outcome.Failed(new AgentFailure(failed.Side, failed.Message), null);
        }
    }

    /// <summary>
    /// What a pushing job does once the owner stopped it, from the step it was stopped at: what the
    /// working copy holds is committed, <see cref="StoppedWork"/>, as the agent with the job's
    /// committer, and taken back; and the branch is pushed, as the job's push does and never forced,
    /// only when it has a commit beyond its base. Its outcome is stopped, naming the commit pushed or
    /// none. A step of it that cannot go on, or a push refused, keeps nothing more and is still a
    /// stop, never a failure, so the stop never counts against the card.
    /// </summary>
    private async Task<Outcome> Stopped(Job job, JobPaths paths, string start, AgentResult? agent, CancellationToken stopping)
    {
        Log.Write("The run was stopped; keeping what it did on its branch.");
        try
        {
            await KeepUncommitted(paths, StoppedWork, stopping);
            var head = await FetchBack(job, paths, start, stopping);
            if (!await BeyondBase(job, paths, head, stopping))
            {
                return Outcome.WasStopped(agent, null);
            }

            if (await Push(job, paths, head, stopping) is { } refused)
            {
                Log.Write($"What the run did was not pushed: {refused.Reason}.");
                return Outcome.WasStopped(agent, null);
            }

            return Outcome.WasStopped(agent, head);
        }
        catch (StepFailed failed)
        {
            Log.Write($"What the run did could not be kept: {failed.Message}.");
            return Outcome.WasStopped(agent, null);
        }
    }

    /// <summary>Whether the branch at <paramref name="head"/> has a commit beyond the job's base,
    /// read as root in its own repository; a count git cannot give is none. None is logged, since
    /// the branch is then not pushed: the rule of a card's build, its fix and a stop.</summary>
    private async Task<bool> BeyondBase(Job job, JobPaths paths, string head, CancellationToken stopping)
    {
        var counted = await Git.AsRoot(paths, ["rev-list", "--count", $"refs/heads/{job.Base}..{head}"], stopping);
        if (counted.ExitCode == 0 && counted.Stdout.Trim() != "0")
        {
            return true;
        }

        Log.Write($"{job.Branch} has nothing beyond {job.Base}, so nothing is pushed.");
        return false;
    }

    /// <summary>Whether the agent succeeded with a report that matches its form and is done, read
    /// by <see cref="Report.TryRead"/>, the same reading Dev flow judges the run by, so the worker
    /// never pushes to a feature's branch work Dev flow would not count as a fix.</summary>
    internal static bool ReportedDone(AgentResult result) =>
        result is { Succeeded: true, Report: { } report }
        && Report.TryRead(JsonSerializer.SerializeToElement(report), out var read, out _)
        && read.Outcome == ReportOutcome.Done;

    /// <summary>
    /// A conflict job's work: the copy with both commits; the agent, which merges the default
    /// branch's commit and resolves the conflict; its branch fetched back, with nothing it left
    /// uncommitted taken, since the merge commit is the whole of its work; then, when the agent
    /// succeeded, <see cref="OneMerge"/>, the check on a clean copy, the remerge diff, and the push
    /// without force, each only after the one before it passed, so the feature's branch, which
    /// every later job of the feature builds on, only ever gets a merge whose check passed.
    /// </summary>
    private async Task<Outcome> Resolve(Job job, JobConflict conflict, JobPaths paths, CancellationToken stopping)
    {
        string? start = null;
        AgentResult? result = null;
        try
        {
            start = await Fetch(job, paths, stopping);
            result = await RunAgent(job, paths.Copy, AgentAccess.Write, stopping);
            if (result.WasStopped || Stop.IsCancellationRequested)
            {
                throw new StoppedByOwner();
            }

            var head = await FetchBack(job, paths, start, stopping);
            if (!result.Succeeded)
            {
                return Outcome.Failed(result.Failure!, result);
            }

            if (await OneMerge(paths, head, conflict, job.Base, stopping) is { } notOne)
            {
                Log.Write($"Not taken: {notOne}.");
                return Outcome.Failed(new AgentFailure(FailureSide.Card, notOne), result);
            }

            await Progress(job, stopping);
            var check = await Check(job, paths, stopping);
            if (check.ExitCode != 0)
            {
                Log.Write("The check failed, so the merge is not pushed to the branch.");
                return new Outcome(null, result, check, null);
            }

            var diff = await RemergeDiff(paths, head, stopping);
            if (await Push(job, paths, head, stopping) is { } refused)
            {
                return Outcome.Failed(refused, result, check);
            }

            return new Outcome(null, result, check, head, RemergeDiff: diff);
        }
        catch (StoppedByOwner) when (start is not null)
        {
            return await Stopped(job, paths, start, result, stopping);
        }
        catch (StepFailed failed)
        {
            Log.Write($"The job ended: {failed.Message}.");
            return Outcome.Failed(new AgentFailure(failed.Side, failed.Message), null);
        }
    }

    /// <summary>
    /// Why the agent's branch, at <paramref name="head"/>, is not exactly one new commit on the
    /// feature's head, a merge whose first parent is that head and whose second is the default
    /// branch's commit handed, or null when it is: anything else is refused, since the only job that
    /// pushes a merge of the default branch onto a feature's branch must merge what Dev flow handed
    /// it and nothing more. Read as root in its own repository.
    /// </summary>
    private async Task<string?> OneMerge(JobPaths paths, string head, JobConflict conflict, string defaultBranch, CancellationToken stopping)
    {
        var listed = await Git.AsRoot(paths, ["rev-list", "--parents", "-n", "1", head], stopping);
        if (listed.ExitCode != 0)
        {
            throw new StepFailed(FailureSide.OutsideCard, $"The agent's commit could not be read: {Said(listed.Stderr)}");
        }

        var parents = listed.Stdout.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Skip(1).ToList();
        if (head == conflict.FeatureCommit || parents.Count == 0 || parents[0] != conflict.FeatureCommit)
        {
            return $"The agent's branch is not one new commit on {conflict.FeatureCommit}: it is at {head}";
        }

        if (parents.Count == 1)
        {
            return $"The agent's commit {head} is not a merge: it has one parent";
        }

        if (parents.Count > 2)
        {
            return $"The agent's commit {head} is not a merge of two commits: it has {parents.Count} parents";
        }

        return parents[1] == conflict.DefaultCommit
            ? null
            : $"The agent's merge {head} brings in {parents[1]}, which is not {defaultBranch}'s head, {conflict.DefaultCommit}";
    }

    /// <summary><c>git show --remerge-diff</c> of the merge commit, as root in its own repository:
    /// what the agent chose against what git's own merge would have left, and nothing for the
    /// files that merged cleanly; cut as Dev flow keeps it, <see cref="RemergeDiffs.Cut"/>.</summary>
    private async Task<string> RemergeDiff(JobPaths paths, string head, CancellationToken stopping)
    {
        var shown = await Git.AsRoot(paths, ["show", "--remerge-diff", "--no-color", "--format=", head], stopping);
        if (shown.ExitCode != 0)
        {
            throw new StepFailed(FailureSide.OutsideCard, $"The remerge diff of {head} could not be made: {Said(shown.Stderr)}");
        }

        return RemergeDiffs.Cut(shown.Stdout);
    }

    /// <summary>
    /// Root clones the repository with the push key into its own bare repository, mode 700 inside
    /// the job's folder of secrets, and checks the job's branch out there: the remote's when it has
    /// one, from a run that was lost, and otherwise a new one at the base; for a fix, the remote's,
    /// which must be at the commit the fix was handed, or the fix fails in the card before anything
    /// runs, since it would build on a commit Dev flow did not hand out; for a whole feature's fix,
    /// the commit is the one the feature's watch last named, which can lag behind the branch, so a
    /// branch elsewhere fails outside it, as a conflict's does. The agent then clones it,
    /// through a bundle root writes in the job's handover folder, which the agent can read and not
    /// write, into its working copy, with the app's bot as its committer. Answers the commit the
    /// branch started at.
    /// </summary>
    private async Task<string> Fetch(Job job, JobPaths paths, CancellationToken stopping)
    {
        Directory.CreateDirectory(Tools.Folders.Secrets);
        Directory.CreateDirectory(Tools.Folders.Handover);
        RootsOwn(paths.Secret, RootOnly);
        RootsOwn(paths.Handover, RootWritesAgentReads);
        await CloneRepository(job, paths, stopping);

        var baseCommit = await Commit(paths, job.Base, stopping)
            ?? throw new StepFailed(FailureSide.OutsideCard, $"The base branch {job.Base} has no commit");
        var start = await Commit(paths, job.Branch, stopping);
        if (job.ToFix is { Commit: var handed } && !string.Equals(start, handed, StringComparison.Ordinal))
        {
            throw new StepFailed(job.Kind == Job.FeatureFix ? FailureSide.OutsideCard : FailureSide.Card, start is null
                ? $"The branch {job.Branch} is not on the remote, so the fix of {handed} was not started"
                : $"The branch {job.Branch} is at {start}, not at {handed}, the commit the fix was handed, so it was not started");
        }

        if (job.ToResolve is { } conflict)
        {
            // The commit handed is the one the feature's watch last named, which can lag behind
            // the branch; a push by anyone else stops the project, so a branch elsewhere is tried
            // again once the watch has read it, never held against the job.
            if (!string.Equals(start, conflict.FeatureCommit, StringComparison.Ordinal))
            {
                throw new StepFailed(FailureSide.OutsideCard, start is null
                    ? $"The feature's branch {job.Branch} is not on the remote, so its conflict was not started"
                    : $"The feature's branch {job.Branch} is at {start}, not at {conflict.FeatureCommit}, the commit the conflict was handed, so it was not started");
            }

            // The default branch's commit handed, which the agent finds as origin/<default>: root's
            // own ref of it moved there, in root's own repository, which never pushes it.
            if ((await Git.AsRoot(paths, ["rev-parse", "--verify", "--quiet", $"{conflict.DefaultCommit}^{{commit}}"], stopping)).ExitCode != 0)
            {
                throw new StepFailed(FailureSide.Card, $"{job.Base}'s commit {conflict.DefaultCommit} is not in the repository, so its conflict was not started");
            }

            await Root(paths, ["update-ref", $"refs/heads/{job.Base}", conflict.DefaultCommit], FailureSide.OutsideCard, $"{job.Base}'s commit could not be named", stopping);
        }

        if (start is null)
        {
            // An empty old value: made only if it is not there.
            await Root(paths, ["update-ref", $"refs/heads/{job.Branch}", baseCommit, ""], FailureSide.OutsideCard, "The branch could not be made", stopping);
            start = baseCommit;
            Log.Write($"Made {job.Branch} from {job.Base} at {start}.");
        }
        else
        {
            Log.Write($"Continuing {job.Branch}, which the remote has at {start}.");
        }

        await Root(paths, ["symbolic-ref", "HEAD", $"refs/heads/{job.Branch}"], FailureSide.OutsideCard, "The branch could not be checked out", stopping);
        await Agent("mkdir", [paths.Work], Tools.Folders.Work, FailureSide.OutsideCard, "The job's folder could not be made", stopping);
        // The agent's folder for its own pictures, beside its copy, which the brief names.
        await Agent("mkdir", [paths.Self], paths.Work, FailureSide.OutsideCard, "The folder for the agent's pictures could not be made", stopping);
        await CloneForAgent(job, paths, [$"refs/heads/{job.Branch}", $"refs/heads/{job.Base}"], paths.Copy,
            ["-c", $"user.name={job.Committer.Name}", "-c", $"user.email={job.Committer.Email}"], "The working copy could not be made", stopping);
        return start;
    }

    /// <summary>What the agent left uncommitted, tracked or new and not ignored, committed in its
    /// copy, as it, with <paramref name="message"/>, before anything is fetched from there.</summary>
    private async Task KeepUncommitted(JobPaths paths, string message, CancellationToken stopping)
    {
        var status = await Git.AsAgent(paths.Copy, ["status", "--porcelain", "--untracked-files=all"], stopping);
        if (status.ExitCode != 0)
        {
            throw new StepFailed(FailureSide.Card, $"The agent's copy is not a repository git can read: {Said(status.Stderr)}");
        }

        if (status.Stdout.Trim().Length == 0)
        {
            return;
        }

        Log.Write("The agent left work uncommitted; committing it.");
        await AgentGit(paths.Copy, ["add", "--all"], "The work the agent left could not be added", stopping);
        await AgentGit(paths.Copy, ["commit", "--quiet", "--no-verify", "-m", message], "The work the agent left could not be committed", stopping);
    }

    /// <summary>
    /// Root fetches the agent's branch from its copy into its own repository, without force, so a
    /// history the agent rewrote is refused; git's side in the copy runs as the agent, see
    /// <see cref="WorkerGit.UploadPack"/>. Answers the head commit.
    /// </summary>
    private async Task<string> FetchBack(Job job, JobPaths paths, string start, CancellationToken stopping)
    {
        await Root(
            paths,
            ["-c", "protocol.file.allow=always", "fetch", "--quiet", "--no-tags", .. Git.UploadPack(), "--", paths.Copy, $"refs/heads/{job.Branch}:refs/heads/{job.Branch}"],
            FailureSide.Card,
            "The agent's branch could not be taken from its copy; a branch it rewrote or removed is not taken",
            stopping);
        var head = await Commit(paths, job.Branch, stopping) ?? throw new StepFailed(FailureSide.OutsideCard, "The branch has no commit after the fetch");
        Log.Write(head == start ? $"The branch is still at {head}." : $"The agent's branch is at {head}.");
        return head;
    }

    /// <summary>The project's check, as <c>agent</c>, on a new clone of the head commit, with an
    /// environment built from nothing, <c>CI=true</c>, <see cref="CacheDirVariable"/> and, for a
    /// card's, <see cref="BaseCommitVariable"/>,
    /// for at most the project's check minutes, <see cref="CheckLimitOf"/>, each line of its
    /// output a check line of the job's log as it is written: its exit code and the last 200 lines
    /// of its output, standard error with it in the order written, and when it failed, the lines of
    /// its whole output that show what did, <see cref="CheckFailures.Of"/>. Stopped by the owner, before it
    /// starts or while it runs, it is ended and throws <see cref="WorkerJob.StoppedByOwner"/>.</summary>
    private async Task<CheckResult> Check(Job job, JobPaths paths, CancellationToken stopping)
    {
        if (Stop.IsCancellationRequested)
        {
            throw new StoppedByOwner();
        }

        await CloneForAgent(job, paths, [$"refs/heads/{job.Branch}"], paths.Check, [], "The clean copy for the check could not be made", stopping);
        // Made as the agent, so it is the agent's, and made again should a job have removed it.
        await Agent("mkdir", ["-p", Tools.User.Cache], paths.Work, FailureSide.OutsideCard, "The check's cache could not be made", stopping);
        List<(string Name, string Value)> variables = [("CI", "true"), (CacheDirVariable, Tools.User.Cache)];
        if (await BaseOf(job, paths, stopping) is { } baseCommit)
        {
            variables.Add((BaseCommitVariable, baseCommit));
        }

        var limit = CheckLimitOf(job);
        Log.Write($"Running the check: {job.Check}");
        var check = await WhileSeen(
            job,
            () => Tools.AsAgent.Run(
                new ProcessSpec("sh", ["-c", $"exec 2>&1\n{job.Check}"], paths.Check, Tools.User.WithValues(job.Values, [.. variables]), Lines: CheckLines(), Stop: Stop),
                limit,
                stopping),
            stopping);
        if (check.Stopped)
        {
            Log.Write("The check was ended: the run was stopped.");
            throw new StoppedByOwner();
        }

        var output = Last(check.Stdout, TailLines);
        if (check.TimedOut)
        {
            output = Last($"{output}\nThe check ran past {limit.TotalMinutes:0} minutes and was ended.\n", TailLines);
        }

        Log.Write($"The check exited with {check.ExitCode}.");
        // From the whole output, so a failure far above the last lines is still seen.
        return new CheckResult(check.ExitCode, output, check.ExitCode == 0 && !check.TimedOut ? null : CheckFailures.Of(check.Stdout));
    }

    /// <summary>
    /// The commit the job's branch was made from, which the check is given as
    /// <see cref="BaseCommitVariable"/>: where the branch at its head parts from its base, by
    /// <c>git merge-base</c>, read as root in its own repository. For a card's build, the base's head
    /// when its branch was made; for a recheck, the base Dev flow brought in, however far the base
    /// moved since; for a conflict, the default branch's commit it merged. It is an ancestor of the
    /// head, so the check's clone of the head holds it. Null for a check of the project's recipe,
    /// which is no card's, so a check that scopes itself checks everything; and when git finds no
    /// such commit, said in the log, for the same reason.
    /// </summary>
    private async Task<string?> BaseOf(Job job, JobPaths paths, CancellationToken stopping)
    {
        if (job.Kind == Job.RecipeCheck)
        {
            return null;
        }

        var parted = await Git.AsRoot(paths, ["merge-base", $"refs/heads/{job.Base}", $"refs/heads/{job.Branch}"], stopping);
        var commit = parted.Stdout.Trim();
        if (parted.ExitCode == 0 && CommitId().IsMatch(commit))
        {
            return commit;
        }

        Log.Write($"Where {job.Branch} parts from {job.Base} could not be read, so the check is given no base: {Said(parted.Stderr)}");
        return null;
    }

    /// <summary>Root pushes the head commit to the job's branch from its own repository, with a
    /// fresh push key, never with force. Null when it was pushed; the failure when it was not: in
    /// the card when the work changes a workflow the run may not push, see
    /// <see cref="WorkflowChange"/>, or a conflict's merge carries workflows that are not its
    /// base's, see <see cref="ConflictWorkflows"/>, and outside it when Dev flow gave no key or the
    /// code host refused the push.</summary>
    private async Task<AgentFailure?> Push(Job job, JobPaths paths, string head, CancellationToken stopping)
    {
        var refused = job.Kind == Job.Conflict
            ? await ConflictWorkflows(job, paths, head, stopping)
            : job.CiChanges != CiChanges.Allowed && await WorkflowChange(job, paths, head, stopping) is { } changed
                ? CiChanges.Refusal(job.CiChanges, changed)
                : null;
        if (refused is not null)
        {
            Log.Write($"Not pushed: {refused}.");
            return new AgentFailure(FailureSide.Card, refused);
        }

        var (credential, answered) = await FreshKey(job, stopping);
        if (credential is null)
        {
            return new AgentFailure(FailureSide.OutsideCard, $"Dev flow gave no fresh push key ({answered}), so nothing was pushed");
        }

        Log.Write($"Pushing {job.Branch}");
        var push = await Git.AsRoot(paths, ["push", "--quiet", "--porcelain", "origin", $"{head}:refs/heads/{job.Branch}"], stopping, credential);
        if (push.ExitCode != 0)
        {
            var why = credential.Scrub(Said($"{push.Stdout}\n{push.Stderr}"));
            Log.Write($"The push was refused: {why}");
            return new AgentFailure(FailureSide.OutsideCard, $"The code host refused the push of {head} to {job.Branch}: {why}");
        }

        Log.Write($"Pushed {head} to {job.Branch}.");
        return null;
    }

    /// <summary>
    /// The first path the work changes under <c>.github/workflows/</c>, or null: the paths changed
    /// from the merge base of the job's base and <paramref name="head"/> to the head, by
    /// <c>git diff --name-status</c> with renames, both paths of a rename counted, read as root in
    /// its own repository. GitHub refuses a push that changes a workflow with a key that may not, so
    /// such work is never pushed by a run that may not change CI.
    /// </summary>
    private async Task<string?> WorkflowChange(Job job, JobPaths paths, string head, CancellationToken stopping)
    {
        var parted = await Git.AsRoot(paths, ["merge-base", $"refs/heads/{job.Base}", head], stopping);
        if (parted.ExitCode != 0)
        {
            throw new StepFailed(FailureSide.OutsideCard, $"Where the work parted from {job.Base} could not be read: {Said(parted.Stderr)}");
        }

        var changed = await Git.AsRoot(paths, ["diff", "--name-status", "-z", "-M", "--no-color", "--no-ext-diff", parted.Stdout.Trim(), head], stopping);
        if (changed.ExitCode != 0)
        {
            throw new StepFailed(FailureSide.OutsideCard, $"The paths the work changes could not be read: {Said(changed.Stderr)}");
        }

        return ChangedPaths(changed.Stdout).FirstOrDefault(IsWorkflow);
    }

    /// <summary>
    /// Why a conflict's merge at <paramref name="head"/> is not pushed, or null when it may be. Its
    /// <c>.github/workflows/</c> must be exactly that of the base commit it brought in, the one Dev
    /// flow handed out, whatever <see cref="Job.CiChanges"/> says: then it carries what the base
    /// changed there and nothing of the agent's or the branch's own, and anything else waits for the
    /// owner, <see cref="CiChanges.BeyondBase"/>. Without <see cref="CiChanges.BaseOnly"/>, the push
    /// key may not write workflows, so a merge whose workflows differ from the branch's head, which
    /// GitHub would refuse with it, is not pushed either, <see cref="CiChanges.BaseChangedCi"/>.
    /// Read as root in its own repository, which holds both commits once the agent's merge is
    /// fetched back.
    /// </summary>
    private async Task<string?> ConflictWorkflows(Job job, JobPaths paths, string head, CancellationToken stopping)
    {
        var conflict = job.ToResolve ?? throw new StepFailed(FailureSide.OutsideCard, "The conflict job named no commits to resolve");
        if (await WorkflowDifference(paths, conflict.DefaultCommit, head, stopping) is { } beyond)
        {
            Log.Write($"{beyond} differs between the merge and {job.Base}'s commit {conflict.DefaultCommit}.");
            return CiChanges.BeyondBase(job.Base);
        }

        if (job.CiChanges != CiChanges.BaseOnly && await WorkflowDifference(paths, conflict.FeatureCommit, head, stopping) is { } carried)
        {
            Log.Write($"{carried} differs between the merge and the branch's head {conflict.FeatureCommit}, and the run may not write workflows.");
            return CiChanges.BaseChangedCi(job.Base);
        }

        return null;
    }

    /// <summary>The first path under <c>.github/workflows/</c>, in any case, that differs between
    /// the trees of <paramref name="from"/> and <paramref name="head"/>, or null: added, removed or
    /// changed, read by <c>git diff --name-status</c> without renames, so a moved file counts at
    /// both paths.</summary>
    private async Task<string?> WorkflowDifference(JobPaths paths, string from, string head, CancellationToken stopping)
    {
        var changed = await Git.AsRoot(paths, ["diff", "--name-status", "-z", "--no-renames", "--no-color", "--no-ext-diff", from, head], stopping);
        if (changed.ExitCode != 0)
        {
            throw new StepFailed(FailureSide.OutsideCard, $"The workflows of the merge could not be compared: {Said(changed.Stderr)}");
        }

        return ChangedPaths(changed.Stdout).FirstOrDefault(IsWorkflow);
    }

    /// <summary>Every path <c>git diff --name-status -z</c> printed, in its order: one for each
    /// entry, and two, the old path then the new, for a rename or a copy.</summary>
    internal static IEnumerable<string> ChangedPaths(string nameStatus)
    {
        var fields = nameStatus.Split('\0');
        for (var at = 0; at < fields.Length && fields[at].Length > 0; at++)
        {
            var paths = fields[at][0] is 'R' or 'C' ? 2 : 1;
            for (var path = 0; path < paths && at + 1 < fields.Length; path++)
            {
                yield return fields[++at];
            }
        }
    }

    /// <summary>Whether <paramref name="path"/> is under <c>.github/workflows/</c>, as
    /// <see cref="CiChanges.IsWorkflow"/> says for Dev flow's bring in too.</summary>
    internal static bool IsWorkflow(string path) => CiChanges.IsWorkflow(path);

    /// <summary>A fresh push key for the job's repository from the push key route, asked again
    /// while Dev flow is away; or null, with what Dev flow answered.</summary>
    private async Task<(PushCredential? Credential, string Why)> FreshKey(Job job, CancellationToken stopping)
    {
        var answer = await Patiently(() => Client.PushKey(job.JobId, new PushKeyRequest(WorkerId), stopping), "a fresh push key", stopping);
        PushKeyAnswer? key = null;
        if (answer.Kind == AnswerKind.Answered)
        {
            try
            {
                key = answer.Body.Deserialize<PushKeyAnswer>(WorkerApi.Json);
            }
            catch (JsonException)
            {
            }
        }

        return key is null ? (null, answer.Detail) : (new PushCredential(key.PushKey, job.Repository.CloneAddress), "");
    }

    /// <summary><paramref name="work"/>, while the worker says again every
    /// <see cref="SeenEvery"/> that the job runs, so a long check or the pictures after it never
    /// look like a worker that is gone.</summary>
    private async Task<T> WhileSeen<T>(Job job, Func<Task<T>> work, CancellationToken stopping)
    {
        using var running = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var seen = StaySeen(job, running.Token);
        try
        {
            return await work();
        }
        finally
        {
            await running.CancelAsync();
            await seen;
        }
    }

    /// <summary>Says the check runs; Dev flow away or refusing it changes nothing here.</summary>
    private async Task Progress(Job job, CancellationToken stopping)
    {
        var answer = await Client.Progress(job.JobId, new ProgressRequest(WorkerId, ProgressRequest.Checking), stopping);
        if (answer.Kind != AnswerKind.Done)
        {
            Log.Write($"Dev flow did not take the progress: {answer.Detail}.");
        }
    }

    /// <summary>Says again that the check runs every <see cref="SeenEvery"/>, until
    /// <paramref name="running"/> is cancelled; the route is idempotent, and each call marks the
    /// worker seen.</summary>
    private async Task StaySeen(Job job, CancellationToken running)
    {
        try
        {
            while (true)
            {
                await Task.Delay(SeenEvery, Time, running);
                await Progress(job, running);
            }
        }
        catch (OperationCanceledException) when (running.IsCancellationRequested)
        {
        }
    }

    /// <summary>The failure the result carries when the push failed too: the agent's, with the
    /// push's reason added, on the agent's side; or the push's alone.</summary>
    private static AgentFailure Combined(AgentFailure? agent, AgentFailure push) =>
        agent is null ? push : agent with { Reason = $"{agent.Reason}; and {char.ToLowerInvariant(push.Reason[0])}{push.Reason[1..]}" };

    /// <summary>How the job ended: its failure, or null; the agent's result, when it ran; the
    /// check's, when it ran; the commit pushed, when one was; its pictures, when they were tried;
    /// and for a conflict, the remerge diff of the merge it pushed.</summary>
    private sealed record Outcome(AgentFailure? Failure, AgentResult? Agent, CheckResult? Check, string? Head, ResultScreenshots? Screenshots = null, string? RemergeDiff = null)
    {
        public static Outcome Failed(AgentFailure failure, AgentResult? agent, CheckResult? check = null) => new(failure, agent, check, null);

        /// <summary>A run the owner stopped, with the agent's usage when it ran and the commit
        /// pushed, or none.</summary>
        public static Outcome WasStopped(AgentResult? agent, string? head) => new(StoppedFailure, agent, null, head);
    }
}