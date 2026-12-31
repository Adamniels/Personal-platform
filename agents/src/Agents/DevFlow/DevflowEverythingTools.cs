using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using Agents.Calls;
using Agents.Settings;
using Agents.Tools;

using ModelContextProtocol;
using ModelContextProtocol.Server;

using PlatformAuth;

using static Agents.DevFlow.DevflowCalls;

namespace Agents.DevFlow;

/// <summary>
/// Changing Dev flow where the owner is asked every time, at <c>everything</c>: starting and
/// running, sending back, answering, marking done, merging, and the schedule, the models and the
/// budgets. Each tool is marked so Claude Code asks him on every call, and each calls only Dev flow's
/// routes that take an everything token, which check it as from the page and write on GitHub as the
/// owner's linked account, never as the app. What protects the owner, the trusted accounts and the
/// paths that wait for him among it, has no tool and no route. See "Dev flow" in agents/README.md.
/// </summary>
[McpServerToolType]
public sealed class DevflowEverythingTools
{
    private const string ProjectHelp = "The project, by its name, owner/name or id; left out when the owner has only one.";

    private static readonly string[] RunActions = ["start", "now", "by_schedule", "again", "stop", "stop_now"];

    private static readonly string[] RunsBy = ["always", "schedule"];

    /// <summary>The least and the most memory per worker Dev flow takes, in whole gigabytes, as
    /// its <c>worker-memory</c> route checks them.</summary>
    private const int WorkerMemoryLeast = 1;

    private const int WorkerMemoryMost = 16;

