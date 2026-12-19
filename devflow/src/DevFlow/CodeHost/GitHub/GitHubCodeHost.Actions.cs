using System.Net;

namespace DevFlow.CodeHost.GitHub;

/// <summary>
/// GitHub Actions, as the app: a commit's workflow runs, and running the failed jobs of one again.
/// Both ask <see cref="InstallationTokens.ForWrite"/> for a <see cref="WritePurpose.RerunCi"/> key
/// of their own, <c>actions: write</c> and <c>metadata: read</c>, since listing runs needs Actions
/// read, which the read token must never ask for: a token request naming a permission the
/// installation has not granted fails whole, and every read would fail with it. Without the
/// grant the key is not found, and so is the answer. Nothing is retried or remembered. See
/// "GitHub" in devflow/docs/devflow-architecture.md.
/// </summary>
public sealed partial class GitHubCodeHost
{
    /// <summary>Whether the installation granted Actions to write, from the same kept read of it as
    /// <see cref="WorkflowsGranted"/>, see <see cref="InstallationTokens.ActionsGranted"/>.</summary>
    public Task<CodeHostResult<bool>> ActionsGranted(Guid userId, Repository repository, CancellationToken cancellationToken) =>
        _tokens.ActionsGranted(repository, cancellationToken);

    /// <summary>
    /// <c>GET /repos/{owner}/{repo}/actions/runs?head_sha={sha}&amp;per_page=100</c>, every page, with
    /// the rerun key: each run's <c>id</c>, <c>name</c>, <c>status</c> and <c>conclusion</c>, mapped
    /// as a check run's, and <c>run_attempt</c>. A word the adapter does not know makes the whole
    /// answer unavailable.
    /// </summary>
    public async Task<CodeHostResult<IReadOnlyList<WorkflowRun>>> WorkflowRuns(Guid userId, Repository repository, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(commit);
        var key = await _tokens.ForWrite(repository, WritePurpose.RerunCi, cancellationToken);
        if (key is not CodeHostResult<AppWriteToken>.Found found)
        {
            return Fail<AppWriteToken, IReadOnlyList<WorkflowRun>>(key);
        }

        return await Runs(repository, commit, found.Value, cancellationToken);
    }

    /// <summary>The workflow runs on <paramref name="commit"/>, read with <paramref name="key"/>, see
    /// <see cref="WorkflowRuns"/>.</summary>
    private async Task<CodeHostResult<IReadOnlyList<WorkflowRun>>> Runs(Repository repository, string commit, AppWriteToken key, CancellationToken cancellationToken) =>
        Map(
            await List<WorkflowRunsAnswer, WorkflowRunAnswer>(
                $"{Repo(repository)}/actions/runs?head_sha={Escape(commit)}&per_page=100",
                page => page.WorkflowRuns,
                WithKey(key, cancellationToken)),
            runs => (IReadOnlyList<WorkflowRun>)[.. runs.Select(run => new WorkflowRun(
                run.Id,
                run.Name ?? "",
                ToCheckStatus(run.Status),
                run.Conclusion is null ? null : ToConclusion(run.Conclusion),
                run.RunAttempt))]);

    /// <summary>
    /// <c>POST /repos/{owner}/{repo}/actions/runs/{run_id}/rerun-failed-jobs</c>, with no body and
    /// the rerun key. <c>201</c> is written, with the run's id, since GitHub answers no body;
    /// <c>5xx</c> or no answer unavailable; any other status refused with it and GitHub's words,
    /// <c>403</c> and <c>404</c> among them. A key that is not found is refused as <c>404</c>, with
    /// nothing posted.
    /// </summary>
    public async Task<WriteResult<long>> RerunFailedJobs(Guid userId, Repository repository, long runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var key = await _tokens.ForWrite(repository, WritePurpose.RerunCi, cancellationToken);
        switch (key)
        {
            case CodeHostResult<AppWriteToken>.NotFound:
                return new WriteResult<long>.Refused((int)HttpStatusCode.NotFound, Message: null);
            case CodeHostResult<AppWriteToken>.Unavailable unavailable:
                return new WriteResult<long>.Unavailable(unavailable.RetryAt);
            case CodeHostResult<AppWriteToken>.Found found:
                found.Value.Require(WritePurpose.RerunCi, repository);
                var answer = await Send<object>(HttpMethod.Post, Invariant($"{Repo(repository)}/actions/runs/{runId}/rerun-failed-jobs"), null, found.Value.Value, cancellationToken);
                return answer switch
                {
                    null => new WriteResult<long>.Unavailable(RetryAt: null),
                    { Status: HttpStatusCode.Created } => new WriteResult<long>.Written(runId),
                    { Status: var status } when (int)status >= 500 => new WriteResult<long>.Unavailable(RetryAt: null),
                    _ => new WriteResult<long>.Refused((int)answer.Status, Message(answer.Body)),
                };
            default:
                throw new InvalidOperationException("not a result");
        }
    }

    /// <summary>
    /// Reads a page with <paramref name="key"/>, the app's key for one purpose, never the read
    /// token. Nothing is remembered for a conditional request, since the key is made for this read
    /// alone. Not found on <c>404</c>, and otherwise as <see cref="GitHubHttp.Failure"/> says.
    /// </summary>
    private Func<Uri, Task<CodeHostResult<Page>>> WithKey(AppWriteToken key, CancellationToken cancellationToken) =>
        async address =>
        {
            using var request = GitHubHttp.Request(HttpMethod.Get, address, GitHubHttp.JsonMediaType);
            request.Headers.Authorization = new("Bearer", key.Value);
            var answer = await GitHubHttp.Send(_factory, request, cancellationToken);
            if (answer is null)
            {
                return new CodeHostResult<Page>.Unavailable(RetryAt: null);
            }

            return answer.Status == HttpStatusCode.OK
                ? new CodeHostResult<Page>.Found(new Page(answer.Body, Next(answer.Headers)))
                : GitHubHttp.Failure<Page>(answer, _time);
        };

    /// <summary>A page of a commit's workflow runs, of which only the runs are read.</summary>
    private sealed record WorkflowRunsAnswer(IReadOnlyList<WorkflowRunAnswer> WorkflowRuns);

    /// <summary>A workflow run as GitHub answers one, the fields read and no more; GitHub documents
    /// its name as nullable.</summary>
    private sealed record WorkflowRunAnswer(long Id, string? Name, string Status, string? Conclusion, int RunAttempt);
}