using System.Text.Json;
using System.Text.Json.Serialization;

using Dapper;

using DevFlow.Cards;
using DevFlow.CodeHost;
using DevFlow.Link;
using DevFlow.Protocol;
using DevFlow.Stops;

using PlatformData;

namespace DevFlow.Reading;

/// <summary>
/// A decision the agent marked for the owner, as a card's report or its decision issue gives it.
/// </summary>
/// <param name="Question">The decision asked as a question, which heads it; null where its report
/// wrote none, as one stored before decisions had one.</param>
/// <param name="Chosen">What was decided.</param>
/// <param name="Alternative">What else was possible, or null when the agent did not say.</param>
/// <param name="Why">The reason, or null when the agent did not say.</param>
public sealed record OwnerDecision(string? Question, string Chosen, string? Alternative, string? Why);

/// <summary>How old a project's picture is.</summary>
/// <param name="LastSuccessAt">When a read of it last succeeded, null when none has.</param>
/// <param name="Stale">Whether that is more than <see cref="WaitingStore.StaleAfter"/> ago, or never.</param>
/// <param name="Failing">Whether its last read failed.</param>
public sealed record ProjectFreshness(Guid Id, string Owner, string Name, DateTimeOffset? LastSuccessAt, bool Stale, bool Failing);

/// <summary>Something of Dev flow's own that waits for the owner, read from its own tables rather
/// than a pull request, one of its kinds, named by <c>kind</c> on the wire: a stopped project,
/// <see cref="ProjectStoppedItem"/>, or one that reached its daily budget,
/// <see cref="BudgetReachedItem"/>.</summary>
/// <param name="ProjectId">The project.</param>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ProjectStoppedItem), "project_stopped")]
[JsonDerivedType(typeof(BudgetReachedItem), "budget_reached")]
public abstract record OwnItem(Guid ProjectId, string ProjectName, string Owner);

/// <summary>Something landed on a project's default branch that Dev flow did not put there, and
/// the project is stopped until he looks and resumes it. Every text the code host gave, the actor
/// among them, is shown as text.</summary>
/// <param name="Branch">The default branch something landed on.</param>
/// <param name="ActivityType">What landed: <c>push</c>, <c>force_push</c>,
/// <c>branch_creation</c>, <c>branch_deletion</c>, <c>pull_request_merge</c> or
/// <c>merge_queue_merge</c>.</param>
/// <param name="Actor">Who did it, as the code host named them, or null when it named nobody.</param>
/// <param name="Commit">The full id of the commit the branch was at after it, which resuming
/// names.</param>
/// <param name="CommitUrl">Where the commit is on the code host.</param>
/// <param name="LandedAt">When it landed.</param>
/// <param name="StoppedAt">When the project stopped.</param>
public sealed record ProjectStoppedItem(
    Guid ProjectId,
    string ProjectName,
    string Owner,
    string Branch,
    string ActivityType,
    string? Actor,
    string Commit,
    Uri CommitUrl,
    DateTimeOffset LandedAt,
    DateTimeOffset StoppedAt) : OwnItem(ProjectId, ProjectName, Owner);

/// <summary>A project whose runs that finished today, in the owner's zone, used its daily budget:
/// it starts nothing new until midnight there, or until he raises the budget. Worked out as the
/// list is read, never stored, by <see cref="Usage.DailyBudget"/>.</summary>
/// <param name="Used">The tokens its runs used today, by the one definition.</param>
/// <param name="Budget">Its daily budget, in tokens.</param>
/// <param name="LiftsAt">The next midnight in the owner's zone, in its own offset.</param>
/// <param name="TimeZone">The IANA id of the owner's zone, which the page says midnight in.</param>
public sealed record BudgetReachedItem(
    Guid ProjectId,
    string ProjectName,
    string Owner,
    long Used,
    long Budget,
    DateTimeOffset LiftsAt,
    string TimeZone) : OwnItem(ProjectId, ProjectName, Owner);

/// <summary>The check Dev flow ran on a card's commit, as its run recorded it.</summary>
/// <param name="Command">The check, from the project's <c>.devflow/project.json</c>; null for a
/// run handed out before runs kept it.</param>
/// <param name="ExitCode">How it ended, 0 for every card that waits.</param>
/// <param name="Commit">The commit it ran on, the pull request's head as built.</param>
public sealed record CardCheck(string? Command, int ExitCode, string Commit);

/// <summary>The reviewer's verdict on a card's head commit, as Dev flow kept it.</summary>
/// <param name="Verdict"><c>approve</c> or <c>changes</c>.</param>
/// <param name="Summary">What the reviewer found, as text.</param>
/// <param name="Blocking">How many of its findings block the card.</param>
/// <param name="Commit">The commit it is for, the card's head.</param>
public sealed record CardItemReview(string Verdict, string Summary, int Blocking, string Commit);

/// <summary>A card of Dev flow's own whose pull request waits for the owner, read from its own
/// tables: the card, its pull request, what its report says, and the
/// check Dev flow ran. Every text came from the code host or the agent, and is shown as text.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="Number">The card's issue number.</param>
/// <param name="Title">The card's title, as it was picked.</param>
/// <param name="WebUrl">Where the card's issue is on the code host.</param>
/// <param name="PullRequestNumber">Its pull request's number.</param>
/// <param name="PullRequestUrl">Where its pull request is on the code host.</param>
/// <param name="HeadCommit">The commit merging names: the one everything that must pass held on,
/// CI among it, as the merge check last read it, and otherwise the one its run built and checked.</param>
/// <param name="Base">The branch its pull request merges into.</param>
/// <param name="Summary">The report's summary.</param>
/// <param name="Decisions">The decisions the agent marked for the owner, each with what was
/// chosen, the alternative and why, null when it wrote none.</param>
/// <param name="OtherDecisions">How many it made that it did not mark for him.</param>
/// <param name="Check">The check Dev flow ran.</param>
/// <param name="CanMerge">Whether Merge is offered, by <see cref="Merging.CardMergeOffers.OfferedSql"/>:
/// false while anything that must pass, CI among it, has not on its head, and while the project is
/// stopped.</param>
/// <param name="ChangedAt">When the card came to wait.</param>
/// <param name="Review">The reviewer's verdict on its head commit, null when it has none.</param>
/// <param name="Screenshots">The pictures the worker took of its head commit, null when its build
/// tried none.</param>
/// <param name="Reason">Why it waits, in words: the merge check's reason, such as CI not
/// reporting, or that the project waits for the owner on every pull request.</param>
/// <param name="CiPassed">Whether everything that must pass, CI among it, held on its head, by
/// <see cref="Merging.CardMergeOffers.PassedSql"/>, so only the project's stop can hide Merge.</param>
/// <param name="CiFailure">Why CI failed for good on its head, the jobs Dev flow read from their
/// logs, while CI has not passed there; null otherwise, and when the logs were not read.</param>
public sealed record CardItem(
    Guid ProjectId,
    string ProjectName,
    string Owner,
    int Number,
    string Title,
    Uri WebUrl,
    int PullRequestNumber,
    Uri PullRequestUrl,
    string HeadCommit,
    string Base,
    string Summary,
    IReadOnlyList<OwnerDecision> Decisions,
    int OtherDecisions,
    CardCheck Check,
    bool CanMerge,
    DateTimeOffset ChangedAt,
    CardItemReview? Review,
    CardScreenshots? Screenshots,
    string? Reason,
    bool CiPassed,
    Cards.CardCiFailure? CiFailure);

