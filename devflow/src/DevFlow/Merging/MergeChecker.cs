using Dapper;

using DevFlow.CodeHost;
using DevFlow.Decisions;
using DevFlow.Jobs;
using DevFlow.Projects;
using DevFlow.Setup;
using DevFlow.Watching;

using PlatformData;

namespace DevFlow.Merging;

/// <summary>
/// The merge check's caller: for each card of a project that waits for the owner and is due for the
/// check, it reads what <see cref="MergeCheck.Decide"/> decides on, fresh, Dev flow's own records
/// as the project's user and the code host as the app, calls it, and merges through
/// <see cref="AppMerges"/> or records why not. Run right after a review approves a card, through
/// <see cref="MergeRequests"/>, and on each project's minute. Nothing is held while the code host
/// answers the reads; the merge itself is made under the project's lock, which re-reads what
/// could have changed since, and so is bringing a behind card's base into its branch, see
/// MergeChecker.BringIn.cs. A card whose reason may clear by itself stays due and is read again on
/// the next minute; any other is the owner's. CI that failed on a due card's head is first run
/// again once, through <see cref="CiReruns"/>, which answers the wait instead. See "The merge check"
/// and "Failed CI is run again once" in devflow/README.md.
/// </summary>
public sealed partial class MergeChecker(UserDb database, ICodeHost host, AppMerges merges, CiReruns reruns, TimeProvider time, ILogger<MergeChecker> log)
{
    /// <summary>
    /// Checks every card of the project that is due, as the project's user,
    /// <paramref name="userId"/>, one after another. Never throws for what the code host answers or
    /// for one card's failure, which is logged and tried again on the next call; only cancellation
    /// and a database that cannot be reached escape.
    /// </summary>
    public async Task CheckPending(Guid projectId, Guid userId, CancellationToken cancellationToken)
    {
        var (project, due) = await Due(projectId, userId, cancellationToken);
        if (project is null || due.Count == 0)
        {
            return;
        }

        var repository = new Repository(project.Installation, project.RepositoryId, project.Owner, project.Name);
        var hold = WatchStore.Read(project.Hold);
        var setting = project.Setting;
        // Read once for the project's cards, and only when anything is read at all.
        CodeHostResult<IReadOnlyList<Issue>>? labelled = null;
        CodeHostResult<FileAtCommit>? projectFile = null;
        foreach (var card in due)
        {
            try
            {
                // A card read only because it waits on CI that failed, did not report or ran
                // nothing: CI on that head alone, and due again once it has moved.
                if (!card.Due && !card.BaseMoved)
                {
                    if (hold == ProjectHold.None)
                    {
                        await CiAgain(projectId, userId, repository, card, cancellationToken);
                    }

                    continue;
                }

                MergeFacts facts;
                if (hold != ProjectHold.None)
                {
                    // A project that holds merges nothing, so nothing is asked of the code host.
                    facts = Facts(project, card, hold, Unread<PullRequest>(), Unread<IReadOnlyList<CommitStatus>>(), Unread<IReadOnlyList<CheckRun>>(), Unread<IReadOnlyList<Issue>>(), Unread<IReadOnlyList<IssueEdit>>(), Unread<IReadOnlyList<LabelEvent>>(), Unread<IReadOnlyList<SubIssue>>(), Unread<IReadOnlyList<IssueEdit>>(), Unread<IReadOnlyList<LabelEvent>>(), Unread<IReadOnlyList<ChangedFile>>(), Unread<bool>(), Unread<FileAtCommit>());
                }
                else
                {
                    var pull = await host.PullRequest(userId, repository, card.PullRequest, cancellationToken);
                    var head = pull is CodeHostResult<PullRequest>.Found { Value: var found } ? found.HeadCommit : null;
                    var statuses = head is null ? Unread<IReadOnlyList<CommitStatus>>() : await host.Statuses(userId, repository, head, cancellationToken);
                    var checkRuns = head is null ? Unread<IReadOnlyList<CheckRun>>() : await host.CheckRuns(userId, repository, head, cancellationToken);
                    labelled ??= await host.LabelledIssues(userId, repository, project.PickupLabel, cancellationToken);
                    var edits = await host.Edits(userId, repository, card.Number, cancellationToken);
                    var labelEvents = await host.LabelEvents(userId, repository, card.Number, cancellationToken);
                    // A card of a feature is read as its parent lists it, and the parent as a card.
                    var subIssues = card.FeatureNumber is { } feature ? await host.SubIssues(userId, repository, feature, cancellationToken) : Unread<IReadOnlyList<SubIssue>>();
                    var featureEdits = card.FeatureNumber is { } parent ? await host.Edits(userId, repository, parent, cancellationToken) : Unread<IReadOnlyList<IssueEdit>>();
                    var featureLabelEvents = card.FeatureNumber is { } labelledParent ? await host.LabelEvents(userId, repository, labelledParent, cancellationToken) : Unread<IReadOnlyList<LabelEvent>>();
                    // The files are read for every card, whatever the setting: a change under
                    // .github/ always waits for the owner.
                    var files = head is not null ? await host.PullRequestFiles(userId, repository, card.PullRequest, cancellationToken) : Unread<IReadOnlyList<ChangedFile>>();
                    // Whether the head holds its base's tip, as the base's watch named it, which
                    // the merge is held to again under the project's lock; a watch that has named
                    // none has seen the branch not move since it began at its newest, so the
                    // branch's head now is that tip.
                    var tip = card.BaseTip ?? (head is not null && card.Base is { } into
                        && await host.BranchHead(userId, repository, into, cancellationToken) is CodeHostResult<string>.Found { Value: var now } ? now : null);
                    var holdsBase = head is not null && tip is not null ? await host.Holds(userId, repository, head, tip, cancellationToken) : Unread<bool>();
                    // The default branch's, never the card's: which paths the check runs is judged
                    // from what the owner already let land.
                    projectFile ??= await host.DefaultBranchFile(userId, repository, ProjectFile.Path, cancellationToken);
                    facts = Facts(project, card, hold, pull, statuses, checkRuns, labelled, edits, labelEvents, subIssues, featureEdits, featureLabelEvents, files, holdsBase, projectFile);
                }

                var decision = MergeCheck.Decide(facts);

                // What must pass, as this check read it: kept on the card as the commit that passed
                // and the CI it waits on, unless the project holds, when nothing was read.
                var read = hold != ProjectHold.None
                    ? CheckRead.Unknown
                    : new CheckRead(true, MergeCheck.Mergeable(facts), MergeCheck.CiWait(facts) is { Reason: var ciWait } ? (facts.Head!.Commit, ciWait) : null);

                // CI that failed on the head is run again once before the card is the owner's, and
                // CI that passed settles a re-run of it; only for a card due, so a wait that is
                // already the owner's stays his.
                if (card.Due && FailedCi(facts, decision) is { } failed)
                {
                    decision = await reruns.Answer(userId, projectId, repository, facts.Head!.Commit, failed, CiRerunOf.Card(card.Number), cancellationToken);

                    // Failed for good, with its logs read: the card goes back to its developer as a
                    // fix round, or, with none left, waits for the owner saying so. A status or
                    // another app's check that failed has no log Dev flow reads, and waits as before.
                    if (decision is MergeDecision.Wait { TryAgain: false } && read.CiWait is { Reason: var ciFailed }
                        && facts.CheckRuns is CodeHostResult<IReadOnlyList<CheckRun>>.Found { Value: var runs }
                        && facts.Statuses is CodeHostResult<IReadOnlyList<CommitStatus>>.Found { Value: var statuses }
                        && Fixing.CiFixes.OnlyActions(runs, statuses))
                    {
                        switch (await Fixing.CiFixes.Start(database, userId, projectId, card.Number, card.PullRequest, facts.Head!.Commit, ciFailed, time.GetUtcNow(), cancellationToken))
                        {
                            case Fixing.CiFixStart.Started:
                                LogCiFix(log, projectId, card.Number);
                                continue;
                            case Fixing.CiFixStart.UsedUp:
                                decision = new MergeDecision.Wait(Fixing.FixRounds.CiUsedUp(ciFailed), TryAgain: false);
                                break;
                            default:
                                break;
                        }
                    }
                }
                else if (card.Due && read.Mergeable is { } passed)
                {
                    await reruns.Passed(userId, projectId, passed, cancellationToken);
                }

                var behind = decision is MergeDecision.Wait { Reason: var why }
                    && facts.PullRequest is CodeHostResult<PullRequest>.Found { Value: var pullRead }
                    && string.Equals(why, MergeCheck.Behind(pullRead.BaseBranch), StringComparison.Ordinal);
                if (!card.Due)
                {
                    // Waiting for the owner, read again because its base moved: only brought up to
                    // date, never merged and its reason kept, so his wait is his; a read that failed
                    // is read again on the next minute. One waiting on CI that has moved since is
                    // due again instead, and one that no longer passes loses its Merge.
                    if (behind)
                    {
                        await BringIn(projectId, userId, repository, card, cancellationToken);
                    }
                    else if (CiMoved(card, facts))
                    {
                        await DueAgain(userId, projectId, card, cancellationToken);
                    }
                    else if (decision is not MergeDecision.Wait { TryAgain: true })
                    {
                        await Checked(projectId, userId, card, cancellationToken, read);
                    }

                    continue;
                }

                switch (decision)
                {
                    case MergeDecision.Wait { Reason: var reason, TryAgain: var again }:
                        await Record(projectId, userId, card, reason, again, read, cancellationToken);
                        if (behind)
                        {
                            await BringIn(projectId, userId, repository, card, cancellationToken);
                        }
                        else if (!again)
                        {
                            await Checked(projectId, userId, card, cancellationToken);
                        }

                        break;
                    case MergeDecision.Merge { Commit: var commit }:
                        await Checked(projectId, userId, card, cancellationToken, read);
                        await Merge(projectId, userId, card, commit, setting, read, cancellationToken);
                        break;
                    default:
                        throw new InvalidOperationException("a merge decision that is not one of the two");
                }
            }
            catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                LogFailed(log, projectId, card.Number, error);
            }
        }
    }

    /// <summary>Merges the card as the app, while the project's setting is still
    /// <paramref name="setting"/>, the one the check decided on, and records what came of it when it
    /// did not merge.</summary>
    private async Task Merge(Guid projectId, Guid userId, DueCard card, string commit, WaitSetting setting, CheckRead read, CancellationToken cancellationToken)
    {
        var (reason, again) = await merges.MergeCard(userId, projectId, card.Number, card.PullRequest, commit, setting, card.BaseTip, cancellationToken) switch
        {
            AppMergeOutcome.Done { Result: MergeResult.Merged { Commit: var merged } } => Merged(projectId, card, merged),
            AppMergeOutcome.Done { Result: MergeResult.HeadMoved } => (MergeCheck.HeadMoved, true),
            AppMergeOutcome.Done { Result: MergeResult.NotMergeable } => (MergeCheck.NotMergeable, false),
            AppMergeOutcome.Done { Result: MergeResult.Refused } => (MergeCheck.MergeRefused, false),
            AppMergeOutcome.Done { Result: MergeResult.Unavailable } => (MergeCheck.MergeUnanswered, true),
            AppMergeOutcome.ProjectStopped => (MergeCheck.Stopped, false),
            AppMergeOutcome.ProjectUnwatched => (MergeCheck.Unwatched, true),
            AppMergeOutcome.FeatureUnwatched => (MergeCheck.FeatureUnwatched, true),
            AppMergeOutcome.BaseMoved => (MergeCheck.BaseMoved, true),
            AppMergeOutcome.NoKey => (MergeCheck.NoKey, true),
            AppMergeOutcome.CardMoved or AppMergeOutcome.NoSuchProject => ((string?)null, false),
            _ => throw new InvalidOperationException("a merge outcome that is not one of the known"),
        };
        if (reason is not null)
        {
            await Record(projectId, userId, card, reason, again, read, cancellationToken);
        }
    }

    /// <summary>A merge made: the card is already done, in the merge's transaction.</summary>
    private (string?, bool) Merged(Guid projectId, DueCard card, string? commit)
    {
        if (commit is null)
        {
            LogMergedUnrecorded(log, projectId, card.Number, card.PullRequest);
        }
        else
        {
            LogMerged(log, projectId, card.Number, card.PullRequest, commit);
        }

        return (null, false);
    }

    /// <summary>
    /// The card's reason, and whether it stays due, only while it is still due with the same pull
    /// request, so a card that moved on meanwhile is left as it moved; <c>changed_at</c> moves only
    /// when the reason does, so the list keeps its order while CI runs. With what the check read of
    /// what must pass, unless it read nothing: the commit that passed, and the CI a wait that is
    /// not tried again waits on.
    /// </summary>
    private async Task Record(Guid projectId, Guid userId, DueCard card, string reason, bool again, CheckRead read, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        var ci = again ? null : read.CiWait;
        await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE cards SET reason = @reason, merge_check_due = @again,
                             changed_at = CASE WHEN reason IS DISTINCT FROM @reason THEN @now ELSE changed_at END,
                             mergeable_commit = CASE WHEN @known THEN @mergeable ELSE mergeable_commit END,
                             ci_wait_commit = CASE WHEN @known THEN @ciCommit ELSE ci_wait_commit END,
                             ci_wait = CASE WHEN @known THEN @ciWait ELSE ci_wait END
            WHERE project_id = @projectId AND number = @number AND state = 'waiting_for_owner' AND merge_check_due
              AND pull_request_number = @pull
            """,
            new { projectId, number = card.Number, pull = card.PullRequest, reason, again, now, known = read.Known, mergeable = read.Mergeable, ciCommit = ci?.Commit, ciWait = ci?.Reason },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        if (!again)
        {
            LogWaits(log, projectId, card.Number, reason);
        }
    }

    /// <summary>
    /// A card read only because it waits on CI that failed, did not report or ran nothing on its
    /// head: CI on that head is read again, and once it runs, has passed or answers otherwise, the
    /// card is due for the whole check again, as when the owner runs it again on GitHub; while
    /// nothing has changed, nothing is written, so its reason and <c>changed_at</c> stay. A read
    /// that failed is tried again on the next minute.
    /// </summary>
    private async Task CiAgain(Guid projectId, Guid userId, Repository repository, DueCard card, CancellationToken cancellationToken)
    {
        if (card.CiWaitCommit is not { } commit || card.CiWait is not { } waited || card.PushedAt is not { } pushed)
        {
            return;
        }

        var statuses = await host.Statuses(userId, repository, commit, cancellationToken);
        var checkRuns = await host.CheckRuns(userId, repository, commit, cancellationToken);
        if (CiMoved(waited, MergeCheck.Ci(checkRuns, statuses, time.GetUtcNow(), Utc(pushed)), statuses, checkRuns))
        {
            await DueAgain(userId, projectId, card, cancellationToken);
        }
    }

    /// <summary>Whether CI on the head a not-due card waits on has moved since, by what the check
    /// just read of it on that head.</summary>
    private static bool CiMoved(DueCard card, MergeFacts facts) =>
        card.CiWaitCommit is { } commit && card.CiWait is { } waited
        && facts.PullRequest is CodeHostResult<PullRequest>.Found { Value: var pull }
        && string.Equals(pull.HeadCommit, commit, StringComparison.Ordinal)
        && facts.Head is { } head
        && CiMoved(waited, MergeCheck.Ci(facts.CheckRuns, facts.Statuses, facts.Now, head.PushedAt), facts.Statuses, facts.CheckRuns);

    /// <summary>Whether CI that answered <paramref name="now"/>, both read, is no longer the wait
    /// <paramref name="waited"/>: it runs, has passed, or answers another wait.</summary>
    private static bool CiMoved(string waited, MergeDecision.Wait? now, CodeHostResult<IReadOnlyList<CommitStatus>> statuses, CodeHostResult<IReadOnlyList<CheckRun>> checkRuns) =>
        statuses is CodeHostResult<IReadOnlyList<CommitStatus>>.Found
        && checkRuns is CodeHostResult<IReadOnlyList<CheckRun>>.Found
        && (now is null || now.TryAgain || !string.Equals(now.Reason, waited, StringComparison.Ordinal));

    /// <summary>The card due for the merge check again, its CI wait let go, only while it still
    /// waits with the same pull request on the same head.</summary>
    private async Task DueAgain(Guid userId, Guid projectId, DueCard card, CancellationToken cancellationToken)
    {
        await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE cards SET merge_check_due = true, ci_wait_commit = NULL, ci_wait = NULL
            WHERE project_id = @projectId AND number = @number AND state = 'waiting_for_owner' AND pull_request_number = @pull
              AND ci_wait_commit = @commit
            """,
            new { projectId, number = card.Number, pull = card.PullRequest, commit = card.CiWaitCommit },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        LogCiMoved(log, projectId, card.Number);
    }

    /// <summary>What a check read of what must pass: whether it read it at all, which it does not
    /// while the project holds; the head everything that must pass held on, null when it did not;
    /// and the head and CI's reason when CI is what the card waits on for good.</summary>
    private sealed record CheckRead(bool Known, string? Mergeable, (string Commit, string Reason)? CiWait)
    {
        public static CheckRead Unknown { get; } = new(false, null, null);
    }

    private MergeFacts Facts(
        ProjectRow project,
        DueCard card,
        ProjectHold hold,
        CodeHostResult<PullRequest> pull,
        CodeHostResult<IReadOnlyList<CommitStatus>> statuses,
        CodeHostResult<IReadOnlyList<CheckRun>> checkRuns,
        CodeHostResult<IReadOnlyList<Issue>> labelled,
        CodeHostResult<IReadOnlyList<IssueEdit>> edits,
        CodeHostResult<IReadOnlyList<LabelEvent>> labelEvents,
        CodeHostResult<IReadOnlyList<SubIssue>> subIssues,
        CodeHostResult<IReadOnlyList<IssueEdit>> featureEdits,
        CodeHostResult<IReadOnlyList<LabelEvent>> featureLabelEvents,
        CodeHostResult<IReadOnlyList<ChangedFile>> files,
        CodeHostResult<bool> holdsBase,
        CodeHostResult<FileAtCommit> projectFile) => new(
        time.GetUtcNow(),
        hold,
        project.WaitsForOwner,
        project.PickupLabel,
        project.HoldLabel,
        TrustedAccounts.Of(project.OwnerLogin, project.TrustedLogins),
        card.Number,
        new CardRecord(card.BodySha256, card.Title, card.NewestEdit),
        card.HeadCommit is { } commit && card.PushedAt is { } pushed && card.Base is { } ran ? new CheckedHead(commit, card.CheckExitCode, Utc(pushed), ran) : null,
        card.Verdict is { } verdict && card.ReviewedCommit is { } reviewed ? new LatestReview(verdict, reviewed) : null,
        pull,
        statuses,
        checkRuns,
        labelled,
        edits,
        labelEvents,
        project.Setting.Conditions,
        card.DecisionForOwner,
        files,
        holdsBase,
        projectFile,
        card.FeatureNumber is { } feature
            ? new FeatureFacts(
                feature,
                card.FeatureUnwatched,
                card.FeatureBodySha256 is { } sha && card.FeatureTitle is { } title ? new CardRecord(sha, title, card.FeatureNewestEdit) : null,
                project.Owner,
                project.Name,
                subIssues,
                featureEdits,
                featureLabelEvents)
            : null,
        card.ReadBodySha256 is { } readSha && card.ReadTitle is { } readTitle ? new CardRecord(readSha, readTitle, null) : null,
        card.CleanMerges);

    /// <summary>The names of what failed in CI on the head when the check's answer is CI's failure,
    /// by <see cref="MergeCheck.Ci"/>, which decides directly after the head holds its base, before
    /// anything that is the owner's; null for any other answer.
    /// </summary>
    private static IReadOnlyList<string>? FailedCi(MergeFacts facts, MergeDecision decision) =>
        decision is MergeDecision.Wait { TryAgain: false } wait
        && facts.Head is { } head
        && facts.CheckRuns is CodeHostResult<IReadOnlyList<CheckRun>>.Found { Value: var runs }
        && facts.Statuses is CodeHostResult<IReadOnlyList<CommitStatus>>.Found { Value: var statuses }
        && MergeCheck.Ci(facts.CheckRuns, facts.Statuses, facts.Now, head.PushedAt) == wait
        && MergeCheck.FailedChecks(runs, statuses) is { Count: > 0 } failed
            ? failed
            : null;

    /// <summary>A read that was not made, which the check takes as one that could not be.</summary>
    private static CodeHostResult<T> Unread<T>() => new CodeHostResult<T>.Unavailable(RetryAt: null);

    private static DateTimeOffset Utc(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));

    /// <summary>The project as the check reads it, with whether it holds, and its cards due for the
    /// check or waiting for the owner with their base moved, see <see cref="BaseMovedSql"/>, each with the record of what was picked and of what its newest reading read, what its
    /// newest build, fix, conflict or recheck that succeeded
    /// left or checked and the base it ran on, the tip of that base, its latest review, the clean
    /// merges Dev flow made on its branch, and for a card of a feature the parent's
    /// number and record and whether the feature's branch was read lately; read in one transaction
    /// as the user. Null for a project the user does not have.</summary>
    private async Task<(ProjectRow? Project, IReadOnlyList<DueCard> Due)> Due(Guid projectId, Guid userId, CancellationToken cancellationToken) =>
        await database.InUserTransaction<(ProjectRow?, IReadOnlyList<DueCard>)>(userId, async transaction =>
        {
            var due = (await transaction.Connection!.QueryAsync<DueCard>(new CommandDefinition(
                $"""
                SELECT cards.number AS Number, cards.pull_request_number AS PullRequest, cards.picked_body_sha256 AS BodySha256,
                       cards.picked_title AS Title, cards.picked_edit AS NewestEdit,
                       h.head_commit AS HeadCommit, h.check_exit_code AS CheckExitCode, h.finished_at AS PushedAt, h.base AS Base,
                       v.verdict AS Verdict, v.reviewed_commit AS ReviewedCommit,
                       f.number AS FeatureNumber, f.picked_body_sha256 AS FeatureBodySha256, f.picked_title AS FeatureTitle,
                       f.picked_edit AS FeatureNewestEdit, NOT {WatchStore.FeatureWatchedSql} AS FeatureUnwatched,
                       EXISTS (SELECT 1 {DecisionStore.MarkedFrom("cards.project_id", "cards.number")}) AS DecisionForOwner,
                       rd.body_sha256 AS ReadBodySha256, rd.title AS ReadTitle, {JobStore.BaseTipOf} AS BaseTip,
                       cards.merge_check_due AS Due, b.branch AS Branch, {BaseMovedSql} AS BaseMoved,
                       cards.ci_wait_commit AS CiWaitCommit, cards.ci_wait AS CiWait
                FROM cards
                LEFT JOIN features f ON f.id = cards.feature_id
                LEFT JOIN LATERAL (SELECT branch FROM runs
                                   WHERE runs.project_id = cards.project_id AND runs.card_number = cards.number AND runs.kind = 'build'
                                   ORDER BY started_at DESC, id DESC LIMIT 1) b ON true
                LEFT JOIN LATERAL (SELECT head_commit, check_exit_code, finished_at, base FROM runs
                                   WHERE runs.project_id = cards.project_id AND runs.card_number = cards.number
                                     AND runs.kind IN ('build', 'fix', 'conflict', 'recheck') AND runs.result = 'succeeded'
                                   ORDER BY started_at DESC, id DESC LIMIT 1) h ON true
                LEFT JOIN LATERAL (SELECT body_sha256, title FROM card_readings
                                   WHERE card_readings.project_id = cards.project_id AND card_readings.card_number = cards.number
                                     AND card_readings.outcome IS NOT NULL
                                   ORDER BY read_at DESC, run_id DESC LIMIT 1) rd ON true
                LEFT JOIN LATERAL (SELECT verdict, reviewed_commit FROM reviews
                                   WHERE reviews.project_id = cards.project_id AND reviews.card_number = cards.number
                                   ORDER BY reviewed_at DESC, run_id DESC LIMIT 1) v ON true
                WHERE cards.project_id = @projectId AND cards.state = 'waiting_for_owner'
                  AND cards.pull_request_number IS NOT NULL AND cards.picked_body_sha256 IS NOT NULL
                  AND (cards.merge_check_due OR {BaseMovedSql} OR cards.ci_wait_commit IS NOT NULL)
                ORDER BY cards.number
                """,
                new { projectId, watchedSince = WatchStore.WatchedSince(time.GetUtcNow()) },
                transaction,
                cancellationToken: cancellationToken))).ToList();
            if (due.Count == 0)
            {
                return (null, []);
            }

            // The merges Dev flow made bringing each card's base into its branch, the build's, which a
            // review of the commit before them carries over; a conflict's resolution is an agent's
            // push, never among them.
            var merges = (await transaction.Connection!.QueryAsync<(string Branch, string Commit, string Parent)>(new CommandDefinition(
                """
                SELECT branch, commit, parent_commit FROM merges_made
                WHERE project_id = @projectId AND branch = ANY (@branches) AND number IS NULL AND parent_commit IS NOT NULL
                """,
                new { projectId, branches = due.Select(card => card.Branch).OfType<string>().Distinct(StringComparer.Ordinal).ToArray() },
                transaction,
                cancellationToken: cancellationToken))).ToList();
            foreach (var card in due)
            {
                card.CleanMerges = merges.Where(merge => string.Equals(merge.Branch, card.Branch, StringComparison.Ordinal))
                    .ToDictionary(merge => merge.Commit, merge => merge.Parent, StringComparer.Ordinal);
            }

            var project = await transaction.Connection!.QuerySingleOrDefaultAsync<ProjectRow>(new CommandDefinition(
                $"""
                SELECT p.installation_id AS Installation, p.repository_id AS RepositoryId, p.owner AS Owner, p.name AS Name,
                       a.login AS OwnerLogin, s.pickup_label AS PickupLabel, s.hold_label AS HoldLabel,
                       s.waits_for_owner AS WaitsForOwner, s.trusted_logins AS TrustedLogins, {WatchStore.HoldSql} AS Hold,
                       s.review_label AS ReviewLabel, s.wait_when_marked AS WaitWhenMarked, s.wait_when_paths AS WaitWhenPaths,
                       s.wait_when_decision AS WaitWhenDecision, s.wait_paths AS WaitPaths
                FROM projects p
                JOIN project_settings s ON s.project_id = p.id
                LEFT JOIN github_accounts a ON a.user_id = p.user_id
                WHERE p.id = @projectId
                """,
                new { projectId, watchedSince = time.GetUtcNow() - BranchWatch.UnwatchedAfter },
                transaction,
                cancellationToken: cancellationToken));
            return (project, due);
        }, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "Merged pull request {Pull} of card {Card} of project {Project} as the app, merge commit {Commit}")]
    private static partial void LogMerged(ILogger logger, Guid project, int card, int pull, string commit);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Merged pull request {Pull} of card {Card} of project {Project} as the app, and the code host named no merge commit; the watch stops the project when it finds the merge")]
    private static partial void LogMergedUnrecorded(ILogger logger, Guid project, int card, int pull);

    [LoggerMessage(Level = LogLevel.Information, Message = "Card {Card} of project {Project} is not merged and waits for its owner: {Reason}")]
    private static partial void LogWaits(ILogger logger, Guid project, int card, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "CI failed for good on card {Card} of project {Project}; it goes back to its developer as a fix round")]
    private static partial void LogCiFix(ILogger logger, Guid project, int card);

    [LoggerMessage(Level = LogLevel.Information, Message = "CI moved on the head card {Card} of project {Project} waits on; it is due for the merge check again")]
    private static partial void LogCiMoved(ILogger logger, Guid project, int card);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The merge check of card {Card} of project {Project} failed; it is tried again on a later minute")]
    private static partial void LogFailed(ILogger logger, Guid project, int card, Exception failed);

    /// <summary>The project as the check reads it, set by property, since Dapper maps an array
    /// column only to a property.</summary>
    private sealed class ProjectRow
    {
        public long Installation { get; init; }

        public long RepositoryId { get; init; }

        public string Owner { get; init; } = "";

        public string Name { get; init; } = "";

        public string? OwnerLogin { get; init; }

        public string PickupLabel { get; init; } = "";

        public string HoldLabel { get; init; } = "";

        public string WaitsForOwner { get; init; } = "";

        public string[] TrustedLogins { get; init; } = [];

        public string? Hold { get; init; }

        public string ReviewLabel { get; init; } = "";

        public bool WaitWhenMarked { get; init; }

        public bool WaitWhenPaths { get; init; }

        public bool WaitWhenDecision { get; init; }

        public string[] WaitPaths { get; init; } = [];

        /// <summary>The setting as the check decides on it, and as the merge reads it again.</summary>
        public WaitSetting Setting => new(WaitsForOwner, new WaitConditions(WaitWhenMarked, WaitWhenPaths, WaitWhenDecision, ReviewLabel, WaitPaths));
    }

    /// <summary>A card due for the check, set by property, as Dapper reads <c>bytea</c>.</summary>
    private sealed class DueCard
    {
        public int Number { get; init; }

        public int PullRequest { get; init; }

        public byte[] BodySha256 { get; init; } = [];

        public string Title { get; init; } = "";

        public string? NewestEdit { get; init; }

        public string? HeadCommit { get; init; }

        public int? CheckExitCode { get; init; }

        public DateTime? PushedAt { get; init; }

        public string? Verdict { get; init; }

        public string? ReviewedCommit { get; init; }

        public string? Base { get; init; }

        public int? FeatureNumber { get; init; }

        public byte[]? FeatureBodySha256 { get; init; }

        public string? FeatureTitle { get; init; }

        public string? FeatureNewestEdit { get; init; }

        public bool FeatureUnwatched { get; init; }

        public bool DecisionForOwner { get; init; }

        /// <summary>What the card's newest reading read of it, null for a card with no reading.</summary>
        public byte[]? ReadBodySha256 { get; init; }

        public string? ReadTitle { get; init; }

        /// <summary>The tip of its base, as the base's watch last named it; null before it named
        /// one, which the merge is held to as null.</summary>
        public string? BaseTip { get; init; }

        /// <summary>Whether it is due for the check; otherwise it waits for the owner and is read
        /// only because its base moved, see <see cref="BaseMovedSql"/>.</summary>
        public bool Due { get; init; }

        /// <summary>Its branch, its newest build's, null before one ran.</summary>
        public string? Branch { get; init; }

        /// <summary>Whether its base's watch names a tip it was not checked against, see
        /// <see cref="BaseMovedSql"/>.</summary>
        public bool BaseMoved { get; init; }

        /// <summary>The head it waits on because CI failed, did not report or ran nothing there,
        /// and that reason, as <see cref="MergeCheck.Ci"/> answered it; null otherwise.</summary>
        public string? CiWaitCommit { get; init; }

        public string? CiWait { get; init; }

        /// <summary>The merges Dev flow made bringing its base into <see cref="Branch"/> cleanly, by
        /// merge commit with the commit each merged into, set once the cards are read.</summary>
        public IReadOnlyDictionary<string, string> CleanMerges { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}