using System.Text.Json;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Jobs;
using DevFlow.Protocol;
using DevFlow.Reviews;

using PlatformData;

namespace DevFlow.Cards;

/// <summary>A card's pull request, as the card's page links it.</summary>
/// <param name="Number">Its number.</param>
/// <param name="Url">Where it is on the code host.</param>
public sealed record CardPullRequest(int Number, string Url);

/// <summary>The check a run's worker ran, and the last lines of what it printed.</summary>
/// <param name="ExitCode">How it exited; null only for a check on the card's own recipe that never
/// ran, its trial's image not built or its trial lost, which <see cref="Trial"/> says.</param>
/// <param name="Output">Its last lines; for a trial that never ran it, what the trial stored, its
/// image's build output or why it was lost.</param>
/// <param name="Failures">The lines of its whole output that show what failed, which the page shows
/// above the last lines: empty when nothing in it was recognised as a failure, null for a check that
/// passed and one from before they were kept. See <see cref="Protocol.CheckFailures"/>.</param>
/// <param name="OwnRecipe">Whether a trial ran it, on a worker built from the recipe of the run's
/// head, because the card's change touches <c>.devflow/</c>, rather than the worker that ran the
/// run: "Checked on its own recipe", see <see cref="Trials.CardTrials"/>.</param>
/// <param name="Trial">The trial that ran it on the card's own recipe, once it ended; null for a
/// check the run's own worker ran.</param>
public sealed record RunCheck(int? ExitCode, string Output, bool OwnRecipe, string? Failures, RunTrial? Trial);

/// <summary>The trial that ran a card's check on a worker built from the card's own recipe, once it
/// ended; its exit code and last lines are the check's. See "Trying a recipe" in
/// devflow/README.md.</summary>
/// <param name="RunId">Its own run, of kind <c>trial</c>, whose whole log is read through
/// <c>GET /devflow/api/projects/{id}/runs/{run}/log</c>; null when no worker was ever handed its
/// check, its image not built or its worker never taking it.</param>
/// <param name="State">How it ended: <c>passed</c>, <c>failed</c> or <c>lost</c>.</param>
/// <param name="HasLog">Whether its run has lines of its log.</param>
public sealed record RunTrial(Guid? RunId, string State, bool HasLog);

/// <summary>One run of a card, or of a feature, as its page shows it. Every text from a worker or an
/// agent is shown as text.</summary>
/// <param name="Kind"><c>build</c>, <c>review</c>, <c>fix</c> or <c>read</c>, or for a feature
/// <c>conflict</c>, <c>feature_review</c>, <c>feature_fix</c> or <c>read</c>.</param>
/// <param name="Worker">The name the worker said hello with, its container's hostname.</param>
/// <param name="StartedAt">When it was handed out.</param>
/// <param name="FinishedAt">When its result came back or it was found lost, null while it
/// runs.</param>
/// <param name="DurationMs">How long the job took, as its worker measured it, null without a
/// result.</param>
/// <param name="Result">How it ended, as the run records it, null while it runs.</param>
/// <param name="Reason">Why it ended so, null on a success.</param>
/// <param name="InCard">For a failure, whether it lay in the card, so the card has to change, or
/// outside it, so another try may succeed; null for a run that succeeded or still runs.</param>
/// <param name="AuthMethod">How Claude Code was logged in, as it said, null when it did not
/// run.</param>
/// <param name="Tokens">Its tokens by the one definition, <see cref="Usage.Tokens"/>, null when
/// Claude gave none of their figures.</param>
/// <param name="CacheReads">Its cache reads, shown beside the tokens and never in them, null when
/// Claude gave none.</param>
/// <param name="Check">The check, null when it did not run.</param>
/// <param name="HeadCommit">The commit the run left on the branch, null when it left none.</param>
/// <param name="StderrTail">For a run that failed, the last <see cref="CardStory.StderrLines"/> lines of
/// what its worker sent of Claude Code's stderr, stored scrubbed and shown as text; empty when it sent
/// none, and null for a run that succeeded or still runs.</param>
/// <param name="HasLog">Whether it has lines of its log, read through
/// <c>GET /devflow/api/projects/{id}/runs/{run}/log</c>.</param>
/// <param name="LogPruned">Whether it had a log that was deleted once kept its 90 days; false for a
/// run from before logs were kept, which never had one.</param>
public sealed record CardRun(
    Guid Id,
    string Kind,
    string Worker,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    long? DurationMs,
    string? Result,
    string? Reason,
    bool? InCard,
    string? AuthMethod,
    long? Tokens,
    long? CacheReads,
    RunCheck? Check,
    string? HeadCommit,
    string? StderrTail,
    bool HasLog,
    bool LogPruned);

