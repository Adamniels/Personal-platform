using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

using Agents.Calls;
using Agents.Settings;
using Agents.Tools;

using ModelContextProtocol;
using ModelContextProtocol.Server;

using PlatformAuth;

using static Agents.DevFlow.DevflowCalls;

namespace Agents.DevFlow;

/// <summary>
/// Changing Dev flow by Claude Code's normal rules, at <c>change</c>: pausing everything or one
/// project and continuing it, holding and releasing a card or a feature, its priority, marking it
/// for the owner's review, and reading a project again. Each calls only Dev flow's routes that take
/// a change token, and the board's actions write on GitHub as the owner's linked account, as the
/// board's buttons do. See "Dev flow" in agents/README.md.
/// </summary>
[McpServerToolType]
public sealed class DevflowChangeTools
{
    private const string ProjectHelp = "The project, by its name, owner/name or id; left out when the owner has only one.";

    private const string NumberHelp = "The issue's number on GitHub: a card's, or a feature's parent's for the whole feature.";

    /// <summary>What <c>devflow_prioritise</c> takes, as Dev flow's board does.</summary>
    private static readonly string[] Priorities = ["high", "normal", "low"];

    [McpServerTool(Name = "devflow_pause", Destructive = false, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Pauses Dev flow, or continues it, as the Pause buttons do. With a project, that project alone; without one, every project of the owner's at once, laid over each project's own pause. While paused, no new run of it starts; a run under way finishes. paused false continues: continuing everything leaves a project paused on its own still paused, and continuing a project leaves it waiting while everything is paused. Pausing what is paused, or continuing what runs, changes nothing.")]
    public static async Task<string> Pause(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The project to pause or continue, by its name, owner/name or id; left out to pause or continue every project at once.")] string? project = null,
        [Description("true to pause, false to continue.")] bool paused = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var origin = settings.PublicOrigin;
        var body = new JsonObject { ["paused"] = paused };
        var text = new StringBuilder();
        if (string.IsNullOrWhiteSpace(project))
        {
            await Write(services, HttpMethod.Put, "/devflow/api/paused", body, cancellationToken);
            text.Append(paused
                ? "Paused every project of the owner's in Dev flow: nothing new starts in any of them until it is continued; a run under way finishes."
                : "Continued every project of the owner's in Dev flow.");
            if (!paused)
            {
                var still = (await Read(services, "/devflow/api/projects", cancellationToken))["projects"]!.AsArray()
                    .Where(p => p?["paused_at"] is not null)
                    .Select(p => $"{(string)p!["owner"]!}/{(string)p["name"]!}")
                    .ToList();
                if (still.Count > 0)
                {
                    text.Append(" Still paused on their own: ").Append(string.Join(", ", still)).Append('.');
                }
            }

            text.Append(" In the app: ").Append(Answers.Link(origin, ProjectsPath));
            return text.ToString();
        }

        var found = await FindProject(services, project, cancellationToken);
        await Write(services, HttpMethod.Put, $"/devflow/api/projects/{found.Id}/paused", body, cancellationToken);
        text.Append(paused
            ? $"Paused {found.FullName} in Dev flow: no new run of it starts until it is continued; a run under way finishes."
            : $"Continued {found.FullName} in Dev flow.");
        if (!paused && (await Read(services, "/devflow/api/paused", cancellationToken))["paused"] is JsonValue all && (bool)all)
        {
            text.Append(" Everything is still paused, so nothing of it starts until everything is continued too.");
        }

        text.Append(" In the app: ").Append(Answers.Link(origin, ProjectPath(found.Id)));
        return text.ToString();
    }

    [McpServerTool(Name = "devflow_hold", Destructive = false, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Holds a card or a whole feature, or releases it, as Hold and Release on the board do: it puts the project's hold label on its issue on GitHub, or takes it off, as the owner's own GitHub account. A held card is not started until it is released. Dev flow refuses what the board does not offer it now, such as holding what is held; read devflow_board or devflow_card first.")]
    public static Task<string> Hold(
        PlatformServices services,
        AgentsSettings settings,
        [Description(NumberHelp)] int number,
        [Description(ProjectHelp)] string? project = null,
        [Description("true to hold, false to release.")] bool hold = true,
        CancellationToken cancellationToken = default) =>
        Act(services, settings, project, number, hold ? "hold" : "release", null,
            hold ? "Held" : "Released", hold ? "It is not started until it is released." : "It may be started again.", cancellationToken);

    [McpServerTool(Name = "devflow_prioritise", Destructive = false, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Sets a card's or a feature's priority, as Priority on the board does: high puts the label priority: high on its issue on GitHub, low puts priority: low on, each taking the other off, and normal takes both off, as the owner's own GitHub account. Dev flow starts high before normal, and normal before low.")]
    public static Task<string> Prioritise(
        PlatformServices services,
        AgentsSettings settings,
        [Description(NumberHelp)] int number,
        [Description("high, normal or low.")] string priority,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        var given = Priorities.FirstOrDefault(each => string.Equals(each, priority?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException($"A priority is high, normal or low, not {Said(priority)}.");

        return Act(services, settings, project, number, "priority", new JsonObject { ["priority"] = given },
            "Set the priority of", $"It is {given} now.", cancellationToken);
    }

    [McpServerTool(Name = "devflow_mark_for_review", Destructive = false, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Marks a card or a whole feature for the owner's review, or takes the mark off, as For my review on the board does: it puts the project's review label on its issue on GitHub, or takes it off, as the owner's own GitHub account. A marked card's pull request waits for the owner before it merges, where the project's settings say so.")]
    public static Task<string> MarkForReview(
        PlatformServices services,
        AgentsSettings settings,
        [Description(NumberHelp)] int number,
        [Description(ProjectHelp)] string? project = null,
        [Description("true to mark it for the owner's review, false to take the mark off.")] bool review = true,
        CancellationToken cancellationToken = default) =>
        Act(services, settings, project, number, review ? "review" : "unreview", null,
            review ? "Marked for the owner's review" : "Took the owner's review off", review ? "Its pull request waits for the owner where the project's settings say so." : "It merges by the project's settings alone.", cancellationToken);

    [McpServerTool(Name = "devflow_refresh", Destructive = false, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Reads a Dev flow project from GitHub again now, as Refresh on the page does, so the board, the cards and what waits show what GitHub has: a label or a comment just put on, for one. Waits up to 10 seconds for the read.")]
    public static async Task<string> Refresh(
        PlatformServices services,
        AgentsSettings settings,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var found = await FindProject(services, project, cancellationToken);
        var status = await Write(services, HttpMethod.Post, $"/devflow/api/projects/{found.Id}/refresh", null, cancellationToken);
        var said = status == HttpStatusCode.Accepted
            ? $"Dev flow is still reading {found.FullName} from GitHub after 10 seconds; it goes on, and devflow_board shows it once done."
            : $"Dev flow read {found.FullName} from GitHub again; devflow_board and devflow_waiting say whether GitHub answered.";
        return $"{said} In the app: {Answers.Link(settings.PublicOrigin, ProjectPath(found.Id))}";
    }

    /// <summary>One of the board's actions on <paramref name="number"/>, through Dev flow's route,
    /// which checks it against what the board offers and writes it as the owner.</summary>
    private static async Task<string> Act(PlatformServices services, AgentsSettings settings, string? project, int number, string action, JsonObject? body, string done, string after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var found = await FindProject(services, project, cancellationToken);
        await Write(services, HttpMethod.Post, string.Create(CultureInfo.InvariantCulture, $"/devflow/api/projects/{found.Id}/board/{number}/{action}"), body ?? [], cancellationToken);
        return string.Create(CultureInfo.InvariantCulture,
            $"{done} #{number} of {found.FullName}, on GitHub as the owner's account. {after} Dev flow reads the project again, so the board shows it within moments. In the app: {Answers.Link(settings.PublicOrigin, ProjectPath(found.Id))}");
    }

    /// <summary>A change on Dev flow, its status when it answers 2xx.</summary>
    /// <exception cref="McpException">Dev flow refused it; the message says why.</exception>
    private static async Task<HttpStatusCode> Write(PlatformServices services, HttpMethod method, string path, JsonNode? body, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        using var response = await services.Send(PlatformService.DevFlow, request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new McpException(await Why(response, cancellationToken));
        }

        return response.StatusCode;
    }
}