/// <summary>An issue Dev flow opened for a decision the agent marked for the owner on a card it
/// merged, which waits for him until he closes it on GitHub. Every text is the agent's or the
/// reviewer's, or came from the code host, and is shown as text.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="CardNumber">The card's issue number.</param>
/// <param name="CardTitle">The card's title, as it was picked.</param>
/// <param name="CardUrl">Where the card's issue is on the code host.</param>
/// <param name="PullRequestNumber">The merged pull request's number.</param>
/// <param name="PullRequestUrl">Where it is on the code host.</param>
/// <param name="IssueNumber">The decision's issue's number.</param>
/// <param name="IssueUrl">Where the decision's issue is on the code host.</param>
/// <param name="Question">The decision asked as a question, which heads it; null for one recorded
/// before decisions had one.</param>
/// <param name="Chosen">What the agent chose.</param>
/// <param name="Alternative">The alternative, null when it wrote none.</param>
/// <param name="Why">Why, null when it wrote nothing.</param>
/// <param name="ReviewerView">The reviewer's view on it, null when it gave none.</param>
/// <param name="OpenedAt">When Dev flow opened the issue.</param>
public sealed record DecisionItem(
    Guid Id,
    Guid ProjectId,
    string ProjectName,
    string Owner,
    int CardNumber,
    string CardTitle,
    Uri CardUrl,
    int PullRequestNumber,
    Uri PullRequestUrl,
    int IssueNumber,
    Uri IssueUrl,
    string? Question,
    string Chosen,
    string? Alternative,
    string? Why,
    string? ReviewerView,
    DateTimeOffset OpenedAt);

/// <summary>A card of Dev flow's own that stopped, shown under "Stopped" until the owner's comment
/// runs it again, or, for one he stopped himself, until he runs it again or drops it. Its title and
/// its reason came from the code host, a worker or an agent, and are shown as text. See "Stops" in
/// devflow/README.md.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="Number">The card's issue number.</param>
/// <param name="Title">The card's title, as it was picked.</param>
/// <param name="WebUrl">Where the card's issue is on the code host, where a comment runs it
/// again.</param>
/// <param name="Reason">Why it stopped.</param>
/// <param name="StoppedAt">When it stopped.</param>
/// <param name="PullRequestUrl">Where its pull request is, null when it has none.</param>
/// <param name="StoppedByOwner">Whether the owner stopped it, "Stopped by you", which offers Run
/// again and Drop in place of a comment.</param>
/// <param name="FeatureNumber">Its feature's number, null for a card on its own; a card of a feature
/// is not dropped, since its pick-up label is its feature's.</param>
public sealed record StoppedCard(Guid ProjectId, string ProjectName, string Owner, int Number, string Title, Uri WebUrl, string Reason, DateTimeOffset StoppedAt, Uri? PullRequestUrl, bool StoppedByOwner, int? FeatureNumber);

/// <summary>A feature of Dev flow's own held because the owner stopped one of its own runs, a
/// review, a fix or a conflict, shown under "Stopped" until he runs it again. Its title and reason
/// are shown as text. See "Stops" in devflow/README.md.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="Number">The parent's issue number, which its page is named by.</param>
/// <param name="Title">The parent's title, as it was picked.</param>
/// <param name="WebUrl">Where the parent is on the code host.</param>
/// <param name="State">Where it is held: <c>reviewing</c>, <c>fixing</c> or <c>resolving</c>, or
/// where a read moved it since.</param>
/// <param name="Reason">What it says, "Stopped by you" while nothing moved it.</param>
/// <param name="StoppedAt">When the owner's stop held it.</param>
public sealed record StoppedFeature(Guid ProjectId, string ProjectName, string Owner, int Number, string Title, Uri WebUrl, string State, string Reason, DateTimeOffset StoppedAt);

/// <summary>A card of Dev flow's own refused as too thin to build, shown under "Refused" until a
/// trusted account's edit of it, or comment on it, reads it again. Nothing is done from the page: the
/// answer is on GitHub. Its title and what is missing came from the code host or the reader, and are
/// shown as text. See "Reading a card" under "Jobs" in devflow/README.md.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="Number">The card's issue number.</param>
/// <param name="Title">The card's title, as it was picked.</param>
/// <param name="WebUrl">Where the card's issue is on the code host, where an edit or a comment
/// reads it again.</param>
/// <param name="Missing">What the reading that refused it found missing, each on its own.</param>
/// <param name="RefusedAt">When that reading came back.</param>
public sealed record RefusedCard(Guid ProjectId, string ProjectName, string Owner, int Number, string Title, Uri WebUrl, IReadOnlyList<string> Missing, DateTimeOffset RefusedAt);

/// <summary>A card of Dev flow's own whose reading found questions, with the project's questions on,
/// shown under "Questions before starting" until the owner sends its answers from the page, which
/// queues it. Nothing about it is on GitHub until then. Its title and every question came from the
/// code host or the reader, and are shown as text. See "Reading a card" under "Jobs" in
/// devflow/README.md.</summary>
/// <param name="Id">The card's id, which <c>POST /devflow/api/cards/{id}/answers</c> names.</param>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="Number">The card's issue number.</param>
/// <param name="Title">The card's title, as it was picked.</param>
/// <param name="WebUrl">Where the card's issue is on the code host.</param>
/// <param name="Feature">The feature it is a card of, by its parent's number and title; null for
/// a card on its own.</param>
/// <param name="ReadingId">The reading that asked the questions, which the answers name, so a page
/// showing an older reading's questions is refused.</param>
/// <param name="Questions">Each question, with the reader's recommendation and why, in the order
/// the answers follow.</param>
/// <param name="ReadAt">When that reading came back.</param>
public sealed record QuestionCard(Guid Id, Guid ProjectId, string ProjectName, string Owner, int Number, string Title, Uri WebUrl, Cards.CardFeature? Feature, Guid ReadingId, IReadOnlyList<ReadingQuestion> Questions, DateTimeOffset ReadAt);

/// <summary>A project whose runs keep failing outside their cards, so it cannot run them, shown
/// until a run succeeds. See "Stops" in devflow/README.md.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="Message">"Dev flow cannot run &lt;project&gt;'s cards: &lt;the last reason&gt;".</param>
/// <param name="Reason">The last failure's reason, from a worker or Dev flow, shown as text.</param>
/// <param name="Failures">How many runs in a row failed outside their cards.</param>
/// <param name="Since">When the first of them failed.</param>
/// <param name="WaitUntil">Until when it hands out no job.</param>
public sealed record FailingProject(Guid ProjectId, string ProjectName, string Owner, string Message, string Reason, int Failures, DateTimeOffset Since, DateTimeOffset WaitUntil);

