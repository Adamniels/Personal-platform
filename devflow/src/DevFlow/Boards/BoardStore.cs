using Dapper;

using DevFlow.Cards;

using Npgsql;

using PlatformData;

namespace DevFlow.Boards;

/// <summary>
/// A project's board, read through the door as the project's user from what Dev flow stored: its
/// cards and features, and <c>project_issues</c>, which each read of the project fills; never from
/// GitHub. See "The board" in devflow/README.md.
/// </summary>
public static class BoardStore
{
    /// <summary>
    /// The project's board at <paramref name="now"/>, or null when the user has no such project.
    /// Each card takes its labels, and the parent it is a sub-issue of, from its stored issue, and
    /// is marked for review by its own label or its feature's parent's; an issue that is neither a
    /// card nor a labelled feature's parent is placed by its labels. Labels are matched whatever
    /// their case, as picking matches them.
    /// </summary>
    public static async Task<Board?> Read(UserDb database, Guid userId, Guid projectId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction<Board?>(userId, async transaction =>
            await Facts(transaction, projectId, cancellationToken) is { } facts
                ? BoardLanes.Build(facts.Features, facts.Entries, facts.MostRounds, facts.MostFeatureRounds, now, facts.Zone)
                : null, cancellationToken);
    }

    /// <summary>What the board of the project is built from, read inside <paramref name="transaction"/>,
    /// which runs as the project's user: its features, its cards and stored issues as entries, the fix
    /// rounds it gives and the user's zone; null when the user has no such project. The list of what
    /// needs the owner reads his steps from it too, by <see cref="OwnerSteps.Of"/>, so the two agree.</summary>
    public static async Task<BoardFacts?> Facts(NpgsqlTransaction transaction, Guid projectId, CancellationToken cancellationToken) =>
        (await FactsOf(transaction, [projectId], cancellationToken)).GetValueOrDefault(projectId);

