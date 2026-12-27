using DevFlow.Api;
using DevFlow.ClaudeLogin;

using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

namespace DevFlow.Reading;

/// <summary>
/// <c>GET /devflow/api/display</c>, what Dev flow offers the core's front page: how many things
/// need the caller and the first three of them, how many projects they have, and whether the
/// picture is stale or their GitHub link needs renewing. Read from the stored snapshot alone, as
/// <c>GET /devflow/api/waiting</c> is, so it answers well inside the core's deadline. Data about
/// Dev flow's own domain and nothing meant for display: the core decides what to show and how.
/// Pinned by contracts/display/devflow.json. See "What it serves" in devflow/README.md, and "What
/// a feature exposes for the front page" in Core/docs/core-architecture.md.
/// </summary>
public static class DisplayEndpoints
{
    public static IEndpointRouteBuilder MapDisplay(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/devflow/api/display", async (HttpContext context, [FromServices] WaitingStore store, [FromServices] ClaudeLogins logins) =>
                TypedResults.Ok(DisplayData.From(
                    await store.For(context.UserId(), context.RequestAborted),
                    await logins.Status(context.UserId(), context.RequestAborted))))
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .WithName("getDisplay")
            .WithSummary("What needs the caller, for the front page")
            .WithDescription("Read from what Dev flow stored and never from GitHub. needs: count, the count of GET /devflow/api/waiting, the number the menu says, and first, at most its first three items in the order Needs you draws them, each with kind, one of merge, waits, questions, decision, step, stopped, project_stopped, project_failing, budget, refused, setup, setup_stopped, setup_failed and merged_decision, a name and never words to show; title, as the code host or an agent gave it, or the repository's full name for an item of a whole project; project, the repository's name; feature, its feature's title, or null for an item of no feature or one whose feature the list does not name; and path, its page under Needs you, /devflow?item=<key>. projects, how many the caller has connected; stale, whether any project is stale or failing, as the waiting list says them; needs_relink, whether the caller's GitHub link has expired; and claude_login, where their Claude login stands, none, ok, due_soon or expired, as GET /devflow/api/claude-login says it. The core calls it with the user's token in the Authorization header. Without a valid token, 401 with an empty body.")
            .Produces(StatusCodes.Status401Unauthorized);

        return routes;
    }
}

/// <summary>What Dev flow offers the front page.</summary>
/// <param name="Needs">What needs the caller: the waiting list's count, the menu's number, and its
/// first items in the list's order.</param>
/// <param name="Projects">How many projects the caller has connected.</param>
/// <param name="Stale">Whether any project is stale or failing, by <see cref="WaitingStore"/>'s
/// rule.</param>
/// <param name="NeedsRelink">Whether GitHub stopped taking the caller's link.</param>
/// <param name="ClaudeLogin">Where the caller's Claude login stands.</param>
public sealed record DisplayData(DisplayNeeds Needs, int Projects, bool Stale, bool NeedsRelink, ClaudeLoginState ClaudeLogin)
{
    /// <summary>How many of the list's items Home is sent.</summary>
    public const int Shown = 3;

    /// <summary>The display data of a waiting list and the Claude login: the list's count, as the
    /// menu says it, and its first <see cref="Shown"/> items, as Needs you draws them. A login that
    /// is due is said apart, by its state, and never counted.</summary>
    public static DisplayData From(WaitingList list, ClaudeLoginStatus login)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(login);
        return new(
            new(list.Count, [.. NeedsYou.Of(list).Take(Shown)]),
            list.Projects.Count,
            list.Projects.Any(project => project.Stale || project.Failing),
            list.NeedsRelink,
            login.State);
    }
}

/// <summary>What needs the caller, for Home.</summary>
/// <param name="Count">The waiting list's <c>count</c>, the number the menu says.</param>
/// <param name="First">The list's first items, at most <see cref="DisplayData.Shown"/>, in its
/// order.</param>
public sealed record DisplayNeeds(int Count, IReadOnlyList<DisplayNeed> First);

/// <summary>One item that needs the caller, as data.</summary>
/// <param name="Kind">A name from <see cref="NeedKinds"/>, which the core writes the words for;
/// never words to show.</param>
/// <param name="Title">Its title as the code host or an agent gave it, or the repository's full name
/// for an item of a whole project.</param>
/// <param name="Project">The repository's name, as connected.</param>
/// <param name="Feature">Its feature's title, null for an item of no feature or one whose feature the
/// list does not name.</param>
/// <param name="Path">Its page under Needs you, <c>/devflow?item=&lt;key&gt;</c>.</param>
public sealed record DisplayNeed(string Kind, string Title, string Project, string? Feature, string Path);