/// <summary>A project whose newest check of its setup failed and has not been asked again, which
/// hands out nothing to that version's workers until the owner looks at it, shown under "Setup".
/// Its output and "Check again" are on the project's page. See "Setting up a project" in
/// devflow/README.md.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="State"><c>setting_up</c> or <c>registered</c>, as the project's setup says.</param>
/// <param name="Version">The setup version whose check failed.</param>
/// <param name="ExitCode">The check's exit code.</param>
/// <param name="CheckedAt">When it failed.</param>
public sealed record SetupProject(Guid ProjectId, string ProjectName, string Owner, string State, string Version, int ExitCode, DateTimeOffset CheckedAt);

/// <summary>A project whose setup run waits for the owner, its pull request approved, or stopped,
/// shown under "Setup": a setup's pull request always waits for him to merge it. Its step, what it
/// could not settle and its merge are on the project's page. See "Setting up a project" in
/// devflow/README.md.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="State"><c>waiting_for_owner</c> or <c>stopped</c>.</param>
/// <param name="Reason">What it says, why it stopped among them.</param>
/// <param name="PullRequestNumber">Its pull request, null when it has none.</param>
/// <param name="PullRequestUrl">Where its pull request is.</param>
/// <param name="HeadCommit">The commit it waits at, null before one succeeded.</param>
/// <param name="ChangedAt">When it came to wait or stopped.</param>
public sealed record SetupRunItem(Guid ProjectId, string ProjectName, string Owner, string State, string? Reason, int? PullRequestNumber, Uri? PullRequestUrl, string? HeadCommit, DateTimeOffset ChangedAt);

/// <summary>The latest review of a whole feature, as "Needs you" shows it.</summary>
/// <param name="Verdict"><c>approve</c> or <c>changes</c>.</param>
/// <param name="Summary">What the reviewer found, as text.</param>
/// <param name="Blocking">How many of its findings block the feature.</param>
/// <param name="Commit">The commit it is for.</param>
public sealed record FeatureItemReview(string Verdict, string Summary, int Blocking, string Commit);

/// <summary>A feature of Dev flow's own that is the owner's turn, under "Features ready for your
/// review": one that is ready, its latest review approving its head and CI passed there, or one that
/// waits for him with why. Read from Dev flow's own tables, never from the code host. Every text came
/// from the code host or an agent, and is shown as text. See "Reviewing a feature" in
/// devflow/README.md.</summary>
/// <param name="ProjectName">The repository's name, as connected.</param>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="Number">The parent's issue number, which its page is named by.</param>
/// <param name="Title">The parent's title as last read.</param>
/// <param name="WebUrl">Where the parent is on the code host.</param>
/// <param name="State"><c>ready</c> or <c>waiting_for_owner</c>.</param>
/// <param name="Reason">Why it waits, in words; null when it is ready.</param>
/// <param name="PullRequestNumber">The feature's pull request's number, null before it is opened.</param>
/// <param name="PullRequestUrl">Where it is on the code host, null before it is opened.</param>
/// <param name="Review">Its latest review, null before any.</param>
/// <param name="Unanswered">How many of the decisions its cards marked for the owner, in every report
/// of their builds and fixes that succeeded, he has not answered on its page.</param>
/// <param name="ChangedAt">When it came to be where it is.</param>
/// <param name="Merge">"Merge into &lt;default&gt;" when it is offered for merging, as on its page;
/// null when it is not.</param>
/// <param name="CiFailure">Why CI failed for good on its head, the jobs Dev flow read from their
/// logs, while it waits there; null otherwise, and when the logs were not read.</param>
public sealed record FeatureItem(
    Guid ProjectId,
    string ProjectName,
    string Owner,
    int Number,
    string Title,
    Uri WebUrl,
    string State,
    string? Reason,
    int? PullRequestNumber,
    Uri? PullRequestUrl,
    FeatureItemReview? Review,
    int Unanswered,
    DateTimeOffset ChangedAt,
    Features.FeatureMergeOffer? Merge,
    Cards.CardCiFailure? CiFailure);

/// <summary>A decision a card of a feature marked for the owner that he has not answered, in the
/// list from the moment its report is in, while the feature is being built too, until he answers it
/// on the feature's page or merging the feature confirms it. Read by
/// <see cref="Features.FeatureStory.Read"/>, as the feature's page counts it. Every text is the
/// agent's or the reviewer's, or came from the code host, and is shown as text.</summary>
/// <param name="FeatureNumber">The feature's parent's number, which its page is named by.</param>
/// <param name="FeatureTitle">The parent's title as last read.</param>
/// <param name="CardNumber">The card whose report marked it.</param>
/// <param name="CardTitle">The card's title as last read.</param>
/// <param name="RunId">The run whose report it is, which answering it names.</param>
/// <param name="Position">Its place among that report's decisions, from 0, which answering it
/// names.</param>
/// <param name="Question">The decision asked as a question, which heads it; null in a report stored
/// before decisions had one.</param>
/// <param name="Chosen">What the agent chose.</param>
/// <param name="Alternative">What it chose against, null when it wrote none.</param>
/// <param name="Why">Why, null when it wrote nothing.</param>
/// <param name="ReviewerView">The reviewer's view on it, null when it gave none.</param>
/// <param name="CanSendBack">Whether its card can be sent back now, its card's <c>can_send_back</c> on the
/// feature's page, by <see cref="Features.SendingBack.Sendable"/>: it landed in the feature's branch. Before
/// that the decision can only be kept.</param>
/// <param name="At">When its run ended, which the list orders decisions by, oldest first.</param>
public sealed record FeatureDecisionItem(
    Guid ProjectId,
    string ProjectName,
    string Owner,
    int FeatureNumber,
    string FeatureTitle,
    int CardNumber,
    string CardTitle,
    Guid RunId,
    int Position,
    string? Question,
    string Chosen,
    string? Alternative,
    string? Why,
    string? ReviewerView,
    bool CanSendBack,
    DateTimeOffset At);

/// <summary>One of the owner's own steps that he can do now, by <see cref="Boards.OwnerSteps"/>: a
/// card or an issue carrying the owner step label, until its issue is closed. Its title came from
/// the code host and is shown as text.</summary>
/// <param name="Number">The step's issue number.</param>
/// <param name="Title">Its title as last read.</param>
/// <param name="WebUrl">Where its issue is on the code host, where closing it does it.</param>
/// <param name="FeatureNumber">The feature it is a step of, null for one on its own.</param>
public sealed record StepItem(Guid ProjectId, string ProjectName, string Owner, int Number, string Title, Uri WebUrl, int? FeatureNumber);

