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
/// running, sending back, answering, and marking done. Each tool is marked so Claude Code asks him on every call, and each calls only Dev flow's
/// routes that take an everything token, which check it as from the page and write on GitHub as the
/// owner's linked account, never as the app. What protects the owner, the trusted accounts and the
/// paths that wait for him among it, has no tool and no route. See "Dev flow" in agents/README.md.
/// </summary>
[McpServerToolType]
public sealed class DevflowEverythingTools
{
    private const string ProjectHelp = "The project, by its name, owner/name or id; left out when the owner has only one.";

    private static readonly string[] RunActions = ["start", "now", "by_schedule", "again", "stop", "stop_now"];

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
    [Description("Answers for the owner, only with what he said in this chat; he is asked to approve every call. Without run, answers a card's questions, which devflow_waiting and devflow_card list: answers holds one for each question, in their order, each either accept true, his yes to the reader's recommendation, or text, his own answer, exactly as he gave it. They are posted on the card's issue as his account, and the card is queued to be built with them. With run and position, number is a feature and the decision at that position of that run's report, as devflow_card shows it, is answered fine as it is, kept in Dev flow alone.")]
    public static async Task<string> Answer(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The card's issue number; for a decision, the feature's.")] int number,
        [Description("For a card's questions: one per question, in their order, each {\"accept\": true} or {\"text\": \"his own answer\"}.")] GivenAnswer[]? answers = null,
        [Description("For a decision: the id of the run whose report holds it.")] string? run = null,
        [Description("For a decision: its position among that report's decisions, from 0.")] int? position = null,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var found = await FindProject(services, project, cancellationToken);
        var origin = settings.PublicOrigin;
        if (Decision(run, position) is { } decision)
        {
            var feature = string.Create(CultureInfo.InvariantCulture, $"/devflow/api/projects/{found.Id}/features/{number}");
            await Write(services, HttpMethod.Post, string.Create(CultureInfo.InvariantCulture, $"{feature}/decisions/{decision.Run}/{decision.Position}/fine"), null, cancellationToken);
            return string.Create(CultureInfo.InvariantCulture,
                $"Answered decision {decision.Position} of run {decision.Run} of feature #{number} fine as it is, in Dev flow alone. In the app: {Answers.Link(origin, FeaturePath(found.Id, number))}");
        }

        if (answers is not { Length: > 0 })
        {
            throw new McpException("A card's questions need answers, one for each, in their order: {\"accept\": true} or {\"text\": \"...\"}.");
        }

        var card = Each(await Read(services, "/devflow/api/waiting", cancellationToken), "question_cards")
            .FirstOrDefault(each => (string?)each["project_id"] == found.Id && (int?)each["number"] == number)
            ?? throw new McpException(string.Create(CultureInfo.InvariantCulture,
                $"#{number} of {found.FullName} has no questions waiting for the owner, as Dev flow last read it; devflow_waiting lists those that do."));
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
        text.Append(CultureInfo.InvariantCulture, $"Answered #{number} of {found.FullName}'s questions, posted on its issue as the owner's account; it is queued to be built with them.\n");
        for (var i = 0; i < Math.Min(questions.Count, answers.Length); i++)
        {
            var said = answers[i].Accept == true ? $"{Said((string?)questions[i]["recommendation"])} (recommended)" : Said(answers[i].Text);
            text.Append(CultureInfo.InvariantCulture, $"- {Said((string?)questions[i]["question"])}: {said}\n");
        }

        text.Append("In the app: ").Append(Answers.Link(origin, CardPath(found.Id, number)));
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

    /// <summary>The decision named by a run and a position, or null when neither is given.</summary>
    private static (Guid Run, int Position)? Decision(string? run, int? position) => (run, position) switch
    {
        (null, null) => null,
        ({ } id, { } at) when Guid.TryParse(id, out var parsed) && at >= 0 => (parsed, at),
        _ => throw new McpException("A decision needs both run, the id of the run whose report holds it, and position, from 0, as devflow_card shows them."),
    };

    private static IEnumerable<JsonNode> Each(JsonNode? node, string key) => (node?[key] as JsonArray ?? []).OfType<JsonNode>();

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