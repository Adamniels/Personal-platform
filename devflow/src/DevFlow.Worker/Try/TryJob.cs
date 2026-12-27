using System.Text.Json;
using System.Text.RegularExpressions;

using DevFlow.Protocol;
using DevFlow.Worker.Agents;
using DevFlow.Worker.Build;
using DevFlow.Worker.Pages;

namespace DevFlow.Worker.Try;

/// <summary>
/// A copy of a feature, run until it is told to stop: root clones the repository with the job's
/// key, which only fetches, and names the commit it was handed as the feature's branch in its own
/// repository; the agent clones that afresh, and the project's <c>start</c> runs there as
/// <c>agent</c>, in a process group of its own, in an environment built from nothing but the
/// project's values, <c>DEVFLOW=1</c>, <c>DEVFLOW_ORIGIN</c>, the origin people open it at, and
/// <c>DEVFLOW_CACHE_DIR</c>, its build cache, as a build starts it for its pictures. Its output is
/// the run's log, scrubbed as every job's is. Its <c>url</c> is asked every second until it answers
/// below 500, for at most <see cref="UpWithin"/>, and then the worker says <c>up</c>. The project
/// then runs until the answer to a post to the run's log says stop, the copy closed, when its whole
/// group is ended and the result is <c>stopped</c>; its start exiting, before or after it was up, or
/// never answering, ends the group and fails the run with why and its last lines. No agent runs, no
/// Claude login is there, nothing is committed or pushed, and the job's folders are removed
/// whatever happened. See "Trying a feature" in devflow/README.md.
/// </summary>
internal sealed partial class TryJob(DevFlowClient devFlow, Guid workerId, JobTools tools, TimeProvider time, WorkerLog log)
    : WorkerJob(devFlow, workerId, tools, time, log)
{
    /// <summary>How long the project has to answer at its <c>url</c>: a first start compiles
    /// everything, which a build's pictures, on a worker that built the card, have done before.</summary>
    public static readonly TimeSpan UpWithin = TimeSpan.FromMinutes(30);

    /// <summary>The variable the project finds the origin people open it at in.</summary>
    public const string OriginVariable = "DEVFLOW_ORIGIN";

    /// <summary>Runs the job <paramref name="answer"/> holds until it is told to stop, or the project
    /// stops, and sends its result. Only stopping the worker ends it early, with the project ended,
    /// the folders removed and no result, so Dev flow finds the run lost.</summary>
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

        using var hidden = Log.Hiding(job?.Values);
        if (job is not { Kind: Job.Try, ToTry: { } toTry })
        {
            Log.Write("The job is not a copy of a feature this worker can read; it is left.");
            return;
        }

        await using var sending = Sending(job);
        Log.Write($"Running a copy of {job.Branch} at {toTry.Commit}, job {job.JobId}.");
        var started = Time.GetTimestamp();
        AgentFailure failure;
        if (Refusal(job, toTry) is { } refused)
        {
            Log.Write($"Refused: {refused}.");
            failure = new AgentFailure(FailureSide.OutsideCard, refused);
        }
        else
        {
            var paths = Tools.Folders.For(job.JobId);
            try
            {
                failure = await Running(job, toTry, paths, stopping);
            }
            catch (StoppedByOwner)
            {
                failure = StoppedFailure;
            }
            catch (StepFailed failed)
            {
                Log.Write($"The copy ended: {failed.Message}.");
                failure = new AgentFailure(failed.Side, failed.Message);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failure = new AgentFailure(FailureSide.OutsideCard, $"The worker failed: {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                await Remove(paths);
            }
        }

        await Send(job, sending, failure, null, null, null, Time.GetElapsedTime(started), stopping);
    }

    /// <summary>Why the job is refused before anything runs, or null: its commit is not a full
    /// commit id, its branch or base is not a branch name the worker takes, its origin is not one,
    /// or it has nothing to start or no address on <c>localhost</c> to ask.</summary>
    internal static string? Refusal(Job job, JobTry toTry)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(toTry);
        if (!WorkerApi.IsCommitId(toTry.Commit) || !SafeBranch(job.Branch) || !SafeBranch(job.Base) || !Origin().IsMatch(toTry.Origin))
        {
            return "The copy's commit, branch or origin is not one the worker takes, so Dev flow and the worker disagree on the protocol";
        }

        return job.Start.Trim().Length > 0 && Uri.TryCreate(job.Url, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttp && url.Host == "localhost"
            ? null
            : "The copy has nothing to start or no address on localhost to ask, so Dev flow and the worker disagree on the protocol";
    }

    /// <summary>The copy's steps: the clean clone of the commit, the project started, its address
    /// waited for, and the project kept running until it is told to stop or stops by itself. Its
    /// group is ended whatever happened. The failure the run ends with.</summary>
    private async Task<AgentFailure> Running(Job job, JobTry toTry, JobPaths paths, CancellationToken stopping)
    {
        await FetchCommit(job, toTry.Commit, paths, "it was not started", stopping);
        await CloneForAgent(job, paths, [$"refs/heads/{job.Branch}"], paths.Pages, [], "The clean copy of the commit could not be made", stopping);
        var at = await Git.AsAgent(paths.Pages, ["rev-parse", "HEAD"], stopping);
        if (at.ExitCode != 0 || at.Stdout.Trim() != toTry.Commit)
        {
            throw new StepFailed(FailureSide.OutsideCard, $"The clean copy is not at {toTry.Commit}");
        }

        // Made as the agent, so it is the agent's: in a copy's container, the machine's volume for the
        // project's copies, kept from one copy to the next.
        await Agent("mkdir", ["-p", Tools.User.Cache], paths.Work, FailureSide.OutsideCard, "The build's cache could not be made", stopping);
        if (Stop.IsCancellationRequested)
        {
            throw new StoppedByOwner();
        }

        Log.Write($"Starting the project at {toTry.Commit} for {toTry.Origin}.");
        var environment = Tools.User.WithValues(job.Values, ("DEVFLOW", "1"), (OriginVariable, toTry.Origin), (BuildJob.CacheDirVariable, Tools.User.Cache));
        var project = await Tools.Pages.Starter.Start(new ProcessSpec("sh", ["-c", job.Start], paths.Pages, environment, Lines: CheckLines()), stopping);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stopping, Stop);
        try
        {
            await WaitUp(job.Url, project, either.Token);
            await Up(job, stopping);
            while (true)
            {
                if (project.ExitCode is { } code)
                {
                    throw new StepFailed(FailureSide.Card, $"The project stopped by itself: its start exited with {code}{LastLines(project)}");
                }

                await Task.Delay(BuildJob.AskEvery, Time, either.Token);
            }
        }
        catch (OperationCanceledException) when (Stop.IsCancellationRequested && !stopping.IsCancellationRequested)
        {
            Log.Write("The copy was told to stop.");
            throw new StoppedByOwner();
        }
        finally
        {
            await project.End();
            Log.Write("Ended the project's processes.");
        }
    }

    /// <summary>Asks <paramref name="url"/> every second until it answers with a status below 500,
    /// for at most <see cref="UpWithin"/>; the project's start exiting, whatever its code, ends the
    /// wait at once, since a copy runs while its start does.</summary>
    private async Task WaitUp(string url, IBackgroundProcess project, CancellationToken stopping)
    {
        using var http = new HttpClient(Tools.Pages.Probe, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        var until = Time.GetUtcNow() + UpWithin;
        while (true)
        {
            if (project.ExitCode is { } code)
            {
                throw new StepFailed(FailureSide.Card, $"The project's start exited with {code} before it answered at {url}{LastLines(project)}");
            }

            using (var ask = CancellationTokenSource.CreateLinkedTokenSource(stopping))
            {
                ask.CancelAfter(BuildJob.AskLimit);
                try
                {
                    using var answer = await http.GetAsync(new Uri(url), HttpCompletionOption.ResponseHeadersRead, ask.Token);
                    if ((int)answer.StatusCode < 500)
                    {
                        Log.Write($"The project answers at {url}.");
                        return;
                    }
                }
                catch (HttpRequestException)
                {
                }
                catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
                {
                }
            }

            if (Time.GetUtcNow() >= until)
            {
                throw new StepFailed(FailureSide.Card, $"The project did not answer at {url} within {UpWithin.TotalMinutes:0} minutes{LastLines(project)}");
            }

            await Task.Delay(BuildJob.AskEvery, Time, stopping);
        }
    }

    /// <summary>Says the copy is up; Dev flow away or refusing it is logged, and the copy runs
    /// on.</summary>
    private async Task Up(Job job, CancellationToken stopping)
    {
        var answer = await Client.Progress(job.JobId, new ProgressRequest(WorkerId, ProgressRequest.Up), stopping);
        Log.Write(answer.Kind == AnswerKind.Done ? "Said the copy is up." : $"Dev flow did not take that the copy is up: {answer.Detail}.");
    }

    /// <summary>What the project's start said last, its last five lines on one line, for a reason;
    /// empty when it said nothing.</summary>
    private static string LastLines(IBackgroundProcess project) =>
        project.Output.Trim().Length == 0 ? "" : $"; its last lines: {Said(project.Output)}";

    /// <summary>An origin: <c>http</c> or <c>https</c>, a host and an optional port, nothing
    /// after.</summary>
    [GeneratedRegex(@"^https?://[^/\s?#@]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Origin();
}