/// <summary>The fixed list of kinds an item on Home can be, each a name the core knows. A new one
/// changes contracts/display/devflow.json and the core's <c>NeedKind</c> with it.</summary>
public static class NeedKinds
{
    /// <summary>A card or a feature that can be merged now.</summary>
    public const string Merge = "merge";

    /// <summary>A card or a feature that waits for the owner and cannot be merged now.</summary>
    public const string Waits = "waits";

    /// <summary>A card with questions to answer before it starts.</summary>
    public const string Questions = "questions";

    /// <summary>A decision of a card of a feature, to keep or send back.</summary>
    public const string Decision = "decision";

    /// <summary>One of the owner's own steps that can be done now.</summary>
    public const string Step = "step";

    /// <summary>A card or a feature that stopped.</summary>
    public const string Stopped = "stopped";

    /// <summary>A project stopped because something landed that Dev flow did not put there.</summary>
    public const string ProjectStopped = "project_stopped";

    /// <summary>A project whose cards cannot run.</summary>
    public const string ProjectFailing = "project_failing";

    /// <summary>A project whose runs reached its daily budget.</summary>
    public const string Budget = "budget";

    /// <summary>A card too thin to build.</summary>
    public const string Refused = "refused";

    /// <summary>A project's setup that waits for the owner.</summary>
    public const string Setup = "setup";

    /// <summary>A project's setup that stopped.</summary>
    public const string SetupStopped = "setup_stopped";

    /// <summary>A project whose setup failed its check.</summary>
    public const string SetupFailed = "setup_failed";

    /// <summary>A decision of a merged card on its own, to look at.</summary>
    public const string MergedDecision = "merged_decision";
}

/// <summary>
/// The items of a waiting list in the order Needs you draws them, each with the path of its page.
/// The same order and keys as <c>entries</c> in devflow/web/src/waiting.tsx, which the page draws
/// from: merges first, then questions, decisions, steps, what stopped, setup and decisions to look
/// at, oldest first within each, an item with no time last, and items of the same time as the list
/// gives them. The two change together.
/// </summary>
public static class NeedsYou
{
    private const int MergeRank = 0;
    private const int QuestionsRank = 1;
    private const int DecisionsRank = 2;
    private const int StepsRank = 3;
    private const int StoppedRank = 4;
    private const int SetupRank = 5;
    private const int LookRank = 6;