    /// <summary>What the board of each of <paramref name="projectIds"/> is built from, as
    /// <see cref="Facts"/> reads one, in the same five queries however many projects there are, so
    /// the list of what needs the owner reads every project's steps at once. A project the user does
    /// not have is left out.</summary>
    public static async Task<IReadOnlyDictionary<Guid, BoardFacts>> FactsOf(NpgsqlTransaction transaction, IReadOnlyList<Guid> projectIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(projectIds);
        var ids = projectIds.ToArray();
        var settings = (await transaction.Connection!.QueryAsync<Labels>(new CommandDefinition(
            """
            SELECT p.id AS ProjectId, s.pickup_label AS Pickup, s.owner_task_label AS OwnerStep, s.review_label AS Review,
                   s.fix_rounds_card AS FixRoundsCard, s.fix_rounds_feature AS FixRoundsFeature
            FROM projects p LEFT JOIN project_settings s ON s.project_id = p.id
            WHERE p.id = ANY (@ids)
            """,
            new { ids },
            transaction,
            cancellationToken: cancellationToken))).ToList();
        if (settings.Count == 0)
        {
            return new Dictionary<Guid, BoardFacts>();
        }

        var zone = await DevFlowTime.ZoneOf(transaction, cancellationToken);
        var issues = (await transaction.Connection!.QueryAsync<IssueRow>(new CommandDefinition(
            """
            SELECT project_id AS ProjectId, number AS Number, title AS Title, web_url AS WebUrl, open AS Open, closed_at AS ClosedAt,
                   parent_number AS Parent, sub_issues AS SubIssues, labels AS Labels, waits_for AS WaitsFor
            FROM project_issues WHERE project_id = ANY (@ids)
            """,
            new { ids },
            transaction,
            cancellationToken: cancellationToken))).ToLookup(issue => issue.ProjectId);
        var features = (await transaction.Connection!.QueryAsync<FeatureRow>(new CommandDefinition(
            """
            SELECT f.project_id AS ProjectId, f.number AS Number, f.title AS Title, f.web_url AS WebUrl, f.state AS State, f.changed_at AS ChangedAt,
                   f.reason AS Reason, f.fix_round AS FixRounds, f.next_fix_round AS FixRound,
                   (SELECT min(r.started_at) FROM runs r
                    WHERE r.project_id = f.project_id
                      AND (r.feature_number = f.number
                           OR r.card_number IN (SELECT c.number FROM cards c WHERE c.project_id = f.project_id AND c.feature_id = f.id))) AS StartedAt
            FROM features f WHERE f.project_id = ANY (@ids)
            """,
            new { ids },
            transaction,
            cancellationToken: cancellationToken))).ToLookup(feature => feature.ProjectId);
        var cards = (await transaction.Connection!.QueryAsync<CardRow>(new CommandDefinition(
            $"""
            SELECT cards.project_id AS ProjectId, cards.number AS Number, cards.title AS Title, cards.web_url AS WebUrl, cards.state AS State,
                   {CardStore.ShownReason} AS Reason, cards.waits_for AS WaitsFor, cards.priority AS Priority,
                   f.number AS Feature, cards.position AS Position, cards.sent_backs AS SentBacks,
                   cards.fix_rounds AS FixRounds, cards.fix_round AS FixRound, cards.changed_at AS ChangedAt,
                   cards.pull_request_number AS MergePullRequest, coalesce(cards.mergeable_commit, m.head_commit) AS MergeHead, m.base AS MergeBase,
                   {Merging.CardMergeOffers.DevFlowsTurnSql} AS DevFlowsTurn,
                   CASE WHEN m.head_commit IS NOT NULL THEN
                       (SELECT count(*) FROM ({Decisions.DecisionStore.ForOwnerSql("cards.project_id", "cards.number")}) o)::int
                   ELSE 0 END AS MergeDecisions
            FROM cards LEFT JOIN features f ON f.id = cards.feature_id
            -- What a card offered for the owner's merge names, by CardMergeOffers, the commit that
            -- passed, with the base of its newest build or fix that succeeded, as "Needs you"
            -- reads it.
            LEFT JOIN LATERAL (SELECT r.head_commit, r.base FROM runs r
                               WHERE {Merging.CardMergeOffers.OfferedSql}
                                 AND r.project_id = cards.project_id AND r.card_number = cards.number
                                 AND r.kind IN ('build', 'fix') AND r.result = 'succeeded'
                               ORDER BY r.started_at DESC, r.id DESC LIMIT 1) m ON true
            WHERE cards.project_id = ANY (@ids)
            """,
            new { ids },
            transaction,
            cancellationToken: cancellationToken))).ToLookup(card => card.ProjectId);

        return settings.ToDictionary(
            labels => labels.ProjectId,
            labels => Built(labels, issues[labels.ProjectId].ToDictionary(issue => issue.Number), [.. features[labels.ProjectId]], [.. cards[labels.ProjectId]], zone));
    }

    /// <summary>One project's facts from its rows.</summary>
    private static BoardFacts Built(Labels labels, Dictionary<int, IssueRow> issues, List<FeatureRow> features, List<CardRow> cards, TimeZoneInfo zone)
    {
        var mostRounds = labels.FixRoundsCard ?? Projects.RunSettings.Defaults.FixRoundsCard;
        var mostFeatureRounds = labels.FixRoundsFeature ?? Projects.RunSettings.Defaults.FixRoundsFeature;

        static bool Has(IssueRow? issue, string? label) => issue is not null && label is not null && issue.Labels.Contains(label, StringComparer.OrdinalIgnoreCase);
        var featureNumbers = features.Select(feature => feature.Number).ToHashSet();
        var cardNumbers = cards.Select(card => card.Number).ToHashSet();
        var entries = new List<BoardEntry>();
        foreach (var card in cards)
        {
            var issue = issues.GetValueOrDefault(card.Number);
            entries.Add(new BoardEntry
            {
                Number = card.Number,
                Title = card.Title,
                WebUrl = card.WebUrl,
                State = card.State,
                Reason = card.Reason,
                WaitsFor = card.WaitsFor,
                Open = card.State != "done",
                PickupLabelled = true,
                OwnerStepLabelled = Has(issue, labels.OwnerStep),
                ForReview = Has(issue, labels.Review),
                FeatureForReview = card.Feature is { } feature && Has(issues.GetValueOrDefault(feature), labels.Review),
                Priority = card.Priority,
                Parent = issue?.Parent,
                SubIssues = issue?.SubIssues ?? 0,
                Feature = card.Feature,
                Position = card.Position,
                Started = CardStore.Started(card.State, card.SentBacks),
                FixRounds = card.FixRounds,
                FixRound = card.FixRound,
                DevFlowsTurn = card.DevFlowsTurn,
                HasPullRequest = card.MergePullRequest is not null,
                Merge = card.MergeHead is { } head && card.MergePullRequest is { } pullRequest && card.MergeBase is { } mergeBase
                    ? new BoardMerge(head, pullRequest, mergeBase, card.MergeDecisions)
                    : null,
                EndedAt = card.State == "done" ? Utc(card.ChangedAt) : null,
            });
        }

        foreach (var issue in issues.Values.Where(issue => !cardNumbers.Contains(issue.Number) && !featureNumbers.Contains(issue.Number)))
        {
            entries.Add(new BoardEntry
            {
                Number = issue.Number,
                Title = issue.Title,
                WebUrl = issue.WebUrl,
                WaitsFor = [.. issue.WaitsFor.Select(number => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"#{number}"))],
                Open = issue.Open,
                PickupLabelled = Has(issue, labels.Pickup),
                OwnerStepLabelled = Has(issue, labels.OwnerStep),
                ForReview = Has(issue, labels.Review),
                Priority = CardPicker.Priority(issue.Labels),
                Parent = issue.Parent,
                SubIssues = issue.SubIssues,
                EndedAt = issue.ClosedAt is { } closed ? Utc(closed) : null,
            });
        }