/// <summary>A re-run of failed CI on one of a card's heads, or of a feature's own, as its page
/// shows it beside the runs of that head. See "Failed CI is run again once" in
/// devflow/README.md.</summary>
/// <param name="Commit">The head CI failed on, a full commit id.</param>
/// <param name="Checks">The names of the checks and statuses that had failed, in the order the merge
/// check read them.</param>
/// <param name="Outcome"><c>running</c>, <c>passed</c>, <c>failed</c> or <c>not_run</c>.</param>
/// <param name="RequestedAt">When Dev flow asked for it.</param>
public sealed record CardCiRerun(string Commit, IReadOnlyList<string> Checks, string Outcome, DateTimeOffset RequestedAt);

/// <summary>A review of the card, as its page shows it: the verdict Dev flow kept, for the commit the
/// worker reviewed. Every text of the reviewer's is shown as text.</summary>
/// <param name="RunId">The review run that read it, among the runs.</param>
/// <param name="Commit">The commit the worker reviewed.</param>
/// <param name="Verdict"><c>approve</c> or <c>changes</c>.</param>
/// <param name="Summary">What the reviewer found.</param>
/// <param name="Findings">Each finding, blocking or not, with its file, line, what and why.</param>
/// <param name="ForOwner">The reviewer's view on each decision marked for the owner.</param>
/// <param name="ReviewedAt">When it was recorded.</param>
/// <param name="Posted">Whether its copy is on the pull request yet.</param>
/// <param name="Current">Whether it is for the card's head commit, so it counts; a review of an
/// older commit does not.</param>
public sealed record CardReview(
    Guid RunId,
    string Commit,
    string Verdict,
    string Summary,
    IReadOnlyList<ReviewFinding> Findings,
    IReadOnlyList<ReviewOwnerView> ForOwner,
    DateTimeOffset ReviewedAt,
    bool Posted,
    bool Current);

/// <summary>The pictures the worker took of a card's head commit, as its page and its item on
/// "Needs you" show them, read through
/// <c>GET /devflow/api/projects/{id}/cards/{number}/screenshots/{name}</c>.</summary>
/// <param name="Commit">The head commit they are of, the newest build's or fix's that succeeded.</param>
/// <param name="Groups">Paired desktop and phone, by page, in the report's order; empty when none
/// were taken.</param>
/// <param name="Note">What the worker said instead or as well, shown as text; null when every page
/// was taken.</param>
public sealed record CardScreenshots(string Commit, IReadOnlyList<ScreenshotGroup> Groups, string? Note)
{
    /// <summary>The pictures of a build's run as it keeps them, or null when it tried none or left
    /// no commit.</summary>
    internal static CardScreenshots? Of(string? commit, string? names, string? note) =>
        commit is null || JobStore.Pictures(names, note) is not { } pictures
            ? null
            : new CardScreenshots(commit, Screenshots.Group(pictures.Names ?? []), pictures.Note);
}

/// <summary>Where a card's pictures are read from: its project's repository, the folder of its head
/// commit on <c>pr-screenshots</c>, and the names the run that left it listed, the only ones that may be
/// read.</summary>
public sealed record CardScreenshotSource(Repository Repository, string Folder, IReadOnlyList<string> Names);

