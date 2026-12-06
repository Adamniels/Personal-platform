namespace DevFlow.CodeHost.GitHub;

public sealed partial class GitHubCodeHost
{
    /// <summary>Whether the installation granted Actions to write, from the same kept read of it as
    /// <see cref="WorkflowsGranted"/>, see <see cref="InstallationTokens.ActionsGranted"/>.</summary>
    public Task<CodeHostResult<bool>> ActionsGranted(Guid userId, Repository repository, CancellationToken cancellationToken) =>
        _tokens.ActionsGranted(repository, cancellationToken);

    public Task<CodeHostResult<IReadOnlyList<WorkflowRun>>> WorkflowRuns(Guid userId, Repository repository, string commit, CancellationToken cancellationToken) =>
        throw new NotImplementedException();

    public Task<WriteResult<long>> RerunFailedJobs(Guid userId, Repository repository, long runId, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}