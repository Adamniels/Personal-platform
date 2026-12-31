using DevFlow.Api;
using DevFlow.ClaudeLogin;
using DevFlow.Jobs;
using DevFlow.Settings;

using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Reading;

/// <summary>
/// <c>GET /devflow/api/display</c>, what Dev flow offers the core's front page: how many things
/// need the caller and the first three of them, how many projects they have, and whether the
/// picture is stale or their GitHub link needs renewing, what every worker does, and what happened
/// since yesterday and how many cards were done each day of the week. Read from the stored snapshot alone, as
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

        routes.MapGet("/devflow/api/display", async (HttpContext context, [FromServices] WaitingStore store, [FromServices] ClaudeLogins logins, [FromServices] UserDb database, [FromServices] WorkerImage image, [FromServices] TimeProvider time) =>
            {
                // Held first only in the fake mode, and only for an account a browser test asked
                // to be answered late; in the GitHub mode there is nothing to hold.
                if (context.RequestServices.GetService<FakeDisplayDelays>() is { } delays)
                {
                    await delays.Hold(context.UserId(), context.RequestAborted);
                }

                // The list, the workers, the login and what happened are read at once, each in its own transaction,
                // so the answer takes the longest of them rather than their sum: the core waits for it
                // 500 ms by default. The workers wait for the list only to name what a free one says
                // waits for the owner.
                var list = store.For(context.UserId(), context.RequestAborted);
                var workers = WorkerStates.For(database, context.UserId(), image.Name, time.GetUtcNow(), DisplayData.WaitingOf(list), context.RequestAborted);
                var login = logins.Status(context.UserId(), context.RequestAborted);
                var happened = WhatHappened.For(database, context.UserId(), time.GetUtcNow(), context.RequestAborted);
                await Task.WhenAll(list, workers, login, happened);
                var (recent, week) = await happened;
                return TypedResults.Ok(DisplayData.From(await list, await login, await workers, recent, week));
            })
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .WithName("getDisplay")
            .WithSummary("What needs the caller, for the front page")
            .WithDescription("Read from what Dev flow stored and never from GitHub. needs: count, the count of GET /devflow/api/waiting, the number the menu says, and first, at most its first three items in the order Needs you draws them, each with kind, one of merge, waits, questions, decision, step, stopped, project_stopped, project_failing, budget, refused, setup, setup_stopped, setup_failed and merged_decision, a name and never words to show; title, as the code host or an agent gave it, or the repository's full name for an item of a whole project; project, the repository's name; feature, its feature's title, or null for an item of no feature or one whose feature the list does not name; and path, its page under Needs you, /devflow?item=<key>. projects, how many the caller has connected; stale, whether any project is stale or failing, as the waiting list says them; needs_relink, whether the caller's GitHub link has expired; and claude_login, where their Claude login stands, none, ok, due_soon or expired, as GET /devflow/api/claude-login says it. workers: each project of the caller's, in the order they were connected, with project, the repository's name, path, its board, next, how many of its cards come next, queued, reviewing or fixing with no run under way, and rows, one per wanted worker slot, the setup's, a trial's and a copy's left out, and one per worker slot lent to a copy, those free or on hold for the same reason as one, problems first, then working, on hold and free: state, working, free, on_hold or problem; count, how many workers the row is; reason, on hold all_paused, paused, schedule, budget, usage_limit, api_cap, no_claude_login, claude_login_expired, stopped, unwatched, cannot_run, setup, checking, rebuild, starting or trying, its place lent to the caller's copy of the feature in title until it closes, and with a problem not_heard or not_started, null otherwise; doing, working reading, building, checking, reviewing, fixing or joining_changes, null otherwise; title, working the card's or the feature's title, null for a check or a setup's run, free the title of the project's first card or feature that waits for the caller or null; feature, working on a card of a feature its title, null otherwise; since, working when the run started, not_heard when the worker was last heard from or null; until, when a hold ends by itself, or null; both RFC 3339 in the offset of the caller's time zone; and path, where it is acted on. recent: what happened since midnight at the start of yesterday in the caller's zone, newest first, at most five: kind, cards_merged, one per feature and day, or per project and day for cards on their own, feature_merged, feature_approved or card_stopped; count, how many cards were merged, 1 for every other kind; title, the feature's title, the card's for card_stopped, null for cards merged on their own; project, the repository's name; at, when, the newest merge of a cards_merged, RFC 3339 in the offset of the caller's zone; and path, the feature's page, the card's, or the project's board. A card is merged when it lands in its feature's branch or, on its own, in the default branch; the owner's own steps are none. week: the last seven days in the caller's zone, oldest first and today last, each with day, as 2026-12-27, and cards, how many were merged on it, 0 for a day with none. Names, titles, times and numbers, never words to show. The core calls it with the user's token in the Authorization header. Without a valid token, 401 with an empty body.")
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
/// <param name="Workers">Each project's workers, by <see cref="WorkerStates"/>, in the order the
/// projects were connected.</param>
/// <param name="Recent">What happened since yesterday, newest first, by
/// <see cref="WhatHappened"/>.</param>
/// <param name="Week">The cards done on each of the last seven days, today last.</param>
public sealed record DisplayData(DisplayNeeds Needs, int Projects, bool Stale, bool NeedsRelink, ClaudeLoginState ClaudeLogin, IReadOnlyList<DisplayProject> Workers, IReadOnlyList<DisplayHappening> Recent, IReadOnlyList<DisplayDay> Week)
{
    /// <summary>How many of the list's items Home is sent.</summary>
    public const int Shown = 3;

