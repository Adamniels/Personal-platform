using System.Text.Json;

using Dapper;

using DevFlow.Cards;
using DevFlow.Decisions;
using DevFlow.Jobs;
using DevFlow.Protocol;
using DevFlow.Reviews;

using Npgsql;

using PlatformData;

namespace DevFlow.Features;

/// <summary>A feature's branch, as its page shows it.</summary>
/// <param name="Name">The branch, which the page's command checks out.</param>
/// <param name="Commit">The commit it was at after the newest change its watch judged, or the one it
/// was made at before any; null for a watch that has recorded neither yet.</param>
public sealed record FeatureBranch(string Name, string? Commit);

/// <summary>Your answer to a decision, kept in Dev flow and never written to the code host.</summary>
/// <param name="Answer"><c>fine</c>, "Fine as it is", <c>sent_back</c>, when the card was sent
/// back from it, or <c>merged</c>, confirmed by merging the feature.</param>
/// <param name="AnsweredAt">When it was first given.</param>
public sealed record DecisionAnswer(string Answer, DateTimeOffset AnsweredAt);

/// <summary>A decision a report of a card's builds and fixes that succeeded marked for the owner,
/// once by what was chosen, as the feature's page shows it. Every text is the agent's or the
/// reviewer's and shown as text.</summary>
/// <param name="RunId">The newest run whose report made it, among the card's runs, which names it
/// to be answered.</param>
/// <param name="Position">Its place among that report's decisions, from 0, the one marked or
/// not.</param>
/// <param name="Question">The decision asked as a question, which heads it; null in a report stored
/// before decisions had one, where what was chosen heads it.</param>
/// <param name="Chosen">What the agent chose.</param>
/// <param name="Alternative">What it chose against.</param>
/// <param name="Why">Why.</param>
/// <param name="ReviewerView">The view on it of the newest review of the commit that run left,
/// matched by what was chosen; null when there is none.</param>
/// <param name="Answer">Your answer, null before one.</param>
public sealed record FeatureDecision(
    Guid RunId,
    int Position,
    string? Question,
    string Chosen,
    string Alternative,
    string Why,
    string? ReviewerView,
    DecisionAnswer? Answer);

/// <summary>The owner's last send back of a card that had landed in its feature's branch.</summary>
/// <param name="Times">How many times it was sent back, from 1.</param>
/// <param name="PullRequest">The pull request it had landed in when it was last sent back.</param>
/// <param name="Comments">His comments that sent it back, each exactly as he wrote it.</param>
public sealed record CardSentBack(int Times, CardPullRequest PullRequest, IReadOnlyList<string> Comments);

/// <summary>One card of a feature, as its page lists it.</summary>
/// <param name="Number">The issue's number.</param>
/// <param name="Title">The issue's title as last read.</param>
/// <param name="WebUrl">Where the issue is on the code host.</param>
/// <param name="State">The card's state, as the cards list says it.</param>
/// <param name="Reason">Why it is there, null when there is nothing to say.</param>
/// <param name="FixRounds">The fix rounds its reviews have started, 0 to 3.</param>
/// <param name="Tokens">Its runs' tokens, every kind, by the one definition,
/// <see cref="Usage.Tokens"/>; 0 before any.</param>
/// <param name="CacheReads">Its runs' cache reads, shown beside the tokens; 0 before any.</param>
/// <param name="Screenshots">The pictures of its head commit, as its own page has them, read
/// through <c>getCardScreenshot</c>; null when its newest build or fix that succeeded tried
/// none.</param>
/// <param name="Decisions">The decisions every report of its builds and fixes that succeeded
/// marked for the owner, once each by what was chosen, in the order they first appeared.</param>
/// <param name="CanSendBack">Whether it can be sent back now: it landed in the feature's branch, and
/// the feature is neither merged nor closed, by <see cref="SendingBack.Sendable"/>.</param>
/// <param name="SentBack">Its last send back, null when it was never sent back.</param>
/// <param name="PullRequest">Its pull request, the one it landed in once it is done, null before it
/// has one.</param>
public sealed record FeatureCard(
    int Number,
    string Title,
    string WebUrl,
    string State,
    string? Reason,
    int FixRounds,
    long Tokens,
    long CacheReads,
    CardScreenshots? Screenshots,
    IReadOnlyList<FeatureDecision> Decisions,
    bool CanSendBack,
    CardSentBack? SentBack,
    CardPullRequest? PullRequest);

