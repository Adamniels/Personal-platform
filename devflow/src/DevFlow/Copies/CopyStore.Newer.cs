using Dapper;

using DevFlow.CodeHost;

using PlatformData;

namespace DevFlow.Copies;

public sealed partial class CopyStore
{
    /// <summary>
    /// On the project's minute, once its branches were watched: for each copy of the user's project
    /// not ended whose feature's branch is now at another commit than the copy, one it has not
    /// counted yet, how many commits that one is ahead of the copy's, as the code host compares
    /// them, kept on the copy so its feature's page says so without asking. The copy itself never
    /// moves. A comparison the code host does not answer is asked again on the next minute.
    /// </summary>
    public static async Task CountNewer(UserDb database, ICodeHost host, Guid userId, Guid projectId, Repository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(host);
        var moved = await database.InUserTransaction(userId, async transaction => (await transaction.Connection!.QueryAsync<Moved>(new CommandDefinition(
            $"""
            SELECT c.id AS Id, c.commit AS Commit, {Jobs.JobStore.FeatureHeadOf} AS Head
            FROM copies c JOIN features ON features.project_id = c.project_id AND features.id = c.feature_id
            WHERE c.project_id = @projectId AND c.ended_at IS NULL
              AND {Jobs.JobStore.FeatureHeadOf} IS NOT NULL AND {Jobs.JobStore.FeatureHeadOf} <> c.commit
              AND c.newer_commit IS DISTINCT FROM {Jobs.JobStore.FeatureHeadOf}
            """,
            new { projectId },
            transaction,
            cancellationToken: cancellationToken))).ToList(), cancellationToken);
        foreach (var copy in moved)
        {
            if (await host.Ahead(userId, repository, copy.Commit, copy.Head, cancellationToken) is not CodeHostResult<int>.Found { Value: var ahead })
            {
                continue;
            }

            await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE copies SET newer_commit = @head, newer_by = @ahead WHERE id = @id AND ended_at IS NULL",
                new { id = copy.Id, head = copy.Head, ahead },
                transaction,
                cancellationToken: cancellationToken)), cancellationToken);
        }
    }

    private sealed record Moved(Guid Id, string Commit, string Head);
}