/// <summary>One fix of the card, as its page shows it: what sent the card back, the fix run with
/// its replies and the commit it left, and the review after it. A fix that failed outside the card
/// is tried again in the same round, so a round may show more than once. Every text is shown as
/// text.</summary>
/// <param name="RunId">The fix run, among the runs.</param>
/// <param name="Round">The fix round, 1 to the project's fix rounds, or null when the owner's comment started it.</param>
/// <param name="ReviewRunId">The review it answered, among the reviews: the one whose changes
/// started its round, or the card's latest when the owner's comment did; null when there was
/// none.</param>
/// <param name="Comments">The owner's comments it answered, each exactly as he wrote it.</param>
/// <param name="Result">How the fix ended, null while it runs.</param>
/// <param name="Replies">Its answer to each finding and comment, from its report, each beside what
/// its label names; empty without one in its form.</param>
/// <param name="FixedCommit">The commit it left on the branch, null when it left none.</param>
/// <param name="ReviewAfterRunId">The newest review of that commit, among the reviews, null before
/// one.</param>
public sealed record CardRound(
    Guid RunId,
    int? Round,
    Guid? ReviewRunId,
    IReadOnlyList<string> Comments,
    string? Result,
    IReadOnlyList<CardReply> Replies,
    string? FixedCommit,
    Guid? ReviewAfterRunId);

/// <summary>
/// A fix's reply as a round on a page shows it: the label it names, what that label is, and the
/// answer. The label is resolved by <see cref="Fixing.FindingLabels"/> against the review and the
/// comments the fix answered, as its brief and the check of its replies resolved it. Every text is
/// shown as text. See "Fixing" in devflow/README.md.
/// </summary>
/// <param name="To">The label it names, <c>B1</c>, <c>N1</c> or <c>C1</c> and so on; null on a reply
/// stored before replies named labels.</param>
/// <param name="About">What it answers: the finding's <c>what</c> or the owner's comment for its
/// label, or an old reply's own words for its finding; null when its label names nothing the fix
/// answered.</param>
/// <param name="Answer">What was changed, or why not.</param>
public sealed record CardReply(string? To, string? About, string Answer);

/// <summary>What <c>GET /devflow/api/projects/{id}/cards/{number}</c> answers: a card's whole story
/// so far.</summary>
/// <param name="Repository">The project's repository as <c>owner/name</c>, which the page's header
/// names.</param>
/// <param name="Title">The issue's title as last read.</param>
/// <param name="WebUrl">Where the issue is on the code host.</param>
/// <param name="State">The card's state, as the cards list says it.</param>
/// <param name="Reason">Why it is there, null when there is nothing to say.</param>
/// <param name="PullRequest">Its pull request, null before one was opened.</param>
/// <param name="Runs">Every run, newest first.</param>
/// <param name="Report">The latest report in its form, a build's or a fix's, null when no run
/// has handed one back.</param>
/// <param name="Reviews">Every review, newest first.</param>
/// <param name="Rounds">Every fix, newest first.</param>
/// <param name="Screenshots">The pictures of its head commit, null when the newest build or fix
/// that succeeded tried none.</param>
/// <param name="Merge">The merge Dev flow made of its pull request as the app, null when it made
/// none, the owner's own merge among them.</param>
/// <param name="Feature">The feature it is a card of, whose page links back to it; null for a card
/// on its own.</param>
/// <param name="MostRounds">The fix rounds the project gives a card, as its settings are now, which
/// the page counts each round against.</param>
/// <param name="Reading">What the card was read as before it was built, its newest reading; null
/// before one came back.</param>
/// <param name="EarlierReadings">The readings before its newest, newest first, each with the
/// questions it asked and the answers given; kept as history once a card is read again, and never
/// carried into its brief.</param>
/// <param name="CiReruns">Each re-run of failed CI on one of its heads, oldest first; empty when
/// there was none.</param>
/// <param name="CiFailures">Why CI failed for good on each of its heads whose failed jobs' logs
/// Dev flow read, oldest first; empty when there was none.</param>
/// <param name="OwnerDecisions">The decisions for the owner of every report of its builds and fixes
/// that succeeded, once each by what was chosen, in the order they first appeared, as its feature's
/// page shows them, see <see cref="Decisions.DecisionStore.OfCards"/>; its <paramref name="Report"/>
/// shows the latest report's others.</param>
/// <param name="RunNow">What its page says of "Run now anyway", see "Schedules" under "Jobs" in
/// devflow/README.md; null only for a card that is gone.</param>
/// <param name="ReportRunId">The run whose report <paramref name="Report"/> is, which names each of
/// its decisions with its place in it; null with no report.</param>
public sealed record CardStoryView(
    int Number,
    string Repository,
    string Title,
    string WebUrl,
    string State,
    string? Reason,
    CardPullRequest? PullRequest,
    IReadOnlyList<CardRun> Runs,
    Report? Report,
    IReadOnlyList<CardReview> Reviews,
    IReadOnlyList<CardRound> Rounds,
    CardScreenshots? Screenshots,
    CardMerge? Merge,
    CardFeature? Feature,
    int MostRounds,
    Readings.CardReadingView? Reading,
    IReadOnlyList<Readings.CardReadingView> EarlierReadings,
    IReadOnlyList<CardCiRerun> CiReruns,
    IReadOnlyList<CardCiFailure> CiFailures,
    IReadOnlyList<Features.FeatureDecision> OwnerDecisions,
    Jobs.RunNowState? RunNow = null,
    Guid? ReportRunId = null);