    /// <summary>Every item of <paramref name="list"/>, as Home is sent it, in the list's order.</summary>
    public static IReadOnlyList<DisplayNeed> Of(WaitingList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var features = FeatureTitles(list);
        string? FeatureOf(Guid project, int? number) =>
            number is { } known && features.TryGetValue((project, known), out var title) ? title : null;

        var all = new List<(int Rank, DateTimeOffset? At, DisplayNeed Need)>();
        void Add(int rank, DateTimeOffset? at, string kind, string title, string project, string? feature, string key) =>
            all.Add((rank, at, new(kind, title, project, feature, Path(key))));

        foreach (var card in list.Cards)
        {
            Add(MergeRank, card.ChangedAt, card.CanMerge ? NeedKinds.Merge : NeedKinds.Waits, card.Title, card.ProjectName, null, $"card/{card.ProjectId}/{card.Number}");
        }

        foreach (var feature in list.Features)
        {
            Add(MergeRank, feature.ChangedAt, feature.Merge is null ? NeedKinds.Waits : NeedKinds.Merge, feature.Title, feature.ProjectName, null, $"feature/{feature.ProjectId}/{feature.Number}");
        }

        foreach (var card in list.QuestionCards)
        {
            Add(QuestionsRank, card.ReadAt, NeedKinds.Questions, card.Title, card.ProjectName, card.Feature?.Title, $"questions/{card.ProjectId}/{card.Number}");
        }

        foreach (var decision in list.FeatureDecisions)
        {
            Add(DecisionsRank, decision.At, NeedKinds.Decision, HeadingOf(decision.Question, decision.Chosen), decision.ProjectName, decision.FeatureTitle, $"decision/{decision.ProjectId}/{decision.CardNumber}/{decision.RunId}/{decision.Position}");
        }

        foreach (var step in list.Steps)
        {
            Add(StepsRank, null, NeedKinds.Step, step.Title, step.ProjectName, FeatureOf(step.ProjectId, step.FeatureNumber), $"step/{step.ProjectId}/{step.Number}");
        }

        foreach (var stop in list.OwnItems.OfType<ProjectStoppedItem>())
        {
            Add(StoppedRank, stop.StoppedAt, NeedKinds.ProjectStopped, FullName(stop.Owner, stop.ProjectName), stop.ProjectName, null, $"stopped/{stop.ProjectId}");
        }

        foreach (var project in list.FailingProjects)
        {
            Add(StoppedRank, project.Since, NeedKinds.ProjectFailing, FullName(project.Owner, project.ProjectName), project.ProjectName, null, $"failing/{project.ProjectId}");
        }

        foreach (var item in list.OwnItems.OfType<BudgetReachedItem>())
        {
            Add(StoppedRank, null, NeedKinds.Budget, FullName(item.Owner, item.ProjectName), item.ProjectName, null, $"budget/{item.ProjectId}");
        }

        foreach (var card in list.StoppedCards)
        {
            Add(StoppedRank, card.StoppedAt, NeedKinds.Stopped, card.Title, card.ProjectName, FeatureOf(card.ProjectId, card.FeatureNumber), $"card/{card.ProjectId}/{card.Number}");
        }

        foreach (var feature in list.StoppedFeatures)
        {
            Add(StoppedRank, feature.StoppedAt, NeedKinds.Stopped, feature.Title, feature.ProjectName, null, $"stopped-feature/{feature.ProjectId}/{feature.Number}");
        }

        foreach (var card in list.RefusedCards)
        {
            Add(StoppedRank, card.RefusedAt, NeedKinds.Refused, card.Title, card.ProjectName, null, $"refused/{card.ProjectId}/{card.Number}");
        }

        foreach (var project in list.SetupRuns)
        {
            Add(SetupRank, project.ChangedAt, project.State == "stopped" ? NeedKinds.SetupStopped : NeedKinds.Setup, FullName(project.Owner, project.ProjectName), project.ProjectName, null, $"setup-run/{project.ProjectId}");
        }

        foreach (var project in list.SetupProjects)
        {
            Add(SetupRank, project.CheckedAt, NeedKinds.SetupFailed, FullName(project.Owner, project.ProjectName), project.ProjectName, null, $"setup-check/{project.ProjectId}");
        }

        foreach (var decision in list.Decisions)
        {
            Add(LookRank, decision.OpenedAt, NeedKinds.MergedDecision, HeadingOf(decision.Question, decision.Chosen), decision.ProjectName, null, $"decision/{decision.Id}");
        }

        // By the page's rule: the kind, then the time to the millisecond, as the page parses it,
        // then the list's own order, which a stable sort keeps.
        return [.. all
            .OrderBy(each => each.Rank)
            .ThenBy(each => each.At?.ToUnixTimeMilliseconds() ?? long.MaxValue)
            .Select(each => each.Need)];
    }

    /// <summary>The path of an item's page under Needs you, as <c>itemPath</c> in
    /// devflow/web/src/waiting.tsx writes it. A key holds ids, numbers and slashes alone, so it
    /// needs no escaping.</summary>
    public static string Path(string key) => $"/devflow?item={key}";

    // A decision is headed by its question, or by what was chosen for one stored before decisions
    // had one, as headingOf in devflow/web/src/decision.ts.
    private static string HeadingOf(string? question, string chosen) =>
        string.IsNullOrWhiteSpace(question) ? chosen : question;

    private static string FullName(string owner, string name) => $"{owner}/{name}";

    // The titles of the features the list names, by project and number, for the items that carry a
    // feature's number alone.
    private static Dictionary<(Guid Project, int Number), string> FeatureTitles(WaitingList list)
    {
        var titles = new Dictionary<(Guid Project, int Number), string>();
        foreach (var feature in list.Features)
        {
            titles.TryAdd((feature.ProjectId, feature.Number), feature.Title);
        }

        foreach (var decision in list.FeatureDecisions)
        {
            titles.TryAdd((decision.ProjectId, decision.FeatureNumber), decision.FeatureTitle);
        }

        foreach (var card in list.QuestionCards)
        {
            if (card.Feature is { } feature)
            {
                titles.TryAdd((card.ProjectId, feature.Number), feature.Title);
            }
        }

        foreach (var feature in list.StoppedFeatures)
        {
            titles.TryAdd((feature.ProjectId, feature.Number), feature.Title);
        }

        return titles;
    }
}