        return new BoardFacts(
            [.. features.Select(feature => new BoardFeature(
                feature.Number, feature.Title, feature.WebUrl, feature.State, Has(issues.GetValueOrDefault(feature.Number), labels.Review),
                feature.StartedAt is { } at ? Utc(at) : null, Utc(feature.ChangedAt), feature.Reason, feature.FixRounds,
                feature.State == "fixing" ? feature.FixRound : null))],
            entries,
            mostRounds,
            mostFeatureRounds,
            zone);
    }

    private static DateTimeOffset Utc(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));

    /// <summary>The project's labels and fix rounds; each null only for a project with no settings row.</summary>
    private sealed record Labels(Guid ProjectId, string? Pickup, string? OwnerStep, string? Review, int? FixRoundsCard, int? FixRoundsFeature);

    /// <summary>A stored issue, set by property: Dapper reads an array no constructor parameter
    /// matches.</summary>
    private sealed class IssueRow
    {
        public Guid ProjectId { get; init; }

        public int Number { get; init; }

        public string Title { get; init; } = "";

        public string WebUrl { get; init; } = "";

        public bool Open { get; init; }

        public DateTime? ClosedAt { get; init; }

        public int? Parent { get; init; }

        public int SubIssues { get; init; }

        public string[] Labels { get; init; } = [];

        public int[] WaitsFor { get; init; } = [];
    }

    private sealed record FeatureRow(Guid ProjectId, int Number, string Title, string WebUrl, string State, DateTime ChangedAt, string? Reason, int FixRounds, int? FixRound, DateTime? StartedAt);

    /// <summary>A stored card, set by property, as <see cref="IssueRow"/> is.</summary>
    private sealed class CardRow
    {
        public Guid ProjectId { get; init; }

        public int Number { get; init; }

        public string Title { get; init; } = "";

        public string WebUrl { get; init; } = "";

        public string State { get; init; } = "";

        public string? Reason { get; init; }

        public string[] WaitsFor { get; init; } = [];

        public string Priority { get; init; } = "";

        public int? Feature { get; init; }

        public int? Position { get; init; }

        public int SentBacks { get; init; }

        public int FixRounds { get; init; }

        public int? FixRound { get; init; }

        public DateTime ChangedAt { get; init; }

        public int? MergePullRequest { get; init; }

        public string? MergeHead { get; init; }

        public string? MergeBase { get; init; }

        public int MergeDecisions { get; init; }

        public bool DevFlowsTurn { get; init; }
    }
}
/// <summary>What a project's board is built from, as <see cref="BoardStore.Facts"/> reads it.</summary>
public sealed record BoardFacts(IReadOnlyList<BoardFeature> Features, IReadOnlyList<BoardEntry> Entries, int MostRounds, int MostFeatureRounds, TimeZoneInfo Zone);