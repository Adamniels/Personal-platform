using System.Text.Json;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Merging;
using DevFlow.Projects;

using Npgsql;

using PlatformData;

namespace DevFlow.Fixing;

/// <summary>What came of asking for a fix round for a card's or a feature's failed CI.</summary>
public enum CiFixStart
{
    /// <summary>No round: no log of the head was read, or a fix already answered it, or the card
    /// moved meanwhile. The card waits as the merge check said.</summary>
    None,

    /// <summary>The card moved to <c>fixing</c>, its round counted.</summary>
    Started,

    /// <summary>Every round is used, or the project gives none: the card waits for the owner with
    /// <see cref="FixRounds.CiUsedUp"/>, never stopped.</summary>
    UsedUp,

    /// <summary>A feature's fix of the head's CI already ended and changed nothing: the feature waits
    /// for the owner with <see cref="FixRounds.CiUnchanged"/>, and no round starts again at that
    /// head.</summary>
    Unchanged,
}

/// <summary>What came of asking for a feature's fix round for its failed CI, and the
/// <c>ci_failures</c> row the round answers when it <see cref="CiFixStart.Started"/>.</summary>
public sealed record FeatureCiFix(CiFixStart Start, Guid? FailureId = null);

/// <summary>
/// A card whose CI failed for good goes back to its developer: called by the merge check, for a card
/// due for it whose approved head failed CI, once <see cref="CiReruns.Answer"/> has run it again and
/// read the logs, the card gets its next fix round, one of the project's <c>fix_rounds_card</c>,
/// answering the head's <c>ci_failures</c> row, which its fix run records, as a review's round
/// records the review. Only when every check that failed is a GitHub Actions job, at least one job's
/// log was read, and no fix has answered that row yet, so a head whose fix changed nothing is never
/// handed to an agent again. Nothing merges on the agent's word: a fix that changed nothing leaves
/// the card waiting on CI at that head, see <see cref="Jobs.RunStore.JudgeFix"/>. See "Fixing" and
/// "The merge check" in devflow/README.md, and in devflow/docs/devflow-architecture.md for why.
/// </summary>
public static class CiFixes
{
    /// <summary>The app GitHub Actions posts its check runs as, the only one whose logs are
    /// read.</summary>
    public const string ActionsApp = "github-actions";

