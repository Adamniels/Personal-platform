using Dapper;

using DevFlow.Link;

using PlatformData;

namespace DevFlow.Reading;

/// <summary>
/// What Dev flow did for the caller, for Home: what happened since yesterday, newest first, and how
/// many cards were done on each of the last seven days. Read from what Dev flow stored, never from
/// GitHub, in the caller's zone through <see cref="DevFlowTime"/>. A card is done when it is merged,
/// into its feature's branch or, on its own, into the default branch: a card <c>done</c> with its
/// pull request, at its <c>merged_at</c>, which is set only as it lands, so nothing done to it after,
/// such as its issue opened and closed again, moves it as it moves <c>changed_at</c>; a feature is in
/// main at its own <c>merged_at</c>. The owner's own steps are done by him, and never a card done
/// here. See <c>GET /devflow/api/display</c> under "What it serves" in devflow/README.md.
/// </summary>
public static class WhatHappened
{
    /// <summary>How many lines of what happened Home is sent.</summary>
    public const int Shown = 5;

    /// <summary>How many days the week counts, today the last.</summary>
    public const int Days = 7;

    /// <summary>The first instant "since yesterday" holds: midnight at the start of yesterday in
    /// <paramref name="zone"/>, so a day across a change of summer time is 23 or 25 hours.</summary>
    public static DateTimeOffset SinceOf(DateTimeOffset now, TimeZoneInfo zone) =>
        DevFlowTime.StartOf(DevFlowTime.DayOf(now, zone).AddDays(-1), zone);

    /// <summary>The week's days in <paramref name="zone"/>, oldest first and today last.</summary>
    public static IReadOnlyList<DateOnly> WeekOf(DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DevFlowTime.DayOf(now, zone);
        return [.. Enumerable.Range(0, Days).Select(back => today.AddDays(back - (Days - 1)))];
    }

    /// <summary>What happened for <paramref name="userId"/> since yesterday, at most
    /// <see cref="Shown"/> lines, and the week's cards done, as of <paramref name="now"/>.</summary>
    public static async Task<(IReadOnlyList<DisplayHappening> Recent, IReadOnlyList<DisplayDay> Week)> For(UserDb database, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction(userId, async transaction =>
        {
            var zone = await DevFlowTime.ZoneOf(transaction, cancellationToken);
            var since = SinceOf(now, zone);
            var week = WeekOf(now, zone);
            // The week starts before yesterday, so one read of the merged cards serves both.
            var from = DevFlowTime.StartOf(week[0], zone);
            var merged = await transaction.Connection!.QueryAsync<MergedRow>(new CommandDefinition(
                """
                SELECT c.project_id AS ProjectId, p.name AS Project, c.merged_at AS At, f.number AS Feature, f.title AS FeatureTitle
                FROM cards c
                JOIN projects p ON p.id = c.project_id
                LEFT JOIN features f ON f.project_id = c.project_id AND f.id = c.feature_id
                WHERE c.state = 'done' AND c.pull_request_number IS NOT NULL AND c.merged_at >= @from AND c.merged_at <= @now
                """,
                new { from, now },
                transaction,
                cancellationToken: cancellationToken));
            var features = await transaction.Connection!.QueryAsync<FeatureRow>(new CommandDefinition(
                """
                SELECT f.project_id AS ProjectId, p.name AS Project, f.number AS Number, f.title AS Title, f.merged_at AS At, 'merged' AS Kind
                FROM features f JOIN projects p ON p.id = f.project_id
                WHERE f.state = 'merged' AND f.merged_at >= @since AND f.merged_at <= @now
                UNION ALL
                SELECT f.project_id, p.name, f.number, f.title, max(r.reviewed_at), 'approved'
                FROM feature_reviews r
                JOIN features f ON f.project_id = r.project_id AND f.number = r.feature_number
                JOIN projects p ON p.id = f.project_id
                WHERE r.verdict = 'approve' AND r.reviewed_at >= @since AND r.reviewed_at <= @now
                GROUP BY f.project_id, p.name, f.number, f.title
                """,
                new { since, now },
                transaction,
                cancellationToken: cancellationToken));
            var stops = await transaction.Connection!.QueryAsync<StopRow>(new CommandDefinition(
                """
                SELECT c.project_id AS ProjectId, p.name AS Project, c.number AS Number, c.title AS Title, c.stopped_at AS At
                FROM cards c JOIN projects p ON p.id = c.project_id
                WHERE c.stopped_at >= @since AND c.stopped_at <= @now
                """,
                new { since, now },
                transaction,
                cancellationToken: cancellationToken));
            return Of([.. merged], [.. features], [.. stops], since, week, zone);
        }, cancellationToken);
    }