/// <summary>The feature a card is a card of, by its parent's number and title as last read.</summary>
public sealed record CardFeature(int Number, string Title);

/// <summary>A merge Dev flow made of a card's pull request, as the app, by the merge check.</summary>
/// <param name="Commit">The merge commit, as the code host answered it and Dev flow recorded it.</param>
/// <param name="Approved">The commit merged, the card's head, which the reviewer approved.</param>
/// <param name="Base">The branch it merged into.</param>
/// <param name="MergedAt">When it merged.</param>
public sealed record CardMerge(string Commit, string Approved, string Base, DateTimeOffset MergedAt);

/// <summary>
/// A card's story, read from what Dev flow stored and never from the code host, its rounds among
/// it, through the door
/// as the user, so another user's card is not found. See "A card's page" in devflow/README.md.
/// </summary>
public static class CardStory
{
    /// <summary>The results of a run that failed in the card, which has to change for another
    /// try to succeed.</summary>
    private static readonly string[] InCard = ["failed_in_card", "report_invalid", "stopped", "check_failed"];

    /// <summary>The results of a run that failed outside the card, which another try may get
    /// past.</summary>
    private static readonly string[] OutsideCard = ["failed_outside_card", "lost"];

    /// <summary>The most lines of a failed run's stderr its page shows, the last ones of the
    /// <see cref="Jobs.RunStore.MostLines"/> the run keeps.</summary>
    public const int StderrLines = 50;

