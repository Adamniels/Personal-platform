using Dapper;

using DevFlow.CodeHost;

using PlatformData;

namespace DevFlow.Acting;

/// <summary>A card of Dev flow's own the caller asked to merge or send back, as stored, with what
/// acting needs.</summary>
/// <param name="State">The card's state; only <c>waiting_for_owner</c> is merged, and it or
/// <c>stopped</c> sent back.</param>
/// <param name="Reason">Why it is in its state, null when there is nothing to say.</param>
/// <param name="PullRequestNumber">Its pull request's number, null before one was opened.</param>
/// <param name="HeadCommit">The commit its newest build or fix that succeeded checked, null
/// without one.</param>
/// <param name="Stopped">Whether the project is stopped, by what landed on its default branch.</param>
/// <param name="Sendable">Whether it is a card of a feature that landed in the feature's branch, of a
/// feature neither merged nor closed, which is sent back on its issue, by
/// <see cref="Features.SendingBack.Sendable"/>.</param>
/// <param name="Offered">Whether Merge is offered for it, by <see cref="Merging.CardMergeOffers.OfferedSql"/>.</param>
/// <param name="MergeableCommit">The head everything that must pass held on as the merge check last
/// read it, which merging names, null when none.</param>
public sealed record CardTarget(
    Guid ProjectId,
    long Installation,
    long RepositoryId,
    string Owner,
    string Name,
    int Number,
    string State,
    string? Reason,
    int? PullRequestNumber,
    string? HeadCommit,
    bool Stopped,
    bool Sendable,
    bool Offered,
    string? MergeableCommit)
{
    /// <summary>The repository, as the code host is asked for it.</summary>
    public Repository Repository => new(Installation, RepositoryId, Owner, Name);
}

/// <summary>A feature of Dev flow's own the caller asked to merge or send back, as stored, with
/// what acting needs.</summary>
/// <param name="Title">The parent's title as last read.</param>
/// <param name="State">The feature's state; only <c>ready</c> and <c>waiting_for_owner</c> are
/// merged or sent back.</param>
/// <param name="PullRequestNumber">Its pull request to the default branch, null before one is
/// opened.</param>
/// <param name="PullRequestUrl">Where it is, beside its number.</param>
/// <param name="Head">The feature branch's head as its watch last named it, null before it named
/// one.</param>
/// <param name="CiPassed">The head CI last passed on, as the minute read it, null when none.</param>
/// <param name="Into">The default branch, as its watch names it, null before it is watched.</param>
/// <param name="Stopped">Whether the project is stopped.</param>
public sealed record FeatureTarget(
    Guid ProjectId,
    long Installation,
    long RepositoryId,
    string Owner,
    string Name,
    int Number,
    string Title,
    string State,
    int? PullRequestNumber,
    string? PullRequestUrl,
    string? Head,
    string? CiPassed,
    string? Into,
    bool Stopped)
{
    /// <summary>The repository, as the code host is asked for it.</summary>
    public Repository Repository => new(Installation, RepositoryId, Owner, Name);
}

/// <summary>
/// The cards and features the page acts on, read through the door as the caller, so another user's
/// card is not found rather than refused. See "Acting from the page" in devflow/README.md.
/// </summary>
public sealed class ActionStore(UserDb database)
{
    /// <summary>The caller's card with the number in their project, or null when they have no
    /// such project or card.</summary>
    public async Task<CardTarget?> FindCard(Guid userId, Guid projectId, int number, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<CardTarget>(new CommandDefinition(
            $"""
            SELECT p.id AS ProjectId, p.installation_id AS Installation, p.repository_id AS RepositoryId, p.owner AS Owner,
                   p.name AS Name, cards.number AS Number, cards.state AS State, cards.reason AS Reason,
                   cards.pull_request_number AS PullRequestNumber,
                   (SELECT r.head_commit FROM runs r WHERE r.project_id = cards.project_id AND r.card_number = cards.number
                      AND r.kind IN ('build', 'fix', 'conflict') AND r.result = 'succeeded'
                    ORDER BY r.started_at DESC, r.id DESC LIMIT 1) AS HeadCommit,
                   EXISTS (SELECT 1 FROM project_stops s WHERE s.project_id = p.id) AS Stopped,
                   {Features.SendingBack.Sendable} AS Sendable,
                   {Merging.CardMergeOffers.OfferedSql} AS Offered, cards.mergeable_commit AS MergeableCommit
            FROM cards JOIN projects p ON p.id = cards.project_id
            WHERE p.id = @projectId AND cards.number = @number
            """,
            new { projectId, number },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>The caller's feature with the number in their project, or null when they have no
    /// such project or feature.</summary>
    public async Task<FeatureTarget?> FindFeature(Guid userId, Guid projectId, int number, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<FeatureTarget>(new CommandDefinition(
            """
            SELECT p.id AS ProjectId, p.installation_id AS Installation, p.repository_id AS RepositoryId, p.owner AS Owner,
                   p.name AS Name, f.number AS Number, f.title AS Title, f.state AS State,
                   f.pull_request_number AS PullRequestNumber, f.pull_request_url AS PullRequestUrl,
                   h.last_commit AS Head, f.ci_passed_commit AS CiPassed, d.branch AS Into,
                   EXISTS (SELECT 1 FROM project_stops s WHERE s.project_id = p.id) AS Stopped
            FROM features f
            JOIN projects p ON p.id = f.project_id
            LEFT JOIN branch_watches h ON h.project_id = f.project_id AND h.feature_id = f.id
            LEFT JOIN branch_watches d ON d.project_id = f.project_id AND d.feature_id IS NULL
            WHERE p.id = @projectId AND f.number = @number
            """,
            new { projectId, number },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
}