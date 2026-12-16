using Dapper;

using DevFlow.CodeHost;
using DevFlow.Features;
using DevFlow.Jobs;
using DevFlow.Watching;

namespace DevFlow.Merging;

/// <summary>
/// A card kept current with its base: one whose head the merge check found behind its base's tip,
/// <see cref="MergeCheck.Behind"/>, has the base brought into its branch as the app, with a
/// <see cref="WritePurpose.Merge"/> key, or a <see cref="WritePurpose.MergeCi"/> key when the base
/// changed its workflows, see <see cref="BringInKeys"/>, as <see cref="FeatureEnds"/> brings the default branch into
/// a feature's: a merge commit, never a rebase and never a force push, asked under the project's
/// lock, which is held while the code host answers, and recorded in <c>merges_made</c> with the
/// card's branch and the head it merged into before the lock is let go. A card waiting for the owner
/// is read again once its base's watch names another tip, so one the setting holds is brought up to
/// date as well. See "The merge check" in devflow/README.md.
/// </summary>
public sealed partial class MergeChecker
{
    /// <summary>
    /// Whether a card waiting for the owner, no longer due, is read again, as SQL over <c>cards</c>:
    /// its base's watch names a tip it was not checked against, <c>base_checked_at</c>, nor one
    /// bringing it in failed at, <c>bring_in_failed_at</c>, its conflict is not an agent's to resolve,
    /// <c>resolving_at</c>, and no job runs on its branch.
    /// </summary>
    private const string BaseMovedSql = $"""
        ({JobStore.BaseTipOf} IS NOT NULL AND cards.resolving_at IS NULL
         AND {JobStore.BaseTipOf} IS DISTINCT FROM cards.base_checked_at
         AND {JobStore.BaseTipOf} IS DISTINCT FROM cards.bring_in_failed_at
         AND NOT EXISTS (SELECT 1 FROM runs u WHERE u.project_id = cards.project_id AND u.card_number = cards.number AND u.finished_at IS NULL))
        """;