    /// <summary>The user's card with the number in their project, with what its page says of "Run
    /// now anyway" at <paramref name="now"/>, or null when they have no such project or
    /// card.</summary>
    public static async Task<CardStoryView?> Of(UserDb database, Guid userId, Guid projectId, int number, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction<CardStoryView?>(userId, async transaction =>
        {
            var card = await transaction.Connection!.QuerySingleOrDefaultAsync<CardRow>(new CommandDefinition(
                $"""
                SELECT cards.number AS Number, cards.title AS Title, cards.web_url AS WebUrl, cards.state AS State,
                       {CardStore.ShownReason} AS Reason, cards.pull_request_number AS PullRequestNumber,
                       cards.pull_request_url AS PullRequestUrl, f.number AS FeatureNumber, f.title AS FeatureTitle,
                       p.owner || '/' || p.name AS Repository, cards.mergeable_commit AS MergeableCommit
                FROM cards JOIN projects p ON p.id = cards.project_id
                LEFT JOIN features f ON f.project_id = cards.project_id AND f.id = cards.feature_id
                WHERE cards.project_id = @projectId AND cards.number = @number
                """,
                new { projectId, number },
                transaction,
                cancellationToken: cancellationToken));
            if (card is null)
            {
                return null;
            }

            var runs = (await transaction.Connection!.QueryAsync<RunRow>(new CommandDefinition(
                $"{SelectRuns} WHERE r.project_id = @projectId AND {RunsOfCard} ORDER BY r.started_at DESC, r.id DESC",
                new { projectId, number },
                transaction,
                cancellationToken: cancellationToken))).ToList();

            // The head is the commit the newest build or fix that succeeded left, as a card's current
            // review reads it; the runs are newest first. Its pictures are that run's.
            var built = runs.FirstOrDefault(run => run is { Kind: Job.Build or Job.Fix, Result: "succeeded" });
            var head = built?.HeadCommit;
            var reviews = await ReviewStore.OfCard(transaction, projectId, number, cancellationToken);
            var merge = card.PullRequestNumber is { } merged && head is not null
                ? await transaction.Connection!.QuerySingleOrDefaultAsync<MergeRow>(new CommandDefinition(
                    """
                    SELECT m.commit AS Commit, m.merged_at AS MergedAt,
                           (SELECT base FROM runs WHERE runs.project_id = m.project_id AND runs.card_number = @number
                            AND runs.kind = 'build' ORDER BY started_at DESC, id DESC LIMIT 1) AS Base
                    FROM merges_made m WHERE m.project_id = @projectId AND m.number = @merged
                    ORDER BY m.merged_at DESC LIMIT 1
                    """,
                    new { projectId, number, merged },
                    transaction,
                    cancellationToken: cancellationToken))
                : null;
            var readings = await Readings.ReadingStore.All(transaction, projectId, number, cancellationToken);
            // The latest report, the newest build's or fix's, as a feature's page reads its decisions.
            var reported = runs.Where(run => run.Kind is Job.Build or Job.Fix)
                .Select(run => (Run: run, Report: Read(run.Report)))
                .FirstOrDefault(each => each.Report is not null);
            return new CardStoryView(
                card.Number,
                card.Repository,
                card.Title,
                card.WebUrl,
                card.State,
                card.Reason,
                card.PullRequestNumber is { } pull && card.PullRequestUrl is { } url ? new CardPullRequest(pull, url) : null,
                [.. runs.Select(Run)],
                reported.Report,
                [.. reviews.Select(review => new CardReview(
                    review.RunId,
                    review.Commit,
                    review.Verdict.Word,
                    review.Verdict.Summary,
                    review.Verdict.Findings,
                    review.Verdict.ForOwner,
                    review.ReviewedAt,
                    review.PostedAt is not null,
                    string.Equals(review.Commit, head, StringComparison.Ordinal)))],
                [.. runs.Where(run => run.Kind == Job.Fix).Select(run => Round(run, reviews))],
                CardScreenshots.Of(head, built?.Screenshots, built?.ScreenshotsNote),
                merge is null || head is null ? null : new CardMerge(merge.Commit, head, merge.Base ?? "", new DateTimeOffset(DateTime.SpecifyKind(merge.MergedAt, DateTimeKind.Utc))),
                card.FeatureNumber is { } feature && card.FeatureTitle is { } featureTitle ? new CardFeature(feature, featureTitle) : null,
                (await Projects.RunSettings.Read(transaction, projectId, cancellationToken))?.FixRoundsCard ?? Projects.RunSettings.Defaults.FixRoundsCard,
                readings.Count == 0 ? null : readings[0],
                [.. readings.Skip(1)],
                await CiReruns(transaction, projectId, Merging.CiRerunOf.Card(number), cancellationToken),
                // The head merging names, as "Needs you" names it, until the card is done.
                await CardCiFailures.Of(transaction, projectId, Merging.CiRerunOf.Card(number), card.State == "done" ? null : card.MergeableCommit ?? head, cancellationToken),
                Features.FeatureStory.Decisions(await Decisions.DecisionStore.OfCards(transaction, projectId, [number], cancellationToken), reviews),
                await Jobs.RunNowStore.StateIn(transaction, projectId, Jobs.RunNowOf.Card, number, now, cancellationToken),
                reported.Report is null ? null : reported.Run.Id);
        }, cancellationToken);
    }

