namespace DevFlow.CodeHost;

public sealed partial class FakeCodeHost
{
    /// <summary>The purpose a rerun key's writes are recorded with.</summary>
    private const string RerunCi = "rerun_ci";

    /// <summary>What the fake answers, as GitHub's words, for running again a run that has not
    /// completed.</summary>
    public const string RunNotCompleted = "This workflow run is not completed";

    /// <summary>Whether the world's installation of <paramref name="repository"/> has granted
    /// <c>actions</c> <c>write</c>, as its <see cref="FakeInstallation.Actions"/> says, granted when
    /// left out; not found without that installation, unavailable when the account says so. Read
    /// from the world as it stands, never kept.</summary>
    public Task<CodeHostResult<bool>> ActionsGranted(Guid userId, Repository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var account = Of(userId);
        CodeHostResult<bool> result = account.Unavailable
            ? new CodeHostResult<bool>.Unavailable(RetryAt: null)
            : account.World.Installations.FirstOrDefault(installation => installation.Id == repository.Installation) is { } found
                ? new CodeHostResult<bool>.Found(found.GrantsActions)
                : new CodeHostResult<bool>.NotFound();
        return Task.FromResult(result);
    }

    /// <summary>
    /// The workflow runs the world holds on <paramref name="commit"/>, none for a commit it holds
    /// none on, as GitHub lists none for a commit with no runs. Asks for a
    /// <see cref="WritePurpose.RerunCi"/> key first, as the adapter does, so it is not found when
    /// the installation has not granted Actions to write, or the repository is not the world's,
    /// and unavailable when the account says so.
    /// </summary>
    public async Task<CodeHostResult<IReadOnlyList<WorkflowRun>>> WorkflowRuns(Guid userId, Repository repository, string commit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(commit);
        return await ForWrite(userId, repository, WritePurpose.RerunCi, cancellationToken) switch
        {
            CodeHostResult<AppWriteToken>.Found => Find(Of(userId).World, repository) is { } found
                ? new CodeHostResult<IReadOnlyList<WorkflowRun>>.Found(Commit(found, commit)?.WorkflowRuns ?? [])
                : new CodeHostResult<IReadOnlyList<WorkflowRun>>.NotFound(),
            CodeHostResult<AppWriteToken>.Unavailable unavailable => new CodeHostResult<IReadOnlyList<WorkflowRun>>.Unavailable(unavailable.RetryAt),
            _ => new CodeHostResult<IReadOnlyList<WorkflowRun>>.NotFound(),
        };
    }

    /// <summary>
    /// The jobs staged on <paramref name="commit"/> that failed or timed out, of its workflow runs
    /// that completed so, the runs by id and the jobs as staged, the first
    /// <see cref="FailedJob.MostJobs"/>, each at its address on GitHub's site and with the last
    /// <see cref="FailedJob.MostLogBytes"/> of its log, as the adapter reads them. Asks for a
    /// <see cref="WritePurpose.RerunCi"/> key first, as <see cref="WorkflowRuns"/> does, so it is
    /// not found and unavailable as that is.
    /// </summary>
    public async Task<CodeHostResult<IReadOnlyList<FailedJob>>> FailedJobs(Guid userId, Repository repository, string commit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(commit);
        switch (await ForWrite(userId, repository, WritePurpose.RerunCi, cancellationToken))
        {
            case CodeHostResult<AppWriteToken>.Unavailable unavailable:
                return new CodeHostResult<IReadOnlyList<FailedJob>>.Unavailable(unavailable.RetryAt);
            case CodeHostResult<AppWriteToken>.Found when Find(Of(userId).World, repository) is { } found:
                var held = Commit(found, commit);
                var failed = (held?.WorkflowRuns ?? [])
                    .Where(run => run is { Status: CheckStatus.Completed, Conclusion: CheckConclusion.Failure or CheckConclusion.TimedOut })
                    .OrderBy(run => run.Id)
                    .SelectMany(run => (held!.Jobs ?? []).Where(job => job.Run == run.Id && job.Conclusion is CheckConclusion.Failure or CheckConclusion.TimedOut))
                    .Take(FailedJob.MostJobs)
                    .Select(job => new FailedJob(
                        job.Id,
                        job.Name,
                        new Uri(System.FormattableString.Invariant($"https://github.com/{Uri.EscapeDataString(repository.Owner)}/{Uri.EscapeDataString(repository.Name)}/actions/runs/{job.Run}/job/{job.Id}")),
                        Tail(job.Log)));
                return new CodeHostResult<IReadOnlyList<FailedJob>>.Found([.. failed]);
            default:
                return new CodeHostResult<IReadOnlyList<FailedJob>>.NotFound();
        }
    }