    /// <summary>Whether every check that failed on the head is a GitHub Actions job: no status failed
    /// and no other app's check did, either of which waits for the owner as before.</summary>
    public static bool OnlyActions(IReadOnlyList<CheckRun> runs, IReadOnlyList<CommitStatus> statuses)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(statuses);
        return !statuses.Any(status => status.State is StatusState.Failure or StatusState.Error)
            && runs.Where(run => run.Status == CheckStatus.Completed && run.Conclusion is not (CheckConclusion.Success or CheckConclusion.Skipped or CheckConclusion.Neutral))
                .All(run => string.Equals(run.App, ActionsApp, StringComparison.Ordinal));
    }

    /// <summary>
    /// The card's next fix round for CI that failed on <paramref name="head"/>, the pull request's,
    /// worded <paramref name="ciFailed"/> by the merge check, as the project's user, only while the
    /// card still waits for the owner due for the check with the same pull request. The rounds are
    /// the project's <c>fix_rounds_card</c> as they are now, as a review's verdict reads them. The
    /// card keeps the CI it waits on, so once a fix that changed nothing has it wait again, CI on
    /// that head is read each minute as for any CI wait.
    /// </summary>
    public static async Task<CiFixStart> Start(UserDb database, Guid userId, Guid projectId, int number, int pullRequest, string head, string ciFailed, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        now = now.AddTicks(-(now.Ticks % 10));
        return await database.InUserTransaction(userId, async transaction =>
        {
            var rounds = await transaction.Connection!.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                """
                SELECT fix_rounds FROM cards
                WHERE project_id = @projectId AND number = @number AND state = 'waiting_for_owner' AND merge_check_due
                  AND pull_request_number = @pullRequest
                FOR UPDATE
                """,
                new { projectId, number, pullRequest },
                transaction,
                cancellationToken: cancellationToken));
            if (rounds is not { } used)
            {
                return CiFixStart.None;
            }

            var failure = await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                """
                SELECT f.id FROM ci_failures f
                WHERE f.project_id = @projectId AND f.head_commit = @head AND f.state = 'read' AND f.jobs <> '[]'
                  AND NOT EXISTS (SELECT 1 FROM runs r WHERE r.project_id = f.project_id AND r.fix_ci_failure_id = f.id)
                """,
                new { projectId, head },
                transaction,
                cancellationToken: cancellationToken));
            if (failure is not { } id || await RunSettings.Read(transaction, projectId, cancellationToken) is not { } settings)
            {
                return CiFixStart.None;
            }

            if (used >= settings.FixRoundsCard)
            {
                return CiFixStart.UsedUp;
            }

            var round = used + 1;
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE cards SET state = 'fixing', reason = @reason, changed_at = @now, merge_check_due = false,
                                 fix_rounds = @round, fix_round = @round, fix_review_id = NULL, fix_recheck_id = NULL,
                                 fix_ci_failure_id = @id, fix_comments = NULL,
                                 fix_ci_wait = @ciFailed
                WHERE project_id = @projectId AND number = @number
                """,
                new { projectId, number, reason = FixRounds.CiFailed(round, settings.FixRoundsCard), now, round, id, head, ciFailed },
                transaction,
                cancellationToken: cancellationToken));
            return CiFixStart.Started;
        }, cancellationToken);
    }

    /// <summary>
    /// Whether a feature whose CI failed for good on <paramref name="head"/>, its pull request's, which
    /// its latest review approves, gets its next fix round, as the project's user: only when the
    /// head's <c>ci_failures</c> row was read with jobs and no run has answered it yet, and while
    /// <paramref name="used"/> of <paramref name="most"/>, the project's <c>fix_rounds_feature</c>,
    /// leave one. A fix of the row that succeeded and left the head where it was is
    /// <see cref="CiFixStart.Unchanged"/>, so the feature keeps saying so on each minute, and a fix of
    /// it that ended otherwise starts nothing again. Nothing is written here: the feature's readiness
    /// moves it, see <see cref="Features.FeatureReadiness"/>.
    /// </summary>
    public static async Task<FeatureCiFix> OfFeature(UserDb database, Guid userId, Guid projectId, string head, int used, int most, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var row = await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<FeatureRow>(new CommandDefinition(
            """
            SELECT f.id AS Id,
                   EXISTS (SELECT 1 FROM runs r WHERE r.project_id = f.project_id AND r.fix_ci_failure_id = f.id) AS Answered,
                   EXISTS (SELECT 1 FROM runs r WHERE r.project_id = f.project_id AND r.fix_ci_failure_id = f.id
                             AND r.kind = 'feature_fix' AND r.result = 'succeeded' AND r.head_commit = r.from_commit) AS Unchanged
            FROM ci_failures f
            WHERE f.project_id = @projectId AND f.head_commit = @head AND f.state = 'read' AND f.jobs <> '[]'
            """,
            new { projectId, head },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return row switch
        {
            null => new FeatureCiFix(CiFixStart.None),
            { Unchanged: true } => new FeatureCiFix(CiFixStart.Unchanged),
            { Answered: true } => new FeatureCiFix(CiFixStart.None),
            _ when used >= most => new FeatureCiFix(CiFixStart.UsedUp),
            _ => new FeatureCiFix(CiFixStart.Started, row.Id),
        };
    }

    private sealed record FeatureRow(Guid Id, bool Answered, bool Unchanged);

    /// <summary>The CI a fix answers, the <c>ci_failures</c> row <paramref name="id"/>, read inside
    /// <paramref name="transaction"/> as the project's user: the head and its jobs as they were
    /// kept, in their order; null when there is no such row read with jobs.</summary>
    public static async Task<Briefs.BriefFailedCi?> Failed(NpgsqlTransaction transaction, Guid projectId, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<(string Head, string Jobs)?>(new CommandDefinition(
            "SELECT head_commit, jobs::text FROM ci_failures WHERE id = @id AND project_id = @projectId AND state = 'read' AND jobs <> '[]'",
            new { id, projectId },
            transaction,
            cancellationToken: cancellationToken));
        return row is { } found ? new Briefs.BriefFailedCi(found.Head, Jobs(found.Jobs)) : null;
    }

    /// <summary>The jobs of a <c>ci_failures</c> row, its <c>jobs</c> as stored, in their
    /// order.</summary>
    public static IReadOnlyList<CiFailureJob> Jobs(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Select(job => new CiFailureJob(
            Text(job, "name"),
            Text(job, "address"),
            job.TryGetProperty("recognised", out var recognised) && recognised.ValueKind == JsonValueKind.True,
            Text(job, "lines")))];
    }

    private static string Text(JsonElement job, string name) =>
        job.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}