/// <summary>One of the owner's own steps that comes after every card of a feature, as its page's way
/// to done names it, see <see cref="FeatureStory.StepsAfter"/>.</summary>
/// <param name="Number">The issue's number.</param>
/// <param name="Title">The issue's title as last read, shown as text.</param>
/// <param name="Done">Whether it is done: its issue is closed.</param>
public sealed record FeatureOwnerStep(int Number, string Title, bool Done);

/// <summary>What <c>GET /devflow/api/projects/{id}/features/{number}</c> answers: a feature's whole
/// story so far.</summary>
/// <param name="Number">Its parent issue's number.</param>
/// <param name="Repository">The project's repository as <c>owner/name</c>, which the page's header
/// names.</param>
/// <param name="Title">The parent's title as last read.</param>
/// <param name="WebUrl">Where the parent is on the code host.</param>
/// <param name="State">The feature's state.</param>
/// <param name="Reason">Why it is there, null when there is nothing to say.</param>
/// <param name="Branch">Its branch, null before it is made.</param>
/// <param name="PullRequest">Its pull request to the default branch, null before it is
/// opened.</param>
/// <param name="Cards">Its cards, in their sub-issue order.</param>
/// <param name="Runs">The feature's own runs, a conflict's resolution among them, newest first, as a
/// card's page shows its runs; none of its cards'.</param>
/// <param name="Tokens">The feature's own runs' tokens by the one definition,
/// <see cref="Usage.Tokens"/>; 0 before any.</param>
/// <param name="CacheReads">Their cache reads, shown beside the tokens; 0 before any.</param>
/// <param name="Reviews">The reviews of the whole feature, newest first, each as a card's page shows
/// one; <c>current</c> is whether it is the newest and covers the feature branch's head, its own
/// commit or one that differs from it only by clean merges of the default branch.</param>
/// <param name="FixRounds">The fix rounds its reviews have started.</param>
/// <param name="Rounds">Each fix of the whole feature, newest first, as a card's page shows a round:
/// the review that started it or the owner's comment, the run, its replies and the review of the
/// commit it left.</param>
/// <param name="Merge">"Merge into &lt;default&gt;" when the feature is offered for merging, by
/// <see cref="FeatureMergeOffers"/>, with the head the merge names; null when it is not.</param>
/// <param name="MostRounds">The fix rounds the project gives a whole feature, as its settings are
/// now, which the page counts its rounds against.</param>
/// <param name="DefaultBranch">The project's default branch, as its watch names it, which the page
/// says the feature merges into; null before the default branch is watched.</param>
/// <param name="StoppedByOwner">Whether the owner stopped one of its own runs, which holds it until
/// he runs it again, see "Stops" in devflow/README.md.</param>
/// <param name="CiReruns">Each re-run of failed CI on its own head, oldest first, none of its
/// cards'; empty when there was none.</param>
/// <param name="CiFailures">Why CI failed for good on each of its own heads whose failed jobs'
/// logs Dev flow read, oldest first, none of its cards'; empty when there was none.</param>
/// <param name="RunNow">What its page says of "Run now anyway", see "Schedules" under "Jobs" in
/// devflow/README.md; set by its page's route, <see cref="FeatureStory.ForPage"/>, and null where the
/// story is read for something else.</param>
/// <param name="OwnerSteps">The owner's own steps that come after every card, see
/// <see cref="FeatureStory.StepsAfter"/>.</param>
/// <param name="Try">What its page shows of trying it, the card "Try it", see "A feature's page" in
/// devflow/README.md; set by its page's route, <see cref="FeatureStory.ForPage"/>, and null where
/// the story is read for something else.</param>
public sealed record FeatureStoryView(
    int Number,
    string Repository,
    string Title,
    string WebUrl,
    string State,
    string? Reason,
    FeatureBranch? Branch,
    CardPullRequest? PullRequest,
    IReadOnlyList<FeatureCard> Cards,
    IReadOnlyList<CardRun> Runs,
    long Tokens,
    long CacheReads,
    IReadOnlyList<CardReview> Reviews,
    int FixRounds,
    IReadOnlyList<CardRound> Rounds,
    FeatureMergeOffer? Merge,
    int MostRounds,
    string? DefaultBranch,
    bool StoppedByOwner,
    IReadOnlyList<CardCiRerun> CiReruns,
    IReadOnlyList<CardCiFailure> CiFailures,
    IReadOnlyList<FeatureOwnerStep> OwnerSteps,
    Jobs.RunNowState? RunNow = null,
    Copies.FeatureTry? Try = null);