    /// <summary>The last <see cref="FailedJob.MostLogBytes"/> of <paramref name="log"/>, as the
    /// adapter keeps them.</summary>
    private static string Tail(string log)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(log);
        return bytes.Length <= FailedJob.MostLogBytes
            ? log
            : FailedJob.Text(bytes.AsSpan(bytes.Length - FailedJob.MostLogBytes), cut: true);
    }

    /// <summary>A check run of a workflow run whose failed jobs run again: one by GitHub Actions
    /// that failed or timed out is in progress again, as GitHub makes the jobs' check runs again;
    /// the fake does not tie a check run to its workflow run, so every such one on the commit
    /// is.</summary>
    private static CheckRun Rerunning(CheckRun check) =>
        check is { App: ActionsApp, Status: CheckStatus.Completed, Conclusion: CheckConclusion.Failure or CheckConclusion.TimedOut }
            ? check with { Status = CheckStatus.InProgress, Conclusion = null }
            : check;

    /// <summary>The app GitHub Actions posts its check runs as.</summary>
    private const string ActionsApp = "github-actions";

    /// <summary>
    /// Runs the failed jobs of the run <paramref name="runId"/> again, as the adapter does with a
    /// <see cref="WritePurpose.RerunCi"/> key it asks for itself: refused with <c>404</c> and no
    /// words when the key is not found, and unavailable when the account says so. Refused with
    /// <c>404</c> for a run on none of the repository's commits, and <c>403</c>,
    /// <see cref="RunNotCompleted"/>, for one not completed; otherwise the run moves to its next
    /// attempt, <see cref="CheckStatus.InProgress"/> with no conclusion, and a
    /// <c>rerun_failed_jobs</c> write is recorded with the run's id, for a test to read. A test
    /// completes it by staging the world again.
    /// </summary>
    public async Task<WriteResult<long>> RerunFailedJobs(Guid userId, Repository repository, long runId, CancellationToken cancellationToken)
    {
        switch (await ForWrite(userId, repository, WritePurpose.RerunCi, cancellationToken))
        {
            case CodeHostResult<AppWriteToken>.Unavailable unavailable:
                return new WriteResult<long>.Unavailable(unavailable.RetryAt);
            case CodeHostResult<AppWriteToken>.Found found:
                found.Value.Require(WritePurpose.RerunCi, repository);
                return AsApp<WriteResult<long>>(userId, found.Value, repository, Unavailable<long>(), Refused<long>, held =>
                {
                    if (held.Commits.FirstOrDefault(commit => commit.WorkflowRuns?.Any(run => run.Id == runId) == true) is not { } commit)
                    {
                        return (Refused<long>(StatusCodes.Status404NotFound, NotFoundMessage), null, null);
                    }

                    var run = commit.WorkflowRuns!.First(each => each.Id == runId);
                    if (run.Status != CheckStatus.Completed)
                    {
                        return (Refused<long>(StatusCodes.Status403Forbidden, RunNotCompleted), null, null);
                    }

                    var again = run with { Status = CheckStatus.InProgress, Conclusion = null, Attempt = run.Attempt + 1 };
                    return (new WriteResult<long>.Written(runId),
                        held with
                        {
                            Commits = [.. held.Commits.Select(each => each.Id == commit.Id
                                ? each with
                                {
                                    WorkflowRuns = [.. each.WorkflowRuns!.Select(other => other.Id == runId ? again : other)],
                                    CheckRuns = [.. each.CheckRuns.Select(Rerunning)],
                                }
                                : each)],
                        },
                        new FakeWrite("rerun_failed_jobs", repository.Id, 0, commit.Id, null, null, AppLogin, RerunCi, Run: runId));
                });
            default:
                return new WriteResult<long>.Refused(StatusCodes.Status404NotFound, Message: null);
        }
    }
}