    [McpServerTool(Name = "devflow_run", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Everything)]
    [Description("Starts, runs or stops Dev flow's work, only when the owner asked for it in this chat; he is asked to approve every call. action=start puts the pick-up label on an issue, a feature's parent or a card on its own, on GitHub as the owner's account, so Dev flow picks it up, as Start on the board does. action=now runs a card on its own or a whole feature now, outside the project's schedules, as Run now does; action=by_schedule takes that back. action=again runs a card or a feature the owner stopped again, from where it stopped. action=stop stops one run under way, by its id, which devflow_card and devflow_board show. action=stop_now pauses the project and stops every run of it under way. Dev flow refuses what the page would not offer; read devflow_card or devflow_board first.")]
    public static async Task<string> Run(
        PlatformServices services,
        AgentsSettings settings,
        [Description("start, now, by_schedule, again, stop or stop_now.")] string action,
        [Description("The issue's number on GitHub, a card's or a feature's parent's, for start, now, by_schedule and again.")] int? number = null,
        [Description("For stop: the run's id.")] string? run = null,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var what = RunActions.FirstOrDefault(each => string.Equals(each, action?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException($"action is one of {string.Join(", ", RunActions)}, not {Said(action)}.");
        var found = await FindProject(services, project, cancellationToken);
        var origin = settings.PublicOrigin;
        var path = $"/devflow/api/projects/{found.Id}";
        switch (what)
        {
            case "stop":
                {
                    var id = Guid.TryParse(run, out var parsed) ? parsed : throw new McpException("stop needs run, the id of the run to stop, as devflow_card shows it.");
                    await Write(services, HttpMethod.Post, $"{path}/runs/{id}/stop", null, cancellationToken);
                    return $"Asked run {id} of {found.FullName} to stop: its worker ends it within about 15 seconds, keeps what it pushed, and it is recorded as stopped by the owner. In the app: {Answers.Link(origin, ProjectPath(found.Id))}";
                }

            case "stop_now":
                {
                    var (_, body) = await Change(services, HttpMethod.Post, $"{path}/stop-now", null, cancellationToken);
                    var stopped = body?["stopped"] is JsonValue count ? (int)count : 0;
                    return string.Create(CultureInfo.InvariantCulture,
                        $"Paused {found.FullName} and asked {Plural(stopped, "run")} of it under way to stop; nothing new of it starts until it is continued, with devflow_pause. In the app: {Answers.Link(origin, ProjectPath(found.Id))}");
                }
        }

        var given = number ?? throw new McpException($"{what} needs number, the card's or the feature's issue number.");
        if (what == "start")
        {
            await Write(services, HttpMethod.Post, string.Create(CultureInfo.InvariantCulture, $"{path}/board/{given}/start"), new JsonObject(), cancellationToken);
            return string.Create(CultureInfo.InvariantCulture,
                $"Started #{given} of {found.FullName}: put the pick-up label on it on GitHub as the owner's account, so Dev flow picks it up on its next read. In the app: {Answers.Link(origin, ProjectPath(found.Id))}");
        }

        var target = await Target(services, found, given, cancellationToken);
        switch (what)
        {
            case "now":
                await Write(services, HttpMethod.Post, $"{target.Path}/run-now", null, cancellationToken);
                return $"{target.Name} runs now, outside {found.FullName}'s schedules, until it has nothing left to run; a pause still holds it. In the app: {target.Link(origin)}";
            case "by_schedule":
                await Write(services, HttpMethod.Delete, $"{target.Path}/run-now", null, cancellationToken);
                return $"{target.Name} keeps to {found.FullName}'s schedules again; a run under way finishes. In the app: {target.Link(origin)}";
            default:
                await Write(services, HttpMethod.Post, $"{target.Path}/run-again", null, cancellationToken);
                return $"{target.Name}, which the owner stopped, runs again from where it stopped. In the app: {target.Link(origin)}";
        }
    }

    [McpServerTool(Name = "devflow_send_back", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Everything)]
    [Description("Sends a card, a whole feature or one of a feature's decisions back with a comment, only when the owner asked for it in this chat; he is asked to approve every call. The comment is posted on GitHub as the owner's own account, exactly as given, so write it whole, in the words he approved. A card that waits for him gets a fix run with it; a card that stopped runs again with it; a card that landed in an open feature is built again on a new branch. A feature that waits for him gets a fix of the whole feature. With run and position, number is a feature and the decision at that position of that run's report, as devflow_card shows them, is sent back: its card is built again with the decision quoted and the comment.")]
    public static async Task<string> SendBack(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The card's or the feature's issue number; for a decision, the feature's.")] int number,
        [Description("What the owner wants changed, posted as his, exactly as given: 1 to 10,000 characters.")] string comment,
        [Description("For a decision: the id of the run whose report holds it.")] string? run = null,
        [Description("For a decision: its position among that report's decisions, from 0.")] int? position = null,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var found = await FindProject(services, project, cancellationToken);
        var body = new JsonObject { ["comment"] = comment };
        if (Decision(run, position) is { } decision)
        {
            var feature = string.Create(CultureInfo.InvariantCulture, $"/devflow/api/projects/{found.Id}/features/{number}");
            await Write(services, HttpMethod.Post, string.Create(CultureInfo.InvariantCulture, $"{feature}/decisions/{decision.Run}/{decision.Position}/send-back"), body, cancellationToken);
            return string.Create(CultureInfo.InvariantCulture,
                $"Sent decision {decision.Position} of run {decision.Run} of feature #{number} back: posted on its card's issue as the owner's account, the decision quoted with the comment, so the card is built again on a new branch. In the app: {Answers.Link(settings.PublicOrigin, FeaturePath(found.Id, number))}");
        }

        var target = await Target(services, found, number, cancellationToken);
        await Write(services, HttpMethod.Post, $"{target.Path}/send-back", body, cancellationToken);
        return $"Sent {target.Name} back: the comment is posted on GitHub as the owner's account, and Dev flow takes it on its next read of {found.FullName}. In the app: {target.Link(settings.PublicOrigin)}";
    }

    [McpServerTool(Name = "devflow_answer", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Everything)]
    [Description("Answers for the owner, only with what he said in this chat; he is asked to approve every call. Without run, answers a card's questions, which devflow_waiting and devflow_card list: answers holds one for each question, in their order, each either accept true, his yes to the reader's recommendation, or text, his own answer, exactly as he gave it. They are posted on the card's issue as his account, and the card is queued to be built with them. With run and position, number is a feature and the decision at that position of that run's report, as devflow_card shows it, is answered fine as it is, kept in Dev flow alone. With decision alone, the id of a decision of a merged card as devflow_waiting lists it under Decisions to look at, it is answered on its issue: comment, his words exactly as given, or when he gave none \"Looked at it: the decision stands.\", is posted on the issue and the issue closed, both as his account, so it leaves Needs you. Answering never sends anything back; a fix is a new card.")]
    public static async Task<string> Answer(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The card's issue number; for a feature's decision, the feature's; left out for a merged card's decision.")] int? number = null,
        [Description("For a card's questions: one per question, in their order, each {\"accept\": true} or {\"text\": \"his own answer\"}.")] GivenAnswer[]? answers = null,
        [Description("For a feature's decision: the id of the run whose report holds it.")] string? run = null,
        [Description("For a feature's decision: its position among that report's decisions, from 0.")] int? position = null,
        [Description("For a merged card's decision: its id, as devflow_waiting lists it.")] string? decision = null,
        [Description("For a merged card's decision: what the owner said, posted as his on its issue, exactly as given, at most 10,000 characters; left out when he said nothing more.")] string? comment = null,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var origin = settings.PublicOrigin;
        if (decision is not null)
        {
            return await AnswerIssued(services, decision, comment, number is not null || answers is not null || run is not null || position is not null, cancellationToken);
        }

        var found = await FindProject(services, project, cancellationToken);
        if (number is not { } given)
        {
            throw new McpException("devflow_answer needs number, the card's or the feature's issue number, or decision, a merged card's decision as devflow_waiting lists it.");
        }

        if (Decision(run, position) is { } chosen)
        {
            var feature = string.Create(CultureInfo.InvariantCulture, $"/devflow/api/projects/{found.Id}/features/{given}");
            await Write(services, HttpMethod.Post, string.Create(CultureInfo.InvariantCulture, $"{feature}/decisions/{chosen.Run}/{chosen.Position}/fine"), null, cancellationToken);
            return string.Create(CultureInfo.InvariantCulture,
                $"Answered decision {chosen.Position} of run {chosen.Run} of feature #{given} fine as it is, in Dev flow alone. In the app: {Answers.Link(origin, FeaturePath(found.Id, given))}");
        }

        if (answers is not { Length: > 0 })
        {
            throw new McpException("A card's questions need answers, one for each, in their order: {\"accept\": true} or {\"text\": \"...\"}.");
        }

        var card = Each(await Read(services, "/devflow/api/waiting", cancellationToken), "question_cards")
            .FirstOrDefault(each => (string?)each["project_id"] == found.Id && (int?)each["number"] == given)
            ?? throw new McpException(string.Create(CultureInfo.InvariantCulture,
                $"#{given} of {found.FullName} has no questions waiting for the owner, as Dev flow last read it; devflow_waiting lists those that do."));
        var questions = Each(card, "questions").ToList();
        var body = new JsonObject
        {
            ["reading_id"] = (string?)card["reading_id"],
            ["answers"] = new JsonArray([.. answers.Select(given => (JsonNode)(given.Accept == true
                ? new JsonObject { ["accept"] = true }
                : new JsonObject { ["text"] = given.Text }))]),
        };
        await Write(services, HttpMethod.Post, $"/devflow/api/cards/{(string?)card["id"]}/answers", body, cancellationToken);

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Answered #{given} of {found.FullName}'s questions, posted on its issue as the owner's account; it is queued to be built with them.\n");
        for (var i = 0; i < Math.Min(questions.Count, answers.Length); i++)
        {
            var said = answers[i].Accept == true ? $"{Said((string?)questions[i]["recommendation"])} (recommended)" : Said(answers[i].Text);
            text.Append(CultureInfo.InvariantCulture, $"- {Said((string?)questions[i]["question"])}: {said}\n");
        }

        text.Append("In the app: ").Append(Answers.Link(origin, CardPath(found.Id, given)));
        return text.ToString();
    }

    [McpServerTool(Name = "devflow_mark_done", Destructive = false, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Everything)]
    [Description("Marks an issue done, as Done on the board does, only when the owner asked for it in this chat; he is asked to approve every call: it closes the issue on GitHub as completed, as the owner's account. The board offers it for the owner's own steps; Dev flow refuses it where the board does not offer it.")]
    public static async Task<string> MarkDone(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The issue's number on GitHub.")] int number,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var found = await FindProject(services, project, cancellationToken);
        await Write(services, HttpMethod.Post, string.Create(CultureInfo.InvariantCulture, $"/devflow/api/projects/{found.Id}/board/{number}/done"), new JsonObject(), cancellationToken);
        return string.Create(CultureInfo.InvariantCulture,
            $"Marked #{number} of {found.FullName} done: closed it on GitHub as completed, as the owner's account. In the app: {Answers.Link(settings.PublicOrigin, ProjectPath(found.Id))}");
    }

#pragma warning disable CA1707 // head_commit, as the card #669 and Dev flow's merge routes name it, so the question Claude Code asks says which commit.
    [McpServerTool(Name = "devflow_merge", Destructive = true, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Everything)]
    [Description("Merges a card's pull request, or a whole feature into its default branch, through Dev flow's own merge, as the Merge button does, as the owner's GitHub account. Before calling it, show the owner what it merges and ask him: for a card, the merge devflow_card shows for it, its pull request, the branch it merges into and its head_commit; for a feature, the merge confirmation devflow_card shows for it, the branch it merges into, its head_commit, its review's verdict and the decisions left unanswered. Pass the head_commit he was shown, whole, never one you looked up again after he said yes. Dev flow's own checks decide: it refuses when the head has moved from that commit, when CI or anything else that must pass has not passed on it, or when the project is stopped; then show him again.")]
    public static async Task<string> Merge(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The card's or the feature's issue number.")] int number,
        [Description("The whole commit the owner was shown, the head_commit devflow_card gives for the card or the feature.")] string head_commit,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
#pragma warning restore CA1707
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(head_commit))
        {
            throw new McpException("devflow_merge needs head_commit, the commit the owner was shown.");
        }

        var found = await FindProject(services, project, cancellationToken);
        var target = await Target(services, found, number, cancellationToken);
        await Write(services, HttpMethod.Post, $"{target.Path}/merge", new JsonObject { ["head_commit"] = head_commit }, cancellationToken);
        var into = target.Feature ? "into its default branch" : "into its base";
        return $"Merged {target.Name} {into} at {head_commit}, through Dev flow as the owner's GitHub account. Dev flow reads {found.FullName} again, so it shows as done within moments. In the app: {target.Link(settings.PublicOrigin)}";
    }

    [McpServerTool(Name = "devflow_change_settings", Destructive = false, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Everything)]
    [Description("Changes when a Dev flow project runs, the models it uses, its budgets and the memory each of its workers is given, only when the owner asked for it in this chat; he is asked to approve every call. Nothing else: its labels, trusted accounts, what waits for him and every other setting stay as they are, on the settings page alone. Give only what changes; the rest is kept as devflow_settings shows it. when is always or schedule; schedules, when given, replaces the project's whole list of windows. The models are opus, sonnet or haiku; budget is the most one run may cost, 1 to 100 US dollars; tokens is the daily token budget, 1,000,000 to 10,000,000,000 in whole millions, 0 for off; cap is the daily cap on the owner's API key, 1 to 1000 US dollars, 0 for off, and only while the project runs on the key; memory is the memory per worker, 1 to 16 whole gigabytes, which its setup worker is given too.")]
    public static async Task<string> ChangeSettings(
        PlatformServices services,
        AgentsSettings settings,
        [Description(ProjectHelp)] string? project = null,
        [Description("When it runs: always, or schedule to run only inside its windows that are on.")] string? when = null,
        [Description("The project's whole list of windows, replacing it: each with name, days (mon to sun), from and to as HH:MM, and active; the id of a window kept, as devflow_settings shows it.")] Window[]? schedules = null,
        [Description("The model that reads cards: opus, sonnet or haiku.")] string? reading = null,
        [Description("The model that builds cards: opus, sonnet or haiku.")] string? building = null,
        [Description("The model that reviews cards: opus, sonnet or haiku.")] string? reviewing = null,
        [Description("The most one run may cost, 1 to 100 whole US dollars.")] int? budget = null,
        [Description("The tokens the project's runs may use in a day, in whole millions from 1,000,000; 0 for off.")] long? tokens = null,
        [Description("The daily cap on the owner's API key, 1 to 1000 whole US dollars; 0 for off.")] int? cap = null,
        [Description("The memory each of the project's workers is given, its setup worker's too, 1 to 16 whole gigabytes.")] int? memory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        if (memory is < WorkerMemoryLeast or > WorkerMemoryMost)
        {
            throw new McpException(string.Create(CultureInfo.InvariantCulture, $"memory is 1 to 16 whole gigabytes, not {memory}."));
        }

        var found = await FindProject(services, project, cancellationToken);
        var path = $"/devflow/api/projects/{found.Id}";
        var runChanges = new (string Field, JsonNode? Value)[]
        {
            ("model_reading", reading), ("model_building", building), ("model_reviewing", reviewing),
            ("run_budget_usd", budget), ("daily_token_budget", tokens is { } t ? (t == 0 ? null : t) : null), ("api_daily_usd", cap is { } c ? (c == 0 ? null : c) : null),
        };
        var given = new[] { reading is not null, building is not null, reviewing is not null, budget is not null, tokens is not null, cap is not null };
        if (when is null && schedules is null && !given.Any(each => each) && memory is null)
        {
            throw new McpException("Nothing to change: give when, schedules, a model, budget, tokens, cap or memory.");
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Changed {found.FullName} in Dev flow:\n");
        if (when is not null || schedules is not null)
        {
            var current = await Read(services, $"{path}/schedules", cancellationToken);
            var by = when?.Trim().ToLowerInvariant() ?? (string?)current["runs_by"];
            if (by is null || !RunsBy.Contains(by))
            {
                throw new McpException($"when is always or schedule, not {Said(when)}.");
            }

            var windows = schedules is null
                ? (JsonArray)current["schedules"]!.DeepClone()
                : new JsonArray([.. schedules.Select(window => (JsonNode)Body(window))]);
            var (_, saved) = await Change(services, HttpMethod.Put, $"{path}/schedules", new JsonObject { ["runs_by"] = by, ["schedules"] = windows }, cancellationToken);
            text.Append(CultureInfo.InvariantCulture, $"- It runs {(by == "always" ? "always" : "by schedule")}, with {Plural(Each(saved, "schedules").Count(), "window")}");
            foreach (var window in Each(saved, "schedules"))
            {
                text.Append(CultureInfo.InvariantCulture, $"; {Said((string?)window["name"])} {string.Join(" ", Each(window, "days").Select(day => (string?)day))} {(string?)window["from"]} to {(string?)window["to"]}{((bool?)window["active"] == true ? "" : ", off")}");
            }

            text.Append(".\n");
        }

        if (given.Any(each => each))
        {
            var stored = await Read(services, $"{path}/settings", cancellationToken);
            var body = new JsonObject();
            for (var i = 0; i < runChanges.Length; i++)
            {
                var (field, value) = runChanges[i];
                body[field] = given[i] ? value?.DeepClone() : stored[field]?.DeepClone();
            }

            var (_, saved) = await Change(services, HttpMethod.Put, $"{path}/run-settings", body, cancellationToken);
            for (var i = 0; i < runChanges.Length; i++)
            {
                if (given[i])
                {
                    var field = runChanges[i].Field;
                    text.Append(CultureInfo.InvariantCulture, $"- {field}: {Shown(stored[field])} to {Shown(saved?[field])}.\n");
                }
            }
        }

        if (memory is { } gigabytes)
        {
            var before = (await Read(services, $"{path}/settings", cancellationToken))["worker_memory_gb"];
            var (_, saved) = await Change(services, HttpMethod.Put, $"{path}/worker-memory", new JsonObject { ["worker_memory_gb"] = gigabytes }, cancellationToken);
            text.Append(CultureInfo.InvariantCulture, $"- Memory per worker: {Shown(before)} GB to {Shown(saved?["worker_memory_gb"])} GB.\n");
        }

        text.Append("In the app: ").Append(Answers.Link(settings.PublicOrigin, SettingsPath(found.Id)));
        return text.ToString();
    }

    /// <summary>A card or a feature of the project, by its number, and its routes' path.</summary>
    private sealed record Acted(string Path, string Name, bool Feature, string Page)
    {
        public string Link(string origin) => Answers.Link(origin, Page);
    }

    /// <summary>The card, or else the feature, the number is in the project, as Dev flow last read
    /// it, so each tool takes one number for either, as <c>devflow_card</c> does.</summary>
    private static async Task<Acted> Target(PlatformServices services, Project project, int number, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"/devflow/api/projects/{project.Id}");
        var card = string.Create(CultureInfo.InvariantCulture, $"{path}/cards/{number}");
        if (await ReadOrNone(services, card, cancellationToken) is not null)
        {
            return new Acted(card, string.Create(CultureInfo.InvariantCulture, $"card #{number}"), false, CardPath(project.Id, number));
        }

        var feature = string.Create(CultureInfo.InvariantCulture, $"{path}/features/{number}");
        if (await ReadOrNone(services, feature, cancellationToken) is not null)
        {
            return new Acted(feature, string.Create(CultureInfo.InvariantCulture, $"feature #{number}"), true, FeaturePath(project.Id, number));
        }

        throw new McpException(string.Create(CultureInfo.InvariantCulture, $"{project.FullName} has no card or feature #{number} in Dev flow; devflow_board lists them."));
    }

    /// <summary>A merged card's decision answered on its issue, by its id as
    /// <c>devflow_waiting</c> lists it: found on Dev flow's list first, so an id that is not open
    /// there is refused without asking Dev flow to write, then answered through its route, which
    /// posts the comment and closes the issue as the owner's account.</summary>
    private static async Task<string> AnswerIssued(PlatformServices services, string decision, string? comment, bool more, CancellationToken cancellationToken)
    {
        if (more)
        {
            throw new McpException("A merged card's decision is answered by decision alone, with comment; leave out number, answers, run and position.");
        }

        if (!Guid.TryParse(decision, out var id))
        {
            throw new McpException($"decision is the id of a decision as devflow_waiting lists it, not {Said(decision)}.");
        }

        var item = Each(await Read(services, "/devflow/api/waiting", cancellationToken), "decisions")
            .FirstOrDefault(each => Guid.TryParse((string?)each["id"], out var listed) && listed == id)
            ?? throw new McpException($"Decision {id} is not one waiting for the owner, as Dev flow last read it; devflow_waiting lists those under Decisions to look at.");
        var body = new JsonObject();
        if (comment is not null)
        {
            body["comment"] = comment;
        }

        await Write(services, HttpMethod.Post, $"/devflow/api/decisions/{id}/answer", body, cancellationToken);
        var posted = string.IsNullOrWhiteSpace(comment) ? "\"Looked at it: the decision stands.\"" : "the owner's comment";
        return string.Create(CultureInfo.InvariantCulture,
            $"Answered the decision on card #{(int?)item["card_number"]} of {(string?)item["owner"]}/{(string?)item["project_name"]}, chose {Said((string?)item["chosen"])}: posted {posted} on its issue and closed its issue #{(int?)item["issue_number"]}, both as the owner's account, so it has left Needs you. Nothing is sent back; a fix is a new card. Its issue: {(string?)item["issue_url"]}");
    }

    /// <summary>The decision named by a run and a position, or null when neither is given.</summary>
    private static (Guid Run, int Position)? Decision(string? run, int? position) => (run, position) switch
    {
        (null, null) => null,
        ({ } id, { } at) when Guid.TryParse(id, out var parsed) && at >= 0 => (parsed, at),
        _ => throw new McpException("A decision needs both run, the id of the run whose report holds it, and position, from 0, as devflow_card shows them."),
    };

    private static IEnumerable<JsonNode> Each(JsonNode? node, string key) => (node?[key] as JsonArray ?? []).OfType<JsonNode>();

    private static string Shown(JsonNode? value) => value is null ? "off" : value.ToJsonString().Trim('"');

    private static JsonObject Body(Window window)
    {
        var body = new JsonObject
        {
            ["name"] = window.Name,
            ["days"] = new JsonArray([.. (window.Days ?? []).Select(day => (JsonNode?)day)]),
            ["from"] = window.From,
            ["to"] = window.To,
            ["active"] = window.Active ?? true,
        };
        if (window.Id is not null)
        {
            body["id"] = window.Id;
        }

        return body;
    }
}

/// <summary>One answer to a card's question: the reader's recommendation accepted, or the owner's
/// own text, never both.</summary>
public sealed record GivenAnswer
{
    /// <summary>True for the owner's yes to the recommendation.</summary>
    [JsonPropertyName("accept")]
    public bool? Accept { get; init; }

    /// <summary>The owner's own answer, exactly as he gave it.</summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }
}

/// <summary>One window of a project's schedules, as Dev flow's schedules take it.</summary>
public sealed record Window
{
    /// <summary>The id of a window kept; left out for a new one.</summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>mon to sun.</summary>
    [JsonPropertyName("days")]
    public IReadOnlyList<string>? Days { get; init; }

    /// <summary>HH:MM.</summary>
    [JsonPropertyName("from")]
    public string? From { get; init; }

    /// <summary>HH:MM; earlier than from ends the next day.</summary>
    [JsonPropertyName("to")]
    public string? To { get; init; }

    [JsonPropertyName("active")]
    public bool? Active { get; init; }
}