/// <summary>
/// A feature's story, read from what Dev flow stored and never from the code host, through the
/// door as the user, so another user's feature is not found. See "A feature's page" in
/// devflow/README.md.
/// </summary>
public static class FeatureStory
{
    /// <summary>The user's feature with the number in their project, or null when they have no
    /// such project or feature.</summary>
    public static async Task<FeatureStoryView?> Of(UserDb database, Guid userId, Guid projectId, int number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction(userId, transaction => Read(transaction, projectId, number, cancellationToken), cancellationToken);
    }

    /// <summary>The user's feature with the number in their project as its page shows it, with what
    /// it says of "Run now anyway" at <paramref name="now"/>, read in one transaction; or null when
    /// they have no such project or feature.</summary>
    public static async Task<FeatureStoryView?> ForPage(UserDb database, Guid userId, Guid projectId, int number, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction(userId, async transaction =>
            await Read(transaction, projectId, number, cancellationToken) is { } story
                ? story with
                {
                    RunNow = await Jobs.RunNowStore.StateIn(transaction, projectId, Jobs.RunNowOf.Feature, number, now, cancellationToken),
                    Try = await Copies.CopyStore.ForFeature(transaction, projectId, number, now, cancellationToken),
                }
                : null, cancellationToken);
    }