    /// <summary>The display data of a waiting list, the Claude login and each project's workers:
    /// the list's count, as the menu says it, and its first <see cref="Shown"/> items, as Needs you
    /// draws them. A login that is due is said apart, by its state, and never counted.</summary>
    public static DisplayData From(WaitingList list, ClaudeLoginStatus login, IReadOnlyList<ProjectWorkers> workers, IReadOnlyList<DisplayHappening> recent, IReadOnlyList<DisplayDay> week)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(workers);
        ArgumentNullException.ThrowIfNull(recent);
        ArgumentNullException.ThrowIfNull(week);
        return new(
            new(list.Count, [.. NeedsYou.Of(list).Take(Shown)]),
            list.Projects.Count,
            list.Projects.Any(project => project.Stale || project.Failing),
            list.NeedsRelink,
            login.State,
            [.. workers.Select(DisplayProject.Of)],
            recent,
            week);
    }

    /// <summary>Each project's first item that waits for the owner, a card's or a feature's, its
    /// title and page, in Needs you's order: what a free worker says waits for him.</summary>
    public static IReadOnlyDictionary<Guid, (string Title, string Path)> WaitingOf(WaitingList list)
    {
        var first = new Dictionary<Guid, (string Title, string Path)>();
        foreach (var (project, need) in NeedsYou.WithProjects(list))
        {
            if (!NeedKinds.OfAProject(need.Kind))
            {
                first.TryAdd(project, (need.Title, need.Path));
            }
        }

        return first;
    }

    /// <summary><see cref="WaitingOf(WaitingList)"/> of the list once it is read.</summary>
    public static async Task<IReadOnlyDictionary<Guid, (string Title, string Path)>> WaitingOf(Task<WaitingList> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return WaitingOf(await list);
    }
}

/// <summary>A project's box on Home: its name, its board, how many cards are next, and its
/// workers.</summary>
/// <param name="Project">The repository's name.</param>
/// <param name="Path">Its board, <c>/devflow/projects/&lt;id&gt;</c>.</param>
/// <param name="Next">How many of its cards come next: queued, reviewing or fixing, with no run
/// under way.</param>
/// <param name="Rows">Its workers, one row per wanted worker slot, the setup's and a trial's left
/// out, those idle for the same reason together: problems first, then working, on hold and
/// free.</param>
public sealed record DisplayProject(string Project, string Path, int Next, IReadOnlyList<DisplayWorker> Rows)
{
    /// <summary>The box of a project's workers' states.</summary>
    public static DisplayProject Of(ProjectWorkers project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var rows = new List<DisplayWorker>();
        foreach (var slot in project.Slots
                     .Where(slot => (slot.Wanted || slot.Lent) && slot.Kind == Placements.WorkerSlots.Worker)
                     .OrderBy(slot => Rank(slot.Doing.State)))
        {
            var row = DisplayWorker.Of(project.ProjectId, slot.Doing);
            var idle = row.State is WorkerStateNames.Free or WorkerStateNames.OnHold;
            var same = idle ? rows.FindIndex(each => each with { Count = 1 } == row) : -1;
            if (same >= 0)
            {
                rows[same] = rows[same] with { Count = rows[same].Count + 1 };
            }
            else
            {
                rows.Add(row);
            }
        }

        return new(project.Name, Projects(project.ProjectId), project.Next, rows);
    }

