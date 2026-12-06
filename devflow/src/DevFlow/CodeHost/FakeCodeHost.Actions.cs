namespace DevFlow.CodeHost;

public sealed partial class FakeCodeHost
{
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

    public Task<CodeHostResult<IReadOnlyList<WorkflowRun>>> WorkflowRuns(Guid userId, Repository repository, string commit, CancellationToken cancellationToken) =>
        throw new NotImplementedException();

    public Task<WriteResult<long>> RerunFailedJobs(Guid userId, Repository repository, long runId, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}