    /// <summary>The feature with the number in the project, read inside
    /// <paramref name="transaction"/>, which runs as the project's user, or null when there is no
    /// such feature.</summary>
    public static async Task<FeatureStoryView?> Read(NpgsqlTransaction transaction, Guid projectId, int number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var feature = await transaction.Connection!.QuerySingleOrDefaultAsync<FeatureRow>(new CommandDefinition(
            $"""
            SELECT f.id AS Id, f.number AS Number, f.title AS Title, f.web_url AS WebUrl, f.state AS State, f.reason AS Reason,
                   f.stopped_by_owner_at IS NOT NULL AS StoppedByOwner, CASE WHEN f.state = 'merged' THEN coalesce(f.merged_at, f.changed_at) END AS MergedAt,
                   CASE WHEN f.branch_base_commit IS NULL THEN NULL ELSE f.branch END AS Branch,
                   coalesce(b.last_commit, f.branch_base_commit) AS BranchCommit,
                   f.pull_request_number AS PullRequestNumber, f.pull_request_url AS PullRequestUrl, f.fix_round AS FixRounds,
                   {FeatureMergeOffers.IntoSql} AS MergeInto, {FeatureMergeOffers.HeadSql} AS Head,
                   p.owner || '/' || p.name AS Repository,
                   (SELECT d.branch FROM branch_watches d WHERE d.project_id = f.project_id AND d.feature_id IS NULL) AS DefaultBranch
            FROM features f
            JOIN projects p ON p.id = f.project_id
            LEFT JOIN branch_watches b ON b.project_id = f.project_id AND b.feature_id = f.id
            WHERE f.project_id = @projectId AND f.number = @number
            """,
            new { projectId, number },
            transaction,
            cancellationToken: cancellationToken));
        if (feature is null)
        {
            return null;
        }

        var cards = (await transaction.Connection!.QueryAsync<CardRow>(new CommandDefinition(
            $"""
            SELECT number AS Number, title AS Title, web_url AS WebUrl, state AS State, {CardStore.ShownReason} AS Reason,
                   fix_rounds AS FixRounds, {SendingBack.Sendable} AS CanSendBack, sent_backs AS SentBacks,
                   sent_back_from AS SentBackFrom, sent_back_from_url AS SentBackFromUrl, sent_back_comments::text AS SentBackComments,
                   pull_request_number AS PullRequestNumber, pull_request_url AS PullRequestUrl
            FROM cards WHERE project_id = @projectId AND feature_id = @feature
            ORDER BY position
            """,
            new { projectId, feature = feature.Id },
            transaction,
            cancellationToken: cancellationToken))).ToList();
        var numbers = cards.Select(card => card.Number).ToArray();
        var runs = (await transaction.Connection!.QueryAsync<RunRow>(new CommandDefinition(
            $"""
            SELECT id AS Id, card_number AS CardNumber, kind AS Kind, result AS Result, head_commit AS HeadCommit,
                   report::text AS Report, {Usage.Tokens.Sql("runs")} AS Tokens, {Usage.Tokens.CacheReadsSql("runs")} AS CacheReads,
                   screenshots::text AS Screenshots, screenshots_note AS ScreenshotsNote
            FROM runs WHERE project_id = @projectId AND card_number = ANY (@numbers)
            ORDER BY started_at DESC, id DESC
            """,
            new { projectId, numbers },
            transaction,
            cancellationToken: cancellationToken))).ToLookup(run => run.CardNumber);
        var marked = (await DecisionStore.OfCards(transaction, projectId, numbers, cancellationToken)).ToLookup(decision => decision.CardNumber);

        // Merging the feature confirmed every decision not answered, a decision of an older report
        // shown only since among them, so none of a merged feature is asked again.
        var confirmed = feature.MergedAt is { } mergedAt ? new DecisionAnswer("merged", new DateTimeOffset(DateTime.SpecifyKind(mergedAt, DateTimeKind.Utc))) : null;
        var shown = new List<FeatureCard>(cards.Count);
        foreach (var card in cards)
        {
            var ofCard = runs[card.Number].ToList();
            var built = ofCard.FirstOrDefault(run => run is { Kind: Job.Build or Job.Fix, Result: "succeeded" });
            var reviews = await ReviewStore.OfCard(transaction, projectId, card.Number, cancellationToken);
            shown.Add(new FeatureCard(
                card.Number,
                card.Title,
                card.WebUrl,
                card.State,
                card.Reason,
                card.FixRounds,
                ofCard.Sum(run => run.Tokens),
                ofCard.Sum(run => run.CacheReads),
                CardScreenshots.Of(built?.HeadCommit, built?.Screenshots, built?.ScreenshotsNote),
                Decisions(marked[card.Number], reviews, confirmed),
                card.CanSendBack,
                card is { SentBacks: > 0, SentBackFrom: { } from, SentBackFromUrl: { } fromUrl }
                    ? new CardSentBack(card.SentBacks, new CardPullRequest(from, fromUrl), JsonSerializer.Deserialize<List<string>>(card.SentBackComments ?? "[]") ?? [])
                    : null,
                card.PullRequestNumber is { } cardPull && card.PullRequestUrl is { } cardUrl ? new CardPullRequest(cardPull, cardUrl) : null));
        }

        var own = await CardStory.FeatureRuns(transaction, projectId, feature.Number, cancellationToken);
        var featureReviews = await FeatureReviewStore.OfFeature(transaction, projectId, feature.Number, cancellationToken);
        var covering = feature.BranchCommit is { } head && featureReviews.Count > 0
            ? FeatureReady.Covering(new ReadyFacts(head, null, new ReviewOfFeature(featureReviews[0].Commit, featureReviews[0].Verdict.Word), await CleanMerges(transaction, projectId, feature.Branch, cancellationToken)))
            : null;
        return new FeatureStoryView(
            feature.Number,
            feature.Repository,
            feature.Title,
            feature.WebUrl,
            feature.State,
            feature.Reason,
            feature.Branch is { } branch ? new FeatureBranch(branch, feature.BranchCommit) : null,
            feature.PullRequestNumber is { } pull && feature.PullRequestUrl is { } url ? new CardPullRequest(pull, url) : null,
            shown,
            own,
            own.Sum(run => run.Tokens ?? 0),
            own.Sum(run => run.CacheReads ?? 0),
            [.. featureReviews.Select((review, at) => new CardReview(
                review.RunId,
                review.Commit,
                review.Verdict.Word,
                review.Verdict.Summary,
                review.Verdict.Findings,
                review.Verdict.ForOwner,
                review.ReviewedAt,
                review.PostedAt is not null,
                at == 0 && covering is not null))],
            feature.FixRounds,
            await CardStory.FeatureRounds(
                transaction,
                projectId,
                feature.Number,
                [.. featureReviews.Select(review => new KeptReview(review.RunId, review.Commit, review.Verdict, review.ReviewedAt, review.PostedAt))],
                cancellationToken),
            FeatureMergeOffers.Of(feature.MergeInto, feature.Head),
            (await Projects.RunSettings.Read(transaction, projectId, cancellationToken))?.FixRoundsFeature ?? Projects.RunSettings.Defaults.FixRoundsFeature,
            feature.DefaultBranch,
            feature.StoppedByOwner,
            await CardStory.CiReruns(transaction, projectId, Merging.CiRerunOf.Feature(feature.Number), cancellationToken),
            await CardCiFailures.Of(transaction, projectId, Merging.CiRerunOf.Feature(feature.Number), feature.State is "merged" or "closed" ? null : feature.BranchCommit, cancellationToken),
            await StepsAfter(transaction, projectId, feature.Id, feature.Number, cards, cancellationToken));
    }