    /// <summary>A card's runs, as SQL over <c>runs r</c> with <c>@number</c>: its own, and each
    /// reading that read it, its feature's among them.</summary>
    private const string RunsOfCard = """
        (r.card_number = @number
         OR r.kind = 'read' AND EXISTS (SELECT 1 FROM card_readings cr WHERE cr.run_id = r.id AND cr.card_number = @number))
        """;

    /// <summary>Each run of a project's run with a worker, as its page shows one, the filter and the
    /// order the caller's.</summary>
    private const string SelectRuns = """
        SELECT r.id AS Id, r.kind AS Kind, w.name AS Worker, r.started_at AS StartedAt, r.finished_at AS FinishedAt,
               r.duration_ms AS DurationMs, r.result AS Result, r.reason AS Reason, r.auth_method AS AuthMethod,
               r.input_tokens AS InputTokens, r.cache_creation_input_tokens AS CacheCreationInputTokens,
               r.output_tokens AS OutputTokens, r.cache_read_input_tokens AS CacheReadInputTokens, r.check_exit_code AS CheckExitCode,
               r.check_output AS CheckOutput, r.check_failures AS CheckFailures, r.head_commit AS HeadCommit, r.report::text AS Report,
               r.fix_round AS FixRound, r.fix_review_id AS FixReviewId, r.owner_comments::text AS OwnerComments,
               r.screenshots::text AS Screenshots, r.screenshots_note AS ScreenshotsNote, r.stderr AS Stderr,
               EXISTS (SELECT 1 FROM run_log_lines l WHERE l.run_id = r.id) AS HasLog, r.log_pruned_at IS NOT NULL AS LogPruned,
               r.recipe_trial_id IS NOT NULL AS OwnRecipe,
               t.state AS TrialState, t.output AS TrialOutput, x.id AS TrialRunId,
               EXISTS (SELECT 1 FROM run_log_lines l WHERE l.run_id = x.id) AS TrialHasLog
        FROM runs r JOIN workers w ON w.project_id = r.project_id AND w.id = r.worker_id
        -- The trial that ran its check on the card's own recipe, once it ended, and the trial's own
        -- run, which exists once a worker was handed its check.
        LEFT JOIN recipe_trials t ON t.project_id = r.project_id AND t.id = r.recipe_trial_id AND t.ended_at IS NOT NULL
        LEFT JOIN runs x ON x.project_id = t.project_id AND x.trial_id = t.id
        """;

    /// <summary>The re-runs of failed CI recorded as <paramref name="of"/>'s, oldest first, read
    /// inside <paramref name="transaction"/>, which runs as the project's user.</summary>
    internal static async Task<IReadOnlyList<CardCiRerun>> CiReruns(Npgsql.NpgsqlTransaction transaction, Guid projectId, Merging.CiRerunOf of, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(of);
        var rows = await transaction.Connection!.QueryAsync<RerunRow>(new CommandDefinition(
            """
            SELECT head_commit AS HeadCommit, checks AS Checks, outcome AS Outcome, requested_at AS RequestedAt
            FROM ci_reruns
            WHERE project_id = @projectId AND (card_number = @card OR feature_number = @feature)
            ORDER BY requested_at, id
            """,
            new { projectId, card = of.CardNumber, feature = of.FeatureNumber },
            transaction,
            cancellationToken: cancellationToken));
        return [.. rows.Select(row => new CardCiRerun(row.HeadCommit, row.Checks, row.Outcome, Utc(row.RequestedAt)))];
    }

    /// <summary>The runs of the project's feature with the number, its own and none of its cards',
    /// newest first, each as a card's page shows one; read inside <paramref name="transaction"/>,
    /// which runs as the project's user.</summary>
    internal static async Task<IReadOnlyList<CardRun>> FeatureRuns(Npgsql.NpgsqlTransaction transaction, Guid projectId, int feature, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var runs = await transaction.Connection!.QueryAsync<RunRow>(new CommandDefinition(
            $"{SelectRuns} WHERE r.project_id = @projectId AND r.feature_number = @feature ORDER BY r.started_at DESC, r.id DESC",
            new { projectId, feature },
            transaction,
            cancellationToken: cancellationToken));
        return [.. runs.Select(Run)];
    }