    /// <summary>
    /// The lines and the week of what was read. The cards merged are one line per feature and day
    /// in the zone, the cards on their own one per project and day, each at its newest merge; a
    /// feature merged, a feature approved, its newest approval, and a card stopped are a line each.
    /// Newest first, at most <see cref="Shown"/>; lines of the same time in the order above. The
    /// week counts every card merged on each of its days, days with none at 0.
    /// </summary>
    internal static (IReadOnlyList<DisplayHappening> Recent, IReadOnlyList<DisplayDay> Week) Of(
        IReadOnlyList<MergedRow> merged,
        IReadOnlyList<FeatureRow> features,
        IReadOnlyList<StopRow> stops,
        DateTimeOffset since,
        IReadOnlyList<DateOnly> week,
        TimeZoneInfo zone)
    {
        DateTimeOffset Zoned(DateTime at) => TimeZoneInfo.ConvertTime(GitHubLink.Utc(at), zone);

        var lines = new List<(int Rank, DisplayHappening Line)>();
        foreach (var group in merged
                     .Where(card => GitHubLink.Utc(card.At) >= since)
                     .GroupBy(card => (card.ProjectId, card.Feature, Day: DevFlowTime.DayOf(GitHubLink.Utc(card.At), zone))))
        {
            var first = group.First();
            var path = group.Key.Feature is { } number
                ? FeaturePath(group.Key.ProjectId, number)
                : DisplayProject.Projects(group.Key.ProjectId);
            lines.Add((0, new(HappenedKinds.CardsMerged, group.Count(), first.FeatureTitle, first.Project, Zoned(group.Max(card => card.At)), path)));
        }

        foreach (var feature in features)
        {
            var (kind, rank) = feature.Kind == "merged" ? (HappenedKinds.FeatureMerged, 1) : (HappenedKinds.FeatureApproved, 2);
            lines.Add((rank, new(kind, 1, feature.Title, feature.Project, Zoned(feature.At), FeaturePath(feature.ProjectId, feature.Number))));
        }

        foreach (var stop in stops)
        {
            lines.Add((3, new(HappenedKinds.CardStopped, 1, stop.Title, stop.Project, Zoned(stop.At), $"{DisplayProject.Projects(stop.ProjectId)}/cards/{stop.Number}")));
        }

        var recent = lines
            .OrderByDescending(each => each.Line.At.ToUnixTimeMilliseconds())
            .ThenBy(each => each.Rank)
            .Take(Shown)
            .Select(each => each.Line)
            .ToList();
        var counted = merged
            .GroupBy(card => DevFlowTime.DayOf(GitHubLink.Utc(card.At), zone))
            .ToDictionary(day => day.Key, day => day.Count());
        return (recent, [.. week.Select(day => new DisplayDay(day, counted.GetValueOrDefault(day)))]);
    }

    /// <summary>A feature's page, as <c>featurePath</c> in devflow/web/src/sections.ts.</summary>
    public static string FeaturePath(Guid projectId, int number) => $"{DisplayProject.Projects(projectId)}/features/{number}";

    /// <summary>A card merged, as stored.</summary>
    internal sealed record MergedRow(Guid ProjectId, string Project, DateTime At, int? Feature, string? FeatureTitle);

    /// <summary>A feature merged or approved, <c>Kind</c> <c>merged</c> or <c>approved</c>.</summary>
    internal sealed record FeatureRow(Guid ProjectId, string Project, int Number, string Title, DateTime At, string Kind);

    /// <summary>A card that stopped.</summary>
    internal sealed record StopRow(Guid ProjectId, string Project, int Number, string Title, DateTime At);
}

/// <summary>The fixed list of kinds a line of what happened can be, each a name the core writes the
/// words for. A new one changes contracts/display/devflow.json and the core's <c>HappenedKind</c>
/// with it.</summary>
public static class HappenedKinds
{
    /// <summary>Cards merged into a feature's branch, or on their own into the default branch, on
    /// one day.</summary>
    public const string CardsMerged = "cards_merged";

    /// <summary>A feature merged into the default branch.</summary>
    public const string FeatureMerged = "feature_merged";

    /// <summary>A feature whose whole review approved it.</summary>
    public const string FeatureApproved = "feature_approved";

    /// <summary>A card that stopped.</summary>
    public const string CardStopped = "card_stopped";
}

/// <summary>One line of what happened since yesterday, as data: never words to show.</summary>
/// <param name="Kind">One of <see cref="HappenedKinds"/>.</param>
/// <param name="Count">How many cards were merged, for <c>cards_merged</c>; 1 for every other
/// kind.</param>
/// <param name="Title">The feature's title, for the cards merged in a feature and a feature merged
/// or approved; the card's, for a card stopped; null for cards merged on their own.</param>
/// <param name="Project">The repository's name.</param>
/// <param name="At">When, the newest of the cards merged, in RFC 3339 in the offset of the caller's
/// zone.</param>
/// <param name="Path">Its page: the feature's, the card's, or the project's board for cards on their
/// own.</param>
public sealed record DisplayHappening(string Kind, int Count, string? Title, string Project, DateTimeOffset At, string Path);

/// <summary>One day of the week, as data.</summary>
/// <param name="Day">The day in the caller's zone, as 2026-12-27.</param>
/// <param name="Cards">How many cards were merged on it.</param>
public sealed record DisplayDay(DateOnly Day, int Cards);