    /// <summary>
    /// The owner's own steps that come after every card of the feature: each card in
    /// <c>owner_step</c> with no card after it in the feature's order but another of his steps or an
    /// ignored one, in that order; then, once the feature is merged, each issue under it carrying the
    /// project's owner step label: open, by its number, and before them those closed since, done, by
    /// when they were closed. Once the parent is closed by the merge an open step keeps its card,
    /// see <see cref="CardStore.Store"/>, but a done one is no card any more, since a closed card
    /// that never started is left out, so its place
    /// in the order is not kept; one closed before the merge was one between the cards, since a step
    /// after every card can be done only once the feature is merged, see
    /// <see cref="Boards.OwnerSteps"/>.
    /// </summary>
    private static async Task<IReadOnlyList<FeatureOwnerStep>> StepsAfter(
        NpgsqlTransaction transaction, Guid projectId, Guid featureId, int number, IReadOnlyList<CardRow> cards, CancellationToken cancellationToken)
    {
        var open = new List<FeatureOwnerStep>();
        foreach (var card in Enumerable.Reverse(cards))
        {
            if (card.State == CardStore.OwnerStep)
            {
                open.Insert(0, new FeatureOwnerStep(card.Number, card.Title, false));
            }
            else if (card.State != "ignored")
            {
                break;
            }
        }

        var issues = await transaction.Connection!.QueryAsync<(int Number, string Title, bool Open)>(new CommandDefinition(
            """
            SELECT i.number, i.title, i.open
            FROM project_issues i
            JOIN features f ON f.project_id = i.project_id AND f.id = @featureId
            JOIN project_settings s ON s.project_id = i.project_id
            WHERE i.project_id = @projectId AND i.parent_number = @number AND f.state = 'merged'
              AND (i.open OR i.closed_at >= f.changed_at)
              AND EXISTS (SELECT 1 FROM unnest(i.labels) l WHERE lower(l) = lower(s.owner_task_label))
              AND NOT EXISTS (SELECT 1 FROM cards c WHERE c.project_id = i.project_id AND c.number = i.number AND c.state <> 'owner_step')
            ORDER BY i.open, i.closed_at, i.number
            """,
            new { projectId, featureId, number },
            transaction,
            cancellationToken: cancellationToken));
        // An open step that is still a card between the cards stays one of those.
        var between = cards.Select(card => card.Number).Where(card => !open.Any(step => step.Number == card)).ToHashSet();
        var read = issues.Where(step => !step.Open || !between.Contains(step.Number)).Select(step => new FeatureOwnerStep(step.Number, step.Title, !step.Open)).ToList();
        return [.. read.Where(step => step.Done), .. open.Where(step => !read.Any(each => each.Number == step.Number)), .. read.Where(step => !step.Done)];
    }