    /// <summary>
    /// The fix rounds of the project's feature with the number, newest first, each as a card's page
    /// shows a round: what it answered among <paramref name="reviews"/>, the feature's reviews, its
    /// replies, and the newest of those reviews of the commit it left; read inside
    /// <paramref name="transaction"/>, as the project's user.
    /// </summary>
    internal static async Task<IReadOnlyList<CardRound>> FeatureRounds(Npgsql.NpgsqlTransaction transaction, Guid projectId, int feature, IReadOnlyList<KeptReview> reviews, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var runs = await transaction.Connection!.QueryAsync<RunRow>(new CommandDefinition(
            $"{SelectRuns} WHERE r.project_id = @projectId AND r.feature_number = @feature AND r.kind = 'feature_fix' ORDER BY r.started_at DESC, r.id DESC",
            new { projectId, feature },
            transaction,
            cancellationToken: cancellationToken));
        return [.. runs.Select(run => Round(run, reviews))];
    }

    /// <summary>A fix run as a round: what it answered, its replies beside what each names, and the
    /// newest review of the commit it left, recorded after it started.</summary>
    private static CardRound Round(RunRow run, IReadOnlyList<KeptReview> reviews)
    {
        List<string> comments = run.OwnerComments is { } said ? JsonSerializer.Deserialize<List<string>>(said) ?? [] : [];
        var answered = reviews.FirstOrDefault(review => review.RunId == run.FixReviewId);
        var labels = Fixing.FindingLabels.Of(answered?.Verdict.Findings ?? [], comments);
        return new CardRound(
            run.Id,
            run.FixRound,
            run.FixReviewId,
            comments,
            run.Result,
            [.. (Read(run.Report)?.Replies ?? []).Select(reply => Reply(reply, labels))],
            run.HeadCommit,
            run.HeadCommit is { } fixedCommit
                ? reviews.FirstOrDefault(review => review.Commit == fixedCommit && review.ReviewedAt >= Utc(run.StartedAt))?.RunId
                : null);
    }

    /// <summary><paramref name="reply"/> as a page shows it, beside what its label names among
    /// <paramref name="labels"/>; one stored before replies named labels by its own words.</summary>
    private static CardReply Reply(ReportReply reply, Fixing.FindingLabels labels)
    {
        if (reply.StoredFinding is { } words)
        {
            return new CardReply(null, words, reply.Answer);
        }

        var about = labels.Findings.FirstOrDefault(finding => finding.Label == reply.To)?.Finding.What
            ?? labels.Comments.FirstOrDefault(comment => comment.Label == reply.To)?.Text;
        return new CardReply(reply.To, about, reply.Answer);
    }