/// <summary>One of the owner's own steps that cannot be done yet, under "Coming up for you" and in
/// no count, with what it waits for, by <see cref="Boards.OwnerSteps"/>.</summary>
/// <param name="Waits">What it waits for in words, "Can start when the feature is merged" or "Waits
/// for &lt;title&gt;".</param>
public sealed record LaterStep(Guid ProjectId, string ProjectName, string Owner, int Number, string Title, Uri WebUrl, int? FeatureNumber, string Waits);

/// <summary>What <c>GET /devflow/api/waiting</c> answers: the one list of what needs the owner, and
/// the one number every count of it says, the menu's, Home's, the board's and the Projects page's
/// among them. See "What waits" in devflow/README.md.</summary>
/// <param name="Count">Dev flow's own items, cards, stopped and refused cards, stopped features,
/// failing projects, decisions to look at, features, cards waiting for answers, setups, the
/// features' open decisions, each one, and the owner's steps he can do now, and one more when the
/// link needs renewing: what waits for the owner to act. What comes later is never in it.</param>
/// <param name="NeedsRelink">Whether GitHub stopped taking the owner's link.</param>
/// <param name="OwnItems">Dev flow's own items, read from its own tables, by project.</param>
/// <param name="Cards">Dev flow's own cards whose pull requests wait for the owner, by project and
/// number.</param>
/// <param name="StoppedCards">Dev flow's own cards that stopped, by project and number.</param>
/// <param name="StoppedFeatures">Dev flow's own features held by the owner's stop, by project and
/// number.</param>
/// <param name="RefusedCards">Dev flow's own cards refused as too thin to build, by project and
/// number.</param>
/// <param name="FailingProjects">The projects whose runs have failed outside their cards six times
/// in a row, by project.</param>
/// <param name="Decisions">The open issues Dev flow opened for decisions marked for the owner on
/// cards it merged, by project, oldest first.</param>
/// <param name="Features">Dev flow's own features that are ready for the owner's review or wait for
/// him, by project and number.</param>
/// <param name="QuestionCards">Dev flow's own cards that wait for the owner's answers to their
/// reading's questions, by project and number.</param>
/// <param name="SetupProjects">The projects whose newest check of their setup failed, by owner and
/// name.</param>
/// <param name="SetupRuns">The projects whose setup run waits for the owner or stopped, by owner and
/// name.</param>
/// <param name="FeatureDecisions">The open decisions of features not merged nor closed, each one,
/// oldest first.</param>
/// <param name="Steps">The owner's steps he can do now, by project and number.</param>
/// <param name="Later">The owner's steps that cannot be done yet, "Coming up for you", by project and
/// number; counted nowhere.</param>
public sealed record WaitingList(int Count, bool NeedsRelink, IReadOnlyList<ProjectFreshness> Projects, IReadOnlyList<OwnItem> OwnItems, IReadOnlyList<CardItem> Cards, IReadOnlyList<StoppedCard> StoppedCards, IReadOnlyList<StoppedFeature> StoppedFeatures, IReadOnlyList<RefusedCard> RefusedCards, IReadOnlyList<FailingProject> FailingProjects, IReadOnlyList<DecisionItem> Decisions, IReadOnlyList<FeatureItem> Features, IReadOnlyList<QuestionCard> QuestionCards, IReadOnlyList<SetupProject> SetupProjects, IReadOnlyList<SetupRunItem> SetupRuns, IReadOnlyList<FeatureDecisionItem> FeatureDecisions, IReadOnlyList<StepItem> Steps, IReadOnlyList<LaterStep> Later)
{
    /// <summary>How many of <see cref="Count"/>'s items are the project's: every item but the
    /// renewed link, which is no project's. The board's Needs you and the Projects page say it.</summary>
    public int CountOf(Guid projectId) =>
        OwnItems.Count(item => item.ProjectId == projectId)
        + Cards.Count(item => item.ProjectId == projectId)
        + StoppedCards.Count(item => item.ProjectId == projectId)
        + StoppedFeatures.Count(item => item.ProjectId == projectId)
        + RefusedCards.Count(item => item.ProjectId == projectId)
        + FailingProjects.Count(item => item.ProjectId == projectId)
        + Decisions.Count(item => item.ProjectId == projectId)
        + Features.Count(item => item.ProjectId == projectId)
        + QuestionCards.Count(item => item.ProjectId == projectId)
        + SetupProjects.Count(item => item.ProjectId == projectId)
        + SetupRuns.Count(item => item.ProjectId == projectId)
        + FeatureDecisions.Count(item => item.ProjectId == projectId)
        + Steps.Count(item => item.ProjectId == projectId);
}