    /// <summary>Each merge of the default branch Dev flow made cleanly on the feature's branch, by its
    /// commit with its first parent, as <see cref="FeatureReady.Covering"/> follows them.</summary>
    private static async Task<IReadOnlyDictionary<string, string>> CleanMerges(NpgsqlTransaction transaction, Guid projectId, string? branch, CancellationToken cancellationToken) =>
        branch is null
            ? new Dictionary<string, string>()
            : (await transaction.Connection!.QueryAsync<(string Commit, string Parent)>(new CommandDefinition(
                "SELECT commit, parent_commit FROM merges_made WHERE project_id = @projectId AND branch = @branch AND number IS NULL AND parent_commit IS NOT NULL",
                new { projectId, branch },
                transaction,
                cancellationToken: cancellationToken))).ToDictionary(merge => merge.Commit, merge => merge.Parent, StringComparer.Ordinal);

    /// <summary>
    /// The decisions marked for the owner in every report of the card's builds and fixes that
    /// succeeded, once each by what was chosen, as <see cref="DecisionStore.OfCards"/>
    /// reads them, the merge check's rule, so a fix whose report does not repeat a build's decision
    /// hides none; each named by the newest run that made it and its place in that report, with the
    /// view on it of the newest review of the commit that run left, matched by what was chosen
    /// whatever its case and surrounding space, as a merge's decisions are, and the answer that
    /// holds for it, or <paramref name="confirmed"/> for one with none.
    /// </summary>
    internal static List<FeatureDecision> Decisions(IEnumerable<OwnerDecision> marked, IReadOnlyList<KeptReview> reviews, DecisionAnswer? confirmed = null) =>
        [.. marked.Select(decision =>
        {
            var review = decision.HeadCommit is { } commit ? reviews.FirstOrDefault(each => each.Commit == commit) : null;
            return new FeatureDecision(
                decision.RunId,
                decision.Position,
                decision.Question,
                decision.Chosen,
                decision.Alternative,
                decision.Why,
                review?.Verdict.ForOwner.FirstOrDefault(view => SameDecision(view.Decision, decision.Chosen))?.View is { } view
                    && !string.IsNullOrWhiteSpace(view) ? view : null,
                decision is { Answer: { } answer, AnsweredAt: { } at } ? new DecisionAnswer(answer, at) : confirmed);
        })];

    private static bool SameDecision(string one, string other) =>
        string.Equals(one.Trim(), other.Trim(), StringComparison.OrdinalIgnoreCase);

    private sealed record FeatureRow(
        Guid Id, int Number, string Title, string WebUrl, string State, string? Reason, bool StoppedByOwner, DateTime? MergedAt, string? Branch, string? BranchCommit, int? PullRequestNumber, string? PullRequestUrl, int FixRounds,
        string? MergeInto, string? Head, string Repository, string? DefaultBranch);

    private sealed record CardRow(
        int Number, string Title, string WebUrl, string State, string? Reason, int FixRounds, bool CanSendBack, int SentBacks, int? SentBackFrom, string? SentBackFromUrl, string? SentBackComments, int? PullRequestNumber, string? PullRequestUrl);

    private sealed record RunRow(
        Guid Id, int CardNumber, string Kind, string? Result, string? HeadCommit, string? Report, long Tokens, long CacheReads, string? Screenshots, string? ScreenshotsNote);
}