    /// <summary>What serving one of the user's card's pictures needs: its project's repository, by
    /// the installation and id it was connected with, the folder of the head commit its newest
    /// build or fix that succeeded left, and the names that run listed; null when the user has no such
    /// project or card, or the card has no such build.</summary>
    public static async Task<CardScreenshotSource?> ScreenshotsOf(UserDb database, Guid userId, Guid projectId, int number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var row = await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<SourceRow>(new CommandDefinition(
            """
            SELECT p.installation_id AS Installation, p.repository_id AS RepositoryId, p.owner AS Owner, p.name AS Name,
                   r.head_commit AS HeadCommit, r.screenshots::text AS Screenshots
            FROM cards c
            JOIN projects p ON p.id = c.project_id
            JOIN LATERAL (SELECT * FROM runs WHERE runs.project_id = c.project_id AND runs.card_number = c.number
                          AND runs.kind IN ('build', 'fix') AND runs.result = 'succeeded' ORDER BY started_at DESC, id DESC LIMIT 1) r ON true
            WHERE c.project_id = @projectId AND c.number = @number AND r.head_commit IS NOT NULL
            """,
            new { projectId, number },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return row is null
            ? null
            : new CardScreenshotSource(
                new Repository(row.Installation, row.RepositoryId, row.Owner, row.Name),
                PageShots.Folder(number, row.HeadCommit),
                row.Screenshots is null ? [] : JsonSerializer.Deserialize<List<string>>(row.Screenshots) ?? []);
    }

    private static CardRun Run(RunRow row) => new(
        row.Id,
        row.Kind,
        row.Worker,
        Utc(row.StartedAt),
        row.FinishedAt is { } finished ? Utc(finished) : null,
        row.DurationMs,
        row.Result,
        row.Reason,
        row.Result is { } result && InCard.Contains(result, StringComparer.Ordinal) ? true
        : row.Result is { } outside && OutsideCard.Contains(outside, StringComparer.Ordinal) ? false
        : null,
        row.AuthMethod,
        Usage.Tokens.OrNone(row.InputTokens, row.CacheCreationInputTokens, row.OutputTokens),
        row.CacheReadInputTokens,
        Check(row),
        row.HeadCommit,
        row.Result is null or "succeeded" ? null : LastLines(row.Stderr ?? "", StderrLines),
        row.HasLog,
        row.LogPruned);

    /// <summary>A run's check: the one its worker ran, or the one a trial ran on the card's own
    /// recipe, named with its trial, even when the trial never ran it, its image not built or the
    /// trial lost; null when no check ran.</summary>
    private static RunCheck? Check(RunRow row)
    {
        var trial = row.TrialState is { } state ? new RunTrial(row.TrialRunId, state, row.TrialHasLog) : null;
        if (row.CheckExitCode is null && trial is null)
        {
            return null;
        }

        return new RunCheck(
            row.CheckExitCode,
            row.CheckOutput ?? row.TrialOutput ?? "",
            row.OwnRecipe,
            row.CheckExitCode is 0 ? null : row.CheckFailures,
            trial);
    }

    /// <summary>The last <paramref name="count"/> lines of <paramref name="text"/>, all of it when it
    /// has no more.</summary>
    private static string LastLines(string text, int count)
    {
        var lines = text.Split('\n');
        return lines.Length > count ? string.Join('\n', lines[^count..]) : text;
    }

    /// <summary>A stored report read into its form, or null when there is none or it does not
    /// read, which the run then says.</summary>
    internal static Report? Read(string? stored)
    {
        if (stored is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(stored);
        return Report.TryReadStored(document.RootElement, out var report) ? report : null;
    }

    private static DateTimeOffset Utc(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));

    private sealed record MergeRow(string Commit, DateTime MergedAt, string? Base);

    private sealed record CardRow(
        int Number, string Title, string WebUrl, string State, string? Reason, int? PullRequestNumber, string? PullRequestUrl, int? FeatureNumber, string? FeatureTitle, string Repository, string? MergeableCommit);

    private sealed record RunRow(
        Guid Id,
        string Kind,
        string Worker,
        DateTime StartedAt,
        DateTime? FinishedAt,
        long? DurationMs,
        string? Result,
        string? Reason,
        string? AuthMethod,
        long? InputTokens,
        long? CacheCreationInputTokens,
        long? OutputTokens,
        long? CacheReadInputTokens,
        int? CheckExitCode,
        string? CheckOutput,
        string? CheckFailures,
        string? HeadCommit,
        string? Report,
        int? FixRound,
        Guid? FixReviewId,
        string? OwnerComments,
        string? Screenshots,
        string? ScreenshotsNote,
        string? Stderr,
        bool HasLog,
        bool LogPruned,
        bool OwnRecipe,
        string? TrialState,
        string? TrialOutput,
        Guid? TrialRunId,
        bool TrialHasLog);

    /// <summary>A re-run as stored, set by property, since Dapper maps an array column only to a
    /// property.</summary>
    private sealed class RerunRow
    {
        public string HeadCommit { get; init; } = "";

        public string[] Checks { get; init; } = [];

        public string Outcome { get; init; } = "";

        public DateTime RequestedAt { get; init; }
    }

    private sealed record SourceRow(long Installation, long RepositoryId, string Owner, string Name, string HeadCommit, string? Screenshots);
}