    /// <summary>
    /// Records that the card was checked against its base's tip as the check read it, so it is not
    /// read again for it while it waits for the owner; only while it is still waiting with the same
    /// pull request. With <paramref name="read"/>, a check that read what must pass, also the commit
    /// that passed and the CI it waits on, so a card that no longer passes loses its Merge.
    /// </summary>
    private async Task Checked(Guid projectId, Guid userId, DueCard card, CancellationToken cancellationToken, CheckRead? read = null)
    {
        var known = read is { Known: true };
        if (card.BaseTip is null && !known)
        {
            return;
        }

        await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE cards SET base_checked_at = coalesce(@tip, base_checked_at),
                             mergeable_commit = CASE WHEN @known THEN @mergeable ELSE mergeable_commit END,
                             ci_wait_commit = CASE WHEN @known THEN @ciCommit ELSE ci_wait_commit END,
                             ci_wait = CASE WHEN @known THEN @ciWait ELSE ci_wait END
            WHERE project_id = @projectId AND number = @number AND state = 'waiting_for_owner' AND pull_request_number = @pull
            """,
            new { projectId, number = card.Number, pull = card.PullRequest, tip = card.BaseTip, known, mergeable = read?.Mergeable, ciCommit = read?.CiWait?.Commit, ciWait = read?.CiWait?.Reason },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
    }

    /// <summary>
    /// Brings the card's base into its branch, under the project's lock, only while the project is
    /// not stopped or unwatched, the base's watch still names the tip the check compared the head
    /// with and was read lately, and the card still waits for the owner with the same pull request,
    /// its head the one the check read and no job running on its branch. Merged, the card waits for its
    /// recheck, its head now a commit no worker checked, see <see cref="JobStore.Recheckable"/>; nothing to bring in, it holds the tip
    /// already; a conflict is an agent's, in a conflict job for the card; a refusal, or a base that
    /// changed CI without the app's grant, which is not asked, waits for the owner, not tried again
    /// until the base moves;
    /// no answer is tried again on the next minute.
    /// </summary>
    private async Task BringIn(Guid projectId, Guid userId, Repository repository, DueCard card, CancellationToken cancellationToken)
    {
        if (card.HeadCommit is not { } head || card.Base is not { } into || card.BaseTip is not { } tip)
        {
            return;
        }

        await database.InUserTransaction<bool>(userId, async transaction =>
        {
            if (!await BranchWatch.Lock(transaction, projectId, cancellationToken))
            {
                return false;
            }

            var now = Now();
            var hold = WatchStore.Read(await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                $"SELECT {WatchStore.HoldSql} FROM projects p WHERE p.id = @projectId",
                new { projectId, watchedSince = WatchStore.WatchedSince(now) },
                transaction,
                cancellationToken: cancellationToken)));
            if (hold != ProjectHold.None)
            {
                LogBringInHeld(log, projectId, card.Number, hold);
                return false;
            }

            // Read again under the lock: the card still waits with this pull request and this
            // head, nothing runs on its branch, and its branch is the one its build made.
            var branch = await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                $"""
                SELECT b.branch FROM cards
                JOIN LATERAL (SELECT branch FROM runs
                              WHERE runs.project_id = cards.project_id AND runs.card_number = cards.number AND runs.kind = 'build'
                              ORDER BY runs.started_at DESC, runs.id DESC LIMIT 1) b ON true
                WHERE cards.project_id = @projectId AND cards.number = @number AND cards.state = 'waiting_for_owner'
                  AND cards.pull_request_number = @pull AND {JobStore.HeadOf} = @head AND cards.resolving_at IS NULL
                  AND NOT EXISTS (SELECT 1 FROM runs u WHERE u.project_id = cards.project_id AND u.card_number = cards.number AND u.finished_at IS NULL)
                FOR UPDATE OF cards
                """,
                new { projectId, number = card.Number, pull = card.PullRequest, head },
                transaction,
                cancellationToken: cancellationToken));
            if (branch is null)
            {
                return false;
            }

            // The base is still where the check compared the head with, and was read lately.
            if (!await transaction.Connection!.ExecuteScalarAsync<bool>(new CommandDefinition(
                    $"""
                    SELECT EXISTS (SELECT 1 FROM branch_watches w
                                   WHERE w.project_id = @projectId AND w.branch = @into AND w.last_commit = @tip)
                           AND NOT {WatchStore.FeatureUnwatchedSql}
                    """,
                    new { projectId, into, tip, watchedSince = WatchStore.WatchedSince(now) },
                    transaction,
                    cancellationToken: cancellationToken)))
            {
                return false;
            }

            // The key it is asked with, from what the base changed since the card's head parted
            // from it.
            WritePurpose purpose;
            switch (await BringInKeys.For(host, userId, repository, head, tip, into, cancellationToken))
            {
                case BringInKey.Use { Purpose: var use }:
                    purpose = use;
                    break;
                case BringInKey.Waits { Reason: var reason }:
                    await Kept(transaction, projectId, card, tip, failed: true, due: false, reason: reason, now, cancellationToken);
                    LogBringInWaitsForGrant(log, projectId, card.Number, into);
                    return false;
                case BringInKey.NotRead { What: var what }:
                    LogBringInNotNow(log, projectId, card.Number, what);
                    return false;
                default:
                    throw new InvalidOperationException("a bring in key that is not one of the three");
            }

            if (await host.ForWrite(userId, repository, purpose, cancellationToken) is not CodeHostResult<AppWriteToken>.Found { Value: var key })
            {
                LogBringInNotNow(log, projectId, card.Number, "a key to merge with");
                return false;
            }

            switch (await host.BringIn(userId, key, repository, branch, into, FeatureEnds.Message(into, branch), cancellationToken))
            {
                case BringInResult.Merged { Commit: var commit, Parent: var parent }:
                    if (commit is not null)
                    {
                        // With the card's head it merged into, its first parent, as a feature's
                        // bringing in records it.
                        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                            """
                            INSERT INTO merges_made (project_id, user_id, branch, commit, number, parent_commit, merged_at)
                            VALUES (@projectId, @userId, @branch, @commit, NULL, @parent, @now)
                            ON CONFLICT (project_id, commit) DO NOTHING
                            """,
                            new { projectId, userId, branch, commit, parent, now },
                            transaction,
                            cancellationToken: cancellationToken));
                    }

                    // Its head is now the merge, which a worker checks again, a recheck, before
                    // the merge check reads it; that recheck passing makes it due again.
                    await Kept(transaction, projectId, card, tip, failed: false, due: false, reason: MergeCheck.Rechecking(into), now, cancellationToken);
                    LogBroughtIn(log, projectId, card.Number, into);
                    return false;
                case BringInResult.NothingToBringIn:
                    await Kept(transaction, projectId, card, tip, failed: false, due: null, reason: null, now, cancellationToken);
                    return false;
                case BringInResult.Conflict:
                    // An agent resolves it, in a conflict job for the card handed out next, see
                    // JobStore.ClaimConflict; a run that cannot waits for the owner.
                    await Kept(transaction, projectId, card, tip, failed: false, due: false, reason: MergeCheck.Conflicts(into), now, cancellationToken, resolving: true);
                    LogBringInConflict(log, projectId, card.Number, into);
                    return false;
                case BringInResult.Refused { Status: var status }:
                    await Kept(transaction, projectId, card, tip, failed: true, due: false, reason: MergeCheck.BringInRefused(into, status), now, cancellationToken);
                    LogBringInRefused(log, projectId, card.Number, into, status);
                    return false;
                case BringInResult.Unavailable:
                    // Whether it was made is not known: read again on the next minute, which finds
                    // its head moved or nothing to bring in if it was.
                    LogBringInNotNow(log, projectId, card.Number, "bringing its base in");
                    return false;
                default:
                    throw new InvalidOperationException("a bring in result that is not one of the five");
            }
        }, cancellationToken);
    }

    /// <summary>The card checked against <paramref name="tip"/>, or failed at it when
    /// <paramref name="failed"/>, or in conflict with it, an agent's to resolve, when
    /// <paramref name="resolving"/>; due for the check as <paramref name="due"/> says, null leaving it;
    /// and its reason, changed only when one is given, which, as its base was brought in, conflicts
    /// or could not be, also takes its Merge and its CI wait: what passed is no longer its head.</summary>
    private static Task<int> Kept(Npgsql.NpgsqlTransaction transaction, Guid projectId, DueCard card, string tip, bool failed, bool? due, string? reason, DateTimeOffset now, CancellationToken cancellationToken, bool resolving = false) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE cards SET base_checked_at = @tip,
                             bring_in_failed_at = CASE WHEN @failed THEN @tip END,
                             resolving_at = CASE WHEN @resolving THEN @tip END,
                             merge_check_due = coalesce(@due, merge_check_due),
                             reason = coalesce(@reason, reason),
                             mergeable_commit = CASE WHEN @reason IS NOT NULL THEN NULL ELSE mergeable_commit END,
                             ci_wait_commit = CASE WHEN @reason IS NOT NULL THEN NULL ELSE ci_wait_commit END,
                             ci_wait = CASE WHEN @reason IS NOT NULL THEN NULL ELSE ci_wait END,
                             changed_at = CASE WHEN @reason IS NOT NULL AND reason IS DISTINCT FROM @reason THEN @now ELSE changed_at END
            WHERE project_id = @projectId AND number = @number
            """,
            new { projectId, number = card.Number, tip, failed, due, reason, now, resolving },
            transaction,
            cancellationToken: cancellationToken));

    /// <summary>The time, as Postgres keeps it, to the microsecond.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Brought {Base} into the branch of card {Card} of project {Project}")]
    private static partial void LogBroughtIn(ILogger logger, Guid project, int card, string @base);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bringing the base into card {Card} of project {Project} waits: {Hold}")]
    private static partial void LogBringInHeld(ILogger logger, Guid project, int card, ProjectHold hold);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Base} conflicts with the branch of card {Card} of project {Project}")]
    private static partial void LogBringInConflict(ILogger logger, Guid project, int card, string @base);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The code host refused to bring {Base} into card {Card} of project {Project}, with {Status}; it waits for its owner")]
    private static partial void LogBringInRefused(ILogger logger, Guid project, int card, string @base, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Base} changed CI since the branch of card {Card} of project {Project} parted from it, and GitHub has not granted the app Workflows; it waits for its owner")]
    private static partial void LogBringInWaitsForGrant(ILogger logger, Guid project, int card, string @base);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The code host did not answer {What} for card {Card} of project {Project}; it is tried again on a later minute")]
    private static partial void LogBringInNotNow(ILogger logger, Guid project, int card, string what);
}