/// <summary>
/// What waits for a user, read from the snapshot <see cref="ProjectReader"/> stores and never from
/// the code host, through the door as the user. See "What waits" in devflow/README.md.
/// </summary>
public sealed class WaitingStore(UserDb database, TimeProvider time)
{
    /// <summary>How long ago a project's last success may be before its picture is stale.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    /// <summary>The user's items, by project and number, their projects' freshness, by owner and
    /// name, and whether their link needs renewing, read in one transaction.</summary>
    public async Task<WaitingList> For(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var (projects, relink, stops, budgets, cardRows, stoppedRows, stoppedFeatureRows, refusedRows, failingRows, decisionRows, features, cardDecisions, askedRows, setupRows, setupRunRows, cardsCiFailed, featureDecisions, steps, later) = await database.InUserTransaction(userId, async transaction =>
        {
            var projects = await transaction.Connection!.QueryAsync<ProjectRow>(new CommandDefinition(
                """
                SELECT p.id AS Id, p.owner AS Owner, p.name AS Name, r.last_success_at AS LastSuccessAt,
                       r.last_error IS NOT NULL AS Failing
                FROM projects p LEFT JOIN project_reads r ON r.project_id = p.id
                ORDER BY lower(p.owner), lower(p.name), p.id
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            var relink = await transaction.Connection!.QuerySingleOrDefaultAsync<bool>(new CommandDefinition(
                "SELECT state = 'needs_relink' FROM github_accounts",
                transaction: transaction,
                cancellationToken: cancellationToken));
            var stops = await transaction.Connection!.QueryAsync<StopRow>(new CommandDefinition(
                """
                SELECT s.project_id AS ProjectId, p.name AS Name, p.owner AS Owner, s.branch AS Branch, s.activity_type AS ActivityType,
                       s.actor AS Actor, s.commit AS Commit, s.landed_at AS LandedAt, s.stopped_at AS StoppedAt
                FROM project_stops s JOIN projects p ON p.id = s.project_id
                ORDER BY lower(p.owner), lower(p.name), p.id
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            var cards = await transaction.Connection!.QueryAsync<CardRow>(new CommandDefinition(
                $"""
                SELECT c.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, c.number AS Number,
                       coalesce(c.picked_title, c.title) AS Title, c.web_url AS WebUrl, c.pull_request_number AS PullRequestNumber,
                       c.pull_request_url AS PullRequestUrl, r.head_commit AS HeadCommit, r.base AS Base, r.report::text AS Report,
                       r.check_command AS CheckCommand, r.check_exit_code AS CheckExitCode,
                       o.offered AS CanMerge, o.passed AS CiPassed, coalesce(c.mergeable_commit, r.head_commit) AS MergeHead,
                       c.changed_at AS ChangedAt, c.reason AS Reason, v.verdict AS Verdict, v.summary AS VerdictSummary,
                       (SELECT count(*) FROM jsonb_array_elements(v.findings) f WHERE f->>'blocking' = 'true')::int AS Blocking,
                       r.screenshots::text AS Screenshots, r.screenshots_note AS ScreenshotsNote
                FROM cards c
                JOIN projects p ON p.id = c.project_id
                JOIN LATERAL (SELECT * FROM runs WHERE runs.project_id = c.project_id AND runs.card_number = c.number
                              AND runs.kind IN ('build', 'fix') AND runs.result = 'succeeded' ORDER BY started_at DESC, id DESC LIMIT 1) r ON true
                LEFT JOIN LATERAL (SELECT * FROM reviews WHERE reviews.project_id = c.project_id AND reviews.card_number = c.number
                                   AND reviews.reviewed_commit = r.head_commit
                                   ORDER BY reviewed_at DESC, run_id DESC LIMIT 1) v ON true
                CROSS JOIN LATERAL (SELECT {Merging.CardMergeOffers.OfferedSql} AS offered, {Merging.CardMergeOffers.PassedSql} AS passed,
                                           {Merging.CardMergeOffers.DevFlowsTurnSql} AS devflows
                                    FROM cards WHERE cards.project_id = c.project_id AND cards.number = c.number) o
                WHERE c.state = 'waiting_for_owner' AND c.pull_request_number IS NOT NULL AND r.head_commit IS NOT NULL
                  AND NOT o.devflows
                ORDER BY lower(p.owner), lower(p.name), p.id, c.number
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            // Each waiting card's decisions for the owner, from every build's and fix's report, as
            // the merge check counts them and a merge records them, so a card that waits for one
            // shows it whichever report marked it.
            var marked = await transaction.Connection!.QueryAsync<CardDecisionRow>(new CommandDefinition(
                $"""
                SELECT c.project_id AS ProjectId, c.number AS Number, o.question AS Question, o.chosen AS Chosen, o.alternative AS Alternative, o.why AS Why
                FROM cards c
                CROSS JOIN LATERAL ({Decisions.DecisionStore.ForOwnerSql("c.project_id", "c.number")}) o
                WHERE c.state = 'waiting_for_owner' AND c.pull_request_number IS NOT NULL
                ORDER BY c.project_id, c.number, o.first_at, o.first_run, o.first_place
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            // A project's newest check of its setup that failed, with no other asked for since.
            var setup = await transaction.Connection!.QueryAsync<SetupRow>(new CommandDefinition(
                $"""
                SELECT p.id AS ProjectId, p.name AS ProjectName, p.owner AS Owner,
                       {Setup.SetupStore.RegisteredSql} AS Registered,
                       c.version AS Version, c.exit_code AS ExitCode, c.checked_at AS CheckedAt
                FROM projects p JOIN recipe_checks c ON c.run_id = {Setup.SetupStore.NewestSql}
                WHERE NOT c.passed AND c.again_at IS NULL
                  AND NOT EXISTS (SELECT 1 FROM setups sb WHERE sb.project_id = p.id AND sb.sent_back_check = c.run_id)
                ORDER BY lower(p.owner), lower(p.name), p.id
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            // A project's newest setup run that waits for the owner or stopped, while the project
            // still needs one: once .devflow/ on its default branch is valid, written by hand among
            // other ways, nothing of the setup is asked of him, unless he sent a failed check of
            // its version back to it. A failed check he sent back is listed no more as one.
            var setupRuns = await transaction.Connection!.QueryAsync<SetupRunRow>(new CommandDefinition(
                $"""
                SELECT p.id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, s.state AS State, s.reason AS Reason,
                       s.pull_request_number AS PullRequestNumber, s.pull_request_url AS PullRequestUrl,
                       {Setup.SetupRunStore.HeadOf} AS HeadCommit, s.changed_at AS ChangedAt
                FROM projects p
                JOIN LATERAL (SELECT * FROM setups WHERE setups.project_id = p.id ORDER BY setups.number DESC LIMIT 1) s ON true
                WHERE s.state IN ('waiting_for_owner', 'stopped') AND (p.devflow_valid IS NOT TRUE OR {Setup.SetupRunStore.SentBackPending})
                ORDER BY lower(p.owner), lower(p.name), p.id
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            var failing = await transaction.Connection!.QueryAsync<FailingRow>(new CommandDefinition(
                """
                SELECT w.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, w.reason AS Reason, w.failures AS Failures,
                       w.since AS Since, w.wait_until AS WaitUntil
                FROM project_waits w JOIN projects p ON p.id = w.project_id
                WHERE w.failures >= @shown
                ORDER BY lower(p.owner), lower(p.name), p.id
                """,
                new { shown = ProjectWaits.Shown },
                transaction,
                cancellationToken: cancellationToken));
            var stopped = await transaction.Connection!.QueryAsync<StoppedRow>(new CommandDefinition(
                """
                SELECT c.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, c.number AS Number,
                       coalesce(c.picked_title, c.title) AS Title, c.web_url AS WebUrl, coalesce(c.reason, '') AS Reason,
                       coalesce(c.stopped_at, c.changed_at) AS StoppedAt, c.pull_request_url AS PullRequestUrl,
                       c.stopped_by_owner AS StoppedByOwner, f.number AS FeatureNumber
                FROM cards c JOIN projects p ON p.id = c.project_id LEFT JOIN features f ON f.id = c.feature_id
                WHERE c.state = 'stopped'
                ORDER BY lower(p.owner), lower(p.name), p.id, c.number
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            var stoppedFeatures = await transaction.Connection!.QueryAsync<StoppedFeatureRow>(new CommandDefinition(
                """
                SELECT f.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, f.number AS Number,
                       coalesce(f.picked_title, f.title) AS Title, f.web_url AS WebUrl, f.state AS State, coalesce(f.reason, '') AS Reason,
                       f.stopped_by_owner_at AS StoppedAt
                FROM features f JOIN projects p ON p.id = f.project_id
                WHERE f.stopped_by_owner_at IS NOT NULL
                ORDER BY lower(p.owner), lower(p.name), p.id, f.number
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            // A refused card with what its newest reading, the one that refused it, found missing.
            var refused = await transaction.Connection!.QueryAsync<RefusedRow>(new CommandDefinition(
                """
                SELECT c.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, c.number AS Number,
                       coalesce(c.picked_title, c.title) AS Title, c.web_url AS WebUrl, cr.missing::text AS Missing, cr.read_at AS RefusedAt
                FROM cards c
                JOIN projects p ON p.id = c.project_id
                JOIN LATERAL (SELECT * FROM card_readings newest
                              WHERE newest.project_id = c.project_id AND newest.card_number = c.number AND newest.outcome IS NOT NULL
                              ORDER BY newest.read_at DESC, newest.run_id DESC
                              LIMIT 1) cr ON true
                WHERE c.state = 'refused' AND cr.outcome = 'too_thin'
                ORDER BY lower(p.owner), lower(p.name), p.id, c.number
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            // A card that needs answers with the questions of its newest reading, the one that asked
            // them, and its feature.
            var asked = await transaction.Connection!.QueryAsync<AskedRow>(new CommandDefinition(
                """
                SELECT c.id AS Id, c.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, c.number AS Number,
                       coalesce(c.picked_title, c.title) AS Title, c.web_url AS WebUrl, f.number AS FeatureNumber,
                       coalesce(f.picked_title, f.title) AS FeatureTitle, cr.run_id AS ReadingId, cr.questions::text AS Questions,
                       cr.read_at AS ReadAt
                FROM cards c
                JOIN projects p ON p.id = c.project_id
                LEFT JOIN features f ON f.id = c.feature_id
                JOIN LATERAL (SELECT * FROM card_readings newest
                              WHERE newest.project_id = c.project_id AND newest.card_number = c.number AND newest.outcome IS NOT NULL
                              ORDER BY newest.read_at DESC, newest.run_id DESC
                              LIMIT 1) cr ON true
                WHERE c.state = 'needs_answers' AND cr.outcome = 'questions'
                ORDER BY lower(p.owner), lower(p.name), p.id, c.number
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            var decisions = await transaction.Connection!.QueryAsync<DecisionRow>(new CommandDefinition(
                """
                SELECT d.id AS Id, d.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, d.card_number AS CardNumber,
                       d.card_title AS CardTitle, d.card_url AS CardUrl, d.pull_request_number AS PullRequestNumber,
                       d.pull_request_url AS PullRequestUrl, d.issue_number AS IssueNumber, d.issue_url AS IssueUrl,
                       d.question AS Question, d.chosen AS Chosen, d.alternative AS Alternative, d.why AS Why, d.reviewer_view AS ReviewerView,
                       d.opened_at AS OpenedAt
                FROM decision_issues d JOIN projects p ON p.id = d.project_id
                WHERE d.issue_number IS NOT NULL AND d.closed_at IS NULL
                ORDER BY lower(p.owner), lower(p.name), p.id, d.opened_at, d.pull_request_number, d.position
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            var featureRows = await transaction.Connection!.QueryAsync<FeatureRow>(new CommandDefinition(
                $"""
                SELECT f.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, f.number AS Number, f.title AS Title,
                       f.web_url AS WebUrl, f.state AS State, f.reason AS Reason, f.pull_request_number AS PullRequestNumber,
                       f.pull_request_url AS PullRequestUrl, f.changed_at AS ChangedAt, v.verdict AS Verdict, v.summary AS VerdictSummary,
                       v.reviewed_commit AS ReviewedCommit,
                       (SELECT count(*) FROM jsonb_array_elements(v.findings) e WHERE e->>'blocking' = 'true')::int AS Blocking,
                       {Features.FeatureMergeOffers.IntoSql} AS MergeInto, {Features.FeatureMergeOffers.HeadSql} AS Head
                FROM features f
                JOIN projects p ON p.id = f.project_id
                LEFT JOIN LATERAL (SELECT * FROM feature_reviews
                                   WHERE feature_reviews.project_id = f.project_id AND feature_reviews.feature_number = f.number
                                   ORDER BY reviewed_at DESC, run_id DESC LIMIT 1) v ON true
                WHERE f.state IN ('ready', 'waiting_for_owner')
                ORDER BY lower(p.owner), lower(p.name), p.id, f.number
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            // Every feature not merged nor closed, read as its page reads it, once: its decisions
            // not answered are each an item from the moment its report is in, and how many there
            // are is what a feature waiting for him counts, so the page and the list never disagree.
            var open = await transaction.Connection!.QueryAsync<OpenFeatureRow>(new CommandDefinition(
                """
                SELECT f.project_id AS ProjectId, p.name AS ProjectName, p.owner AS Owner, f.number AS Number, f.title AS Title
                FROM features f JOIN projects p ON p.id = f.project_id
                WHERE f.state NOT IN ('merged', 'closed', 'ignored')
                ORDER BY lower(p.owner), lower(p.name), p.id, f.number
                """,
                transaction: transaction,
                cancellationToken: cancellationToken));
            var stories = new Dictionary<(Guid, int), Features.FeatureStoryView?>();
            var openDecisions = new List<(OpenFeatureRow Feature, Features.FeatureCard Card, Features.FeatureDecision Decision)>();
            foreach (var row in open)
            {
                var story = stories[(row.ProjectId, row.Number)] = await Features.FeatureStory.Read(transaction, row.ProjectId, row.Number, cancellationToken);
                openDecisions.AddRange((story?.Cards ?? []).SelectMany(card => card.Decisions.Where(decision => decision.Answer is null).Select(decision => (row, card, decision))));
            }

            var ended = (await transaction.Connection!.QueryAsync<(Guid Id, DateTime At)>(new CommandDefinition(
                "SELECT id, coalesce(finished_at, started_at) FROM runs WHERE id = ANY (@ids)",
                new { ids = openDecisions.Select(each => each.Decision.RunId).Distinct().ToArray() },
                transaction,
                cancellationToken: cancellationToken))).ToDictionary(run => run.Id, run => GitHubLink.Utc(run.At));
            List<FeatureDecisionItem> featureDecisions = [.. openDecisions
                .Select(each => new FeatureDecisionItem(
                    each.Feature.ProjectId,
                    each.Feature.ProjectName,
                    each.Feature.Owner,
                    each.Feature.Number,
                    each.Feature.Title,
                    each.Card.Number,
                    each.Card.Title,
                    each.Decision.RunId,
                    each.Decision.Position,
                    each.Decision.Question,
                    each.Decision.Chosen,
                    Said(each.Decision.Alternative),
                    Said(each.Decision.Why),
                    each.Decision.ReviewerView is { } view ? Said(view) : null,
                    each.Card.CanSendBack,
                    ended.GetValueOrDefault(each.Decision.RunId)))
                .OrderBy(item => item.At)
                .ThenBy(item => item.ProjectId)
                .ThenBy(item => item.FeatureNumber)
                .ThenBy(item => item.CardNumber)
                .ThenBy(item => item.Position)];

            var features = new List<FeatureItem>();
            foreach (var row in featureRows)
            {
                var story = stories.TryGetValue((row.ProjectId, row.Number), out var read) ? read : await Features.FeatureStory.Read(transaction, row.ProjectId, row.Number, cancellationToken);
                features.Add(Feature(row, story?.Cards.Sum(card => card.Decisions.Count(decision => decision.Answer is null)) ?? 0, row.State == "waiting_for_owner" ? story?.CiFailures.LastOrDefault(failure => failure.Current) : null));
            }

            // The owner's steps of each project, by the one rule the board places them by, read
            // from what the board is built from.
            var steps = new List<StepItem>();
            var later = new List<LaterStep>();
            var boards = await Boards.BoardStore.FactsOf(transaction, [.. projects.Select(project => project.Id)], cancellationToken);
            foreach (var project in projects)
            {
                if (!boards.TryGetValue(project.Id, out var facts))
                {
                    continue;
                }

                var waits = Boards.OwnerSteps.Of(facts.Features, facts.Entries);
                foreach (var step in facts.Entries.Where(entry => waits.ContainsKey(entry.Number)).OrderBy(entry => entry.Number))
                {
                    var feature = step.Feature ?? (step.Parent is { } parent && facts.Features.Any(each => each.Number == parent) ? parent : null);
                    if (waits[step.Number] is { } words)
                    {
                        later.Add(new LaterStep(project.Id, project.Name, project.Owner, step.Number, step.Title, new Uri(step.WebUrl), feature, words));
                    }
                    else
                    {
                        steps.Add(new StepItem(project.Id, project.Name, project.Owner, step.Number, step.Title, new Uri(step.WebUrl), feature));
                    }
                }
            }

            // Why CI failed on each waiting card's head, while CI has not passed there.
            var cardList = cards.ToList();
            var ciFailed = new Dictionary<(Guid, int), Cards.CardCiFailure>();
            foreach (var row in cardList.Where(row => !row.CiPassed))
            {
                if (await Cards.CardCiFailures.AtHead(transaction, row.ProjectId, row.MergeHead, cancellationToken) is { } failure)
                {
                    ciFailed[(row.ProjectId, row.Number)] = failure;
                }
            }

            var budgets = await Usage.DailyBudget.AllReachedIn(transaction, now, cancellationToken);
            return (projects.ToList(), relink, stops.ToList(), budgets, cardList, stopped.ToList(), stoppedFeatures.ToList(), refused.ToList(), failing.ToList(), decisions.ToList(), features, marked.ToList(), asked.ToList(), setup.ToList(), setupRuns.ToList(), ciFailed, featureDecisions, steps, later);
        }, cancellationToken);

        // The stopped projects first, then those that reached their budget, each by project.
        List<OwnItem> own = [.. stops.Select(stop => new ProjectStoppedItem(
            stop.ProjectId,
            stop.Name,
            stop.Owner,
            stop.Branch,
            stop.ActivityType,
            stop.Actor,
            stop.Commit,
            CommitUrl(stop.Owner, stop.Name, stop.Commit),
            GitHubLink.Utc(stop.LandedAt),
            GitHubLink.Utc(stop.StoppedAt)))];
        own.AddRange(budgets.Select(budget => new BudgetReachedItem(
            budget.ProjectId,
            budget.ProjectName,
            budget.Owner,
            budget.Reached.Used,
            budget.Reached.Budget,
            budget.Reached.LiftsAt,
            budget.TimeZone)));
        var cards = cardRows.Select(row => Card(row, cardDecisions.Where(decision => decision.ProjectId == row.ProjectId && decision.Number == row.Number), cardsCiFailed.GetValueOrDefault((row.ProjectId, row.Number)))).ToList();
        var decided = decisionRows.Select(row => new DecisionItem(
            row.Id,
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            row.CardNumber,
            row.CardTitle,
            new Uri(row.CardUrl),
            row.PullRequestNumber,
            new Uri(row.PullRequestUrl),
            row.IssueNumber,
            new Uri(row.IssueUrl),
            row.Question,
            row.Chosen,
            Said(row.Alternative),
            Said(row.Why),
            row.ReviewerView is { } view ? Said(view) : null,
            GitHubLink.Utc(row.OpenedAt))).ToList();
        var failingProjects = failingRows.Select(row => new FailingProject(
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            ProjectWaits.CannotRun(row.ProjectName, row.Reason),
            row.Reason,
            row.Failures,
            GitHubLink.Utc(row.Since),
            GitHubLink.Utc(row.WaitUntil))).ToList();
        var setupProjects = setupRows.Select(row => new SetupProject(
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            row.Registered ? Setup.SetupStore.Registered : Setup.SetupStore.SettingUp,
            row.Version,
            row.ExitCode,
            GitHubLink.Utc(row.CheckedAt))).ToList();
        var setupRunItems = setupRunRows.Select(row => new SetupRunItem(
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            row.State,
            row.Reason,
            row.PullRequestNumber,
            row.PullRequestUrl is { } url ? new Uri(url) : null,
            row.HeadCommit,
            GitHubLink.Utc(row.ChangedAt))).ToList();
        var stoppedCards = stoppedRows.Select(row => new StoppedCard(
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            row.Number,
            row.Title,
            new Uri(row.WebUrl),
            row.Reason,
            GitHubLink.Utc(row.StoppedAt),
            row.PullRequestUrl is { } address ? new Uri(address) : null,
            row.StoppedByOwner,
            row.FeatureNumber)).ToList();
        var stoppedFeatures = stoppedFeatureRows.Select(row => new StoppedFeature(
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            row.Number,
            row.Title,
            new Uri(row.WebUrl),
            row.State,
            row.Reason,
            GitHubLink.Utc(row.StoppedAt))).ToList();
        var refusedCards = refusedRows.Select(row => new RefusedCard(
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            row.Number,
            row.Title,
            new Uri(row.WebUrl),
            JsonSerializer.Deserialize<List<string>>(row.Missing) ?? [],
            GitHubLink.Utc(row.RefusedAt))).ToList();
        var questionCards = askedRows.Select(row => new QuestionCard(
            row.Id,
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            row.Number,
            row.Title,
            new Uri(row.WebUrl),
            row.FeatureNumber is { } feature && row.FeatureTitle is { } featureTitle ? new Cards.CardFeature(feature, featureTitle) : null,
            row.ReadingId,
            JsonSerializer.Deserialize<List<ReadingQuestion>>(row.Questions, DevFlow.Protocol.Reading.Json) ?? [],
            GitHubLink.Utc(row.ReadAt))).ToList();
        return new WaitingList(
            own.Count + cards.Count + stoppedCards.Count + stoppedFeatures.Count + refusedCards.Count + failingProjects.Count + decided.Count + features.Count + questionCards.Count + setupProjects.Count + setupRunItems.Count + featureDecisions.Count + steps.Count + (relink ? 1 : 0),
            relink,
            [.. projects.Select(project =>
            {
                DateTimeOffset? success = project.LastSuccessAt is { } at ? GitHubLink.Utc(at) : null;
                return new ProjectFreshness(project.Id, project.Owner, project.Name, success, success is null || now - success > StaleAfter, project.Failing);
            })],
            own,
            cards,
            stoppedCards,
            stoppedFeatures,
            refusedCards,
            failingProjects,
            decided,
            features,
            questionCards,
            setupProjects,
            setupRunItems,
            featureDecisions,
            steps,
            later);
    }

    /// <summary>A feature as the list answers it, from its row, with how many of its decisions are
    /// not answered.</summary>
    private static FeatureItem Feature(FeatureRow row, int unanswered, Cards.CardCiFailure? ciFailure) => new(
        row.ProjectId,
        row.ProjectName,
        row.Owner,
        row.Number,
        row.Title,
        new Uri(row.WebUrl),
        row.State,
        row.Reason,
        row.PullRequestNumber,
        row.PullRequestUrl is { } address ? new Uri(address) : null,
        row.Verdict is { } verdict && row.ReviewedCommit is { } commit ? new FeatureItemReview(verdict, row.VerdictSummary?.Trim() ?? "", row.Blocking, commit) : null,
        unanswered,
        GitHubLink.Utc(row.ChangedAt),
        Features.FeatureMergeOffers.Of(row.MergeInto, row.Head),
        ciFailure);

    /// <summary>A waiting card as the list answers it, from its row and its newest run's report,
    /// read into its form, and its decisions for the owner, <paramref name="marked"/>, from every
    /// report; a report that does not read, which a waiting card's run never has, says
    /// nothing.</summary>
    private static CardItem Card(CardRow row, IEnumerable<CardDecisionRow> marked, Cards.CardCiFailure? ciFailure)
    {
        using var document = JsonDocument.Parse(row.Report ?? "null");
        var report = Protocol.Report.TryReadStored(document.RootElement, out var read) ? read : null;
        var decisions = report?.Decisions ?? [];
        return new CardItem(
            row.ProjectId,
            row.ProjectName,
            row.Owner,
            row.Number,
            row.Title,
            new Uri(row.WebUrl),
            row.PullRequestNumber,
            new Uri(row.PullRequestUrl),
            row.MergeHead,
            row.Base,
            report?.Summary.Trim() ?? "",
            [.. marked.Select(decision => new OwnerDecision(decision.Question, decision.Chosen, Said(decision.Alternative), Said(decision.Why)))],
            decisions.Count(decision => !decision.ForOwner),
            new CardCheck(row.CheckCommand, row.CheckExitCode ?? 0, row.HeadCommit),
            row.CanMerge,
            GitHubLink.Utc(row.ChangedAt),
            row.Verdict is { } verdict ? new CardItemReview(verdict, row.VerdictSummary?.Trim() ?? "", row.Blocking, row.HeadCommit) : null,
            CardScreenshots.Of(row.HeadCommit, row.Screenshots, row.ScreenshotsNote),
            row.Reason,
            row.CiPassed,
            ciFailure);
    }

    /// <summary>What the agent wrote, trimmed, or null when it wrote nothing.</summary>
    private static string? Said(string text) => text.Trim() is { Length: > 0 } said ? said : null;

    /// <summary>The commit's page on GitHub, the one code host a project can be on, from the
    /// repository's owner and name as connected, each escaped; the commit is a full id, checked
    /// when it was read and by the table.</summary>
    private static Uri CommitUrl(string owner, string name, string commit) =>
        new($"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}/commit/{commit}");

    /// <summary>Whether the user has the project.</summary>
    public async Task<bool> Has(Guid userId, Guid projectId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM projects WHERE id = @projectId)",
            new { projectId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>One decision for the owner of a waiting card, as <see cref="Decisions.DecisionStore.ForOwnerSql"/>
    /// reads it.</summary>
    private sealed record CardDecisionRow(Guid ProjectId, int Number, string? Question, string Chosen, string Alternative, string Why);

    private sealed record ProjectRow(Guid Id, string Owner, string Name, DateTime? LastSuccessAt, bool Failing);

    private sealed record OpenFeatureRow(Guid ProjectId, string ProjectName, string Owner, int Number, string Title);

    private sealed record CardRow(
        Guid ProjectId,
        string ProjectName,
        string Owner,
        int Number,
        string Title,
        string WebUrl,
        int PullRequestNumber,
        string PullRequestUrl,
        string HeadCommit,
        string Base,
        string? Report,
        string? CheckCommand,
        int? CheckExitCode,
        bool CanMerge,
        bool CiPassed,
        string MergeHead,
        DateTime ChangedAt,
        string? Reason,
        string? Verdict,
        string? VerdictSummary,
        int Blocking,
        string? Screenshots,
        string? ScreenshotsNote);

    private sealed record StoppedRow(Guid ProjectId, string ProjectName, string Owner, int Number, string Title, string WebUrl, string Reason, DateTime StoppedAt, string? PullRequestUrl, bool StoppedByOwner, int? FeatureNumber);

    private sealed record StoppedFeatureRow(Guid ProjectId, string ProjectName, string Owner, int Number, string Title, string WebUrl, string State, string Reason, DateTime StoppedAt);

    private sealed record AskedRow(Guid Id, Guid ProjectId, string ProjectName, string Owner, int Number, string Title, string WebUrl, int? FeatureNumber, string? FeatureTitle, Guid ReadingId, string Questions, DateTime ReadAt);

    private sealed record RefusedRow(Guid ProjectId, string ProjectName, string Owner, int Number, string Title, string WebUrl, string Missing, DateTime RefusedAt);

    private sealed record SetupRunRow(Guid ProjectId, string ProjectName, string Owner, string State, string? Reason, int? PullRequestNumber, string? PullRequestUrl, string? HeadCommit, DateTime ChangedAt);

    private sealed record SetupRow(Guid ProjectId, string ProjectName, string Owner, bool Registered, string Version, int ExitCode, DateTime CheckedAt);

    private sealed record FailingRow(Guid ProjectId, string ProjectName, string Owner, string Reason, int Failures, DateTime Since, DateTime WaitUntil);

    private sealed record DecisionRow(
        Guid Id,
        Guid ProjectId,
        string ProjectName,
        string Owner,
        int CardNumber,
        string CardTitle,
        string CardUrl,
        int PullRequestNumber,
        string PullRequestUrl,
        int IssueNumber,
        string IssueUrl,
        string? Question,
        string Chosen,
        string Alternative,
        string Why,
        string? ReviewerView,
        DateTime OpenedAt);

    private sealed record FeatureRow(
        Guid ProjectId,
        string ProjectName,
        string Owner,
        int Number,
        string Title,
        string WebUrl,
        string State,
        string? Reason,
        int? PullRequestNumber,
        string? PullRequestUrl,
        DateTime ChangedAt,
        string? Verdict,
        string? VerdictSummary,
        string? ReviewedCommit,
        int Blocking,
        string? MergeInto,
        string? Head);

    private sealed record StopRow(Guid ProjectId, string Name, string Owner, string Branch, string ActivityType, string? Actor, string Commit, DateTime LandedAt, DateTime StoppedAt);
}