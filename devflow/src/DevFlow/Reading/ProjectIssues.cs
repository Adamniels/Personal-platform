using Dapper;

using DevFlow.CodeHost;

using Npgsql;

namespace DevFlow.Reading;

/// <summary>An issue as a read stores it: as the code host listed it, and the numbers of the open
/// issues of the same repository it is blocked by, read only for an open owner's step.</summary>
public sealed record ReadIssue(RepositoryIssue Issue, IReadOnlyList<int> WaitsFor);

/// <summary>
/// Every open issue of a project and every one closed in the last <see cref="DaysBack"/> days,
/// labelled or not, which each read of the project lists as the app and stores in
/// <c>project_issues</c>, in the transaction that stores its cards, so the board can show a
/// Backlog and a Done that miss nothing. See "Cards" under "What waits" in devflow/README.md.
/// </summary>
public static class ProjectIssues
{
    /// <summary>How many days before today an issue closed is still read.</summary>
    public const int DaysBack = 14;

    /// <summary>The first instant still read: the start of the day <see cref="DaysBack"/> days
    /// before today in the user's zone, so closed in the last 14 days is today and the 14 before
    /// it, counted as every other day Dev flow counts.</summary>
    public static DateTimeOffset Since(DateTimeOffset now, TimeZoneInfo zone) =>
        DevFlowTime.StartOf(DevFlowTime.DayOf(now, zone).AddDays(-DaysBack), zone);

    /// <summary>
    /// The repository's open issues, then those closed since <paramref name="since"/>, each once,
    /// as the code host answers now; the first list that fails fails the read, so part of the
    /// issues is never stored as all of them. An issue listed in both, closed between the two
    /// lists, is kept as open, the first answer, until the next read.
    /// </summary>
    public static async Task<CodeHostResult<IReadOnlyList<ReadIssue>>> Read(ICodeHost host, Guid userId, Repository repository, DateTimeOffset since, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        var open = await host.OpenIssues(userId, repository, cancellationToken);
        if (open is not CodeHostResult<IReadOnlyList<RepositoryIssue>>.Found { Value: var opened })
        {
            return Fail(open);
        }

        var closed = await host.RecentlyClosedIssues(userId, repository, since, cancellationToken);
        if (closed is not CodeHostResult<IReadOnlyList<RepositoryIssue>>.Found { Value: var recent })
        {
            return Fail(closed);
        }

        return new CodeHostResult<IReadOnlyList<ReadIssue>>.Found(
            [.. opened.Concat(recent).DistinctBy(issue => issue.Number).Select(issue => new ReadIssue(issue, []))]);
    }

    /// <summary>The project's stored issues replaced by <paramref name="issues"/>, in
    /// <paramref name="transaction"/>, each read at <paramref name="now"/>: one no longer listed is
    /// gone.</summary>
    public static async Task Store(NpgsqlTransaction transaction, Guid projectId, Guid userId, IReadOnlyList<ReadIssue> issues, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(issues);
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "DELETE FROM project_issues WHERE project_id = @projectId", new { projectId }, transaction, cancellationToken: cancellationToken));
        foreach (var (issue, waitsFor) in issues)
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO project_issues (project_id, user_id, number, title, web_url, open, closed_at, parent_number, sub_issues,
                                            labels, assignees, waits_for, read_at)
                VALUES (@projectId, @userId, @number, @title, @webUrl, @open, @closedAt, @parent, @subIssues,
                        @labels, @assignees, @waitsFor, @now)
                """,
                new
                {
                    projectId,
                    userId,
                    number = issue.Number,
                    title = issue.Title,
                    webUrl = issue.Url.ToString(),
                    open = issue.Open,
                    closedAt = issue.ClosedAt,
                    parent = issue.Parent,
                    subIssues = issue.SubIssues,
                    labels = issue.Labels.ToArray(),
                    assignees = issue.Assignees.ToArray(),
                    waitsFor = waitsFor.ToArray(),
                    now,
                },
                transaction,
                cancellationToken: cancellationToken));
        }
    }

    /// <summary>A list that failed, as the read's own failure.</summary>
    private static CodeHostResult<IReadOnlyList<ReadIssue>> Fail<T>(CodeHostResult<T> failure) => failure switch
    {
        CodeHostResult<T>.NotFound => new CodeHostResult<IReadOnlyList<ReadIssue>>.NotFound(),
        CodeHostResult<T>.Unavailable { RetryAt: var retryAt } => new CodeHostResult<IReadOnlyList<ReadIssue>>.Unavailable(retryAt),
        _ => throw new InvalidOperationException("a code host result that is not one of the three"),
    };
}