    /// <summary>A project's board.</summary>
    public static string Projects(Guid projectId) => $"/devflow/projects/{projectId}";

    private static int Rank(string state) => state switch
    {
        WorkerStateNames.Problem => 0,
        WorkerStateNames.Working => 1,
        WorkerStateNames.OnHold => 2,
        _ => 3,
    };
}

/// <summary>One row of a project's workers on Home, as data: names of its state and reason, its
/// times in RFC 3339 in the user's zone's offset, and titles; never words to show.</summary>
/// <param name="State">One of <see cref="WorkerStateNames"/>.</param>
/// <param name="Count">How many workers the row is, more than one only for those idle for the same
/// reason.</param>
/// <param name="Reason">One of <see cref="WorkerReasons"/> on hold or with a problem, else null.</param>
/// <param name="Doing">One of <see cref="WorkerDoings"/> when working, else null.</param>
/// <param name="Title">The card's or the feature's title when working, null for a check or a
/// setup's run; when free, the title of the project's first item that waits for the owner, or
/// null.</param>
/// <param name="Feature">The feature's title when working on a card of one, else null.</param>
/// <param name="Since">When its run started, working; when it was last heard from, not heard,
/// null when never; else null.</param>
/// <param name="Until">When a hold ends by itself, else null.</param>
/// <param name="Path">Where it is acted on: its run on Running now, the item that waits, the
/// schedules or the budget in the project's settings, the Projects page for the Claude login,
/// Running now for everything paused, or the project's Workers tab.</param>
public sealed record DisplayWorker(string State, int Count, string? Reason, string? Doing, string? Title, string? Feature, DateTimeOffset? Since, DateTimeOffset? Until, string Path)
{
    /// <summary>The row of one worker's state in a project.</summary>
    public static DisplayWorker Of(Guid projectId, WorkerDoing doing)
    {
        ArgumentNullException.ThrowIfNull(doing);
        var project = DisplayProject.Projects(projectId);
        var path = doing.State switch
        {
            WorkerStateNames.Working => "/devflow/running",
            WorkerStateNames.Free => doing.Waiting ?? $"{project}/workers",
            WorkerStateNames.OnHold => doing.Reason switch
            {
                WorkerReasons.Schedule => $"{project}/settings#settings-schedules",
                WorkerReasons.Budget or WorkerReasons.UsageLimit or WorkerReasons.ApiCap => $"{project}/settings#usage",
                WorkerReasons.NoClaudeLogin or WorkerReasons.ClaudeLoginExpired => "/devflow/projects",
                WorkerReasons.AllPaused => "/devflow/running",
                _ => $"{project}/workers",
            },
            _ => $"{project}/workers",
        };
        return new(doing.State, 1, doing.Reason, doing.Doing, doing.Title, doing.Feature, doing.Since, doing.Until, path);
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

    /// <summary>Whether an item of <paramref name="kind"/> is about a whole project, its title the
    /// repository's full name, rather than about a card or a feature.</summary>
    public static bool OfAProject(string kind) => kind is ProjectStopped or ProjectFailing or Budget or Setup or SetupStopped or SetupFailed;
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
    public static IReadOnlyList<DisplayNeed> Of(WaitingList list) => [.. WithProjects(list).Select(each => each.Need)];

    /// <summary>Every item of <paramref name="list"/>, as <see cref="Of"/> gives them, each with the id
    /// of its project.</summary>
    public static IReadOnlyList<(Guid Project, DisplayNeed Need)> WithProjects(WaitingList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var features = FeatureTitles(list);
        string? FeatureOf(Guid project, int? number) =>
            number is { } known && features.TryGetValue((project, known), out var title) ? title : null;

        var all = new List<(int Rank, DateTimeOffset? At, Guid Project, DisplayNeed Need)>();
        void Add(int rank, DateTimeOffset? at, Guid projectId, string kind, string title, string project, string? feature, string key) =>
            all.Add((rank, at, projectId, new(kind, title, project, feature, Path(key))));

        foreach (var card in list.Cards)
        {
            Add(MergeRank, card.ChangedAt, card.ProjectId, card.CanMerge ? NeedKinds.Merge : NeedKinds.Waits, card.Title, card.ProjectName, null, $"card/{card.ProjectId}/{card.Number}");
        }

        foreach (var feature in list.Features)
        {
            Add(MergeRank, feature.ChangedAt, feature.ProjectId, feature.Merge is null ? NeedKinds.Waits : NeedKinds.Merge, feature.Title, feature.ProjectName, null, $"feature/{feature.ProjectId}/{feature.Number}");
        }

        foreach (var card in list.QuestionCards)
        {
            Add(QuestionsRank, card.ReadAt, card.ProjectId, NeedKinds.Questions, card.Title, card.ProjectName, card.Feature?.Title, $"questions/{card.ProjectId}/{card.Number}");
        }

        foreach (var decision in list.FeatureDecisions)
        {
            Add(DecisionsRank, decision.At, decision.ProjectId, NeedKinds.Decision, HeadingOf(decision.Question, decision.Chosen), decision.ProjectName, decision.FeatureTitle, $"decision/{decision.ProjectId}/{decision.CardNumber}/{decision.RunId}/{decision.Position}");
        }

        foreach (var step in list.Steps)
        {
            Add(StepsRank, null, step.ProjectId, NeedKinds.Step, step.Title, step.ProjectName, FeatureOf(step.ProjectId, step.FeatureNumber), $"step/{step.ProjectId}/{step.Number}");
        }

        foreach (var stop in list.OwnItems.OfType<ProjectStoppedItem>())
        {
            Add(StoppedRank, stop.StoppedAt, stop.ProjectId, NeedKinds.ProjectStopped, FullName(stop.Owner, stop.ProjectName), stop.ProjectName, null, $"stopped/{stop.ProjectId}");
        }

        foreach (var project in list.FailingProjects)
        {
            Add(StoppedRank, project.Since, project.ProjectId, NeedKinds.ProjectFailing, FullName(project.Owner, project.ProjectName), project.ProjectName, null, $"failing/{project.ProjectId}");
        }

        foreach (var item in list.OwnItems.OfType<BudgetReachedItem>())
        {
            Add(StoppedRank, null, item.ProjectId, NeedKinds.Budget, FullName(item.Owner, item.ProjectName), item.ProjectName, null, $"budget/{item.ProjectId}");
        }

        foreach (var card in list.StoppedCards)
        {
            Add(StoppedRank, card.StoppedAt, card.ProjectId, NeedKinds.Stopped, card.Title, card.ProjectName, FeatureOf(card.ProjectId, card.FeatureNumber), $"card/{card.ProjectId}/{card.Number}");
        }

        foreach (var feature in list.StoppedFeatures)
        {
            Add(StoppedRank, feature.StoppedAt, feature.ProjectId, NeedKinds.Stopped, feature.Title, feature.ProjectName, null, $"stopped-feature/{feature.ProjectId}/{feature.Number}");
        }

        foreach (var card in list.RefusedCards)
        {
            Add(StoppedRank, card.RefusedAt, card.ProjectId, NeedKinds.Refused, card.Title, card.ProjectName, null, $"refused/{card.ProjectId}/{card.Number}");
        }

        foreach (var project in list.SetupRuns)
        {
            Add(SetupRank, project.ChangedAt, project.ProjectId, project.State == "stopped" ? NeedKinds.SetupStopped : NeedKinds.Setup, FullName(project.Owner, project.ProjectName), project.ProjectName, null, $"setup-run/{project.ProjectId}");
        }

        foreach (var project in list.SetupProjects)
        {
            Add(SetupRank, project.CheckedAt, project.ProjectId, NeedKinds.SetupFailed, FullName(project.Owner, project.ProjectName), project.ProjectName, null, $"setup-check/{project.ProjectId}");
        }

        foreach (var decision in list.Decisions)
        {
            Add(LookRank, decision.OpenedAt, decision.ProjectId, NeedKinds.MergedDecision, HeadingOf(decision.Question, decision.Chosen), decision.ProjectName, null, $"decision/{decision.Id}");
        }

        // By the page's rule: the kind, then the time to the millisecond, as the page parses it,
        // then the list's own order, which a stable sort keeps.
        return [.. all
            .OrderBy(each => each.Rank)
            .ThenBy(each => each.At?.ToUnixTimeMilliseconds() ?? long.MaxValue)
            .Select(each => (each.Project, each.Need))];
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