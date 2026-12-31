using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

using Agents.Calls;
using Agents.Settings;
using Agents.Tools;

using ModelContextProtocol;
using ModelContextProtocol.Server;

using PlatformAuth;

namespace Agents.Brain;

/// <summary>
/// Changing the brain's vocabulary and timeline, at <c>change</c>: making topics and named things
/// and linking topics, and recording an event. Nothing here changes what the brain says about the
/// owner, its items: those routes stay closed to agents. See "The brain" in agents/README.md.
/// </summary>
[McpServerToolType]
public sealed class BrainChangeTools
{
    /// <summary>The origin every event recorded through the MCP service carries, the service's
    /// name; the brain adds the key it came through as the source.</summary>
    public const string Origin = "agents";

    private static readonly string[] Actions = ["topic", "entity", "promote", "same", "separate", "broader", "related", "unlink", "retire"];

    private static readonly string[] Precisions = ["instant", "day", "month", "year"];

    [McpServerTool(Name = "brain_name", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Names and links things in the owner's brain, one action per call. action=topic makes a topic, a name and optionally a slug; action=entity makes a named thing, such as a project, a name and optionally a label. With a topic, by slug or id: promote makes a provisional topic canonical; same makes it another name for the other topic; separate makes such a name its own topic again; broader puts it under the other, broader topic; related relates it to the other; unlink ends every link between it and the other; retire takes a topic nothing is about, such as one a test made, out of every list, kept and back as soon as anything names it again, and is refused, saying what, while an entry, a link or another name is about it. Topics only, never items: what the brain says about the owner is not changed here.")]
    public static async Task<string> Name(
        PlatformServices services,
        AgentsSettings settings,
        [Description("topic, entity, promote, same, separate, broader, related, unlink or retire.")] string action,
        [Description("The name of the topic or named thing to make.")] string? name = null,
        [Description("The new topic's slug, lowercase letters, digits and hyphens; made from the name when left out.")] string? slug = null,
        [Description("The new named thing's label, such as project.")] string? label = null,
        [Description("The topic acted on, by slug or id.")] string? topic = null,
        [Description("The other topic, by slug or id: the one it is the same as, under, related to, or unlinked from.")] string? other = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var origin = settings.PublicOrigin;
        var what = action?.Trim().ToLowerInvariant();
        if (what is null || !Actions.Contains(what))
        {
            throw new McpException($"action is one of {string.Join(", ", Actions)}, not \"{action}\".");
        }

        if (what == "topic")
        {
            var body = new JsonObject { ["name"] = Required(name, "name", "the topic") };
            if (!string.IsNullOrWhiteSpace(slug))
            {
                body["slug"] = slug.Trim();
            }

            var made = await BrainCalls.Post(services, "/brain/api/topics", body, cancellationToken);
            return $"Made the topic {TopicText(made)}. Its page: {Answers.Link(origin, BrainCalls.TopicPath((string)made["slug"]!))}";
        }

        if (what == "entity")
        {
            var body = new JsonObject { ["name"] = Required(name, "name", "the named thing") };
            if (!string.IsNullOrWhiteSpace(label))
            {
                body["label"] = label.Trim();
            }

            var made = await BrainCalls.Post(services, "/brain/api/entities", body, cancellationToken);
            var labelled = (string?)made["label"] is { } l ? $", a {l}" : "";
            return $"Made the named thing \"{(string?)made["name"]}\"{labelled}, id {(string?)made["id"]}. Find what is about it with brain_search and entity. Find anything in the brain with Activity's search: {Answers.Link(origin, BrainCalls.ActivityPath)}";
        }

        var topics = (await BrainCalls.Read(services, "/brain/api/topics", cancellationToken)).AsArray().OfType<JsonNode>().ToList();
        var one = Find(topics, Required(topic, "topic", "the topic acted on"));
        var slugOf = (string)one["slug"]!;
        var id = (string)one["id"]!;
        var page = Answers.Link(origin, BrainCalls.TopicPath(slugOf));
        switch (what)
        {
            case "promote":
                {
                    var promoted = await BrainCalls.Post(services, $"/brain/api/topics/{id}/promote", null, cancellationToken);
                    return $"The topic {TopicText(promoted)} is canonical now. Its page: {page}";
                }

            case "separate":
                {
                    var separated = await BrainCalls.Post(services, $"/brain/api/topics/{id}/separate", null, cancellationToken);
                    return $"The topic {TopicText(separated)} is its own topic again. Its page: {page}";
                }

            case "retire":
                await BrainCalls.Done(services, $"/brain/api/topics/{id}/retire", cancellationToken);
                return $"Retired the topic {slugOf}, id {id}: it is left out of every list of topics and kept, marked as retired through this agent key, and comes back as soon as anything names {slugOf} again. Knowledge: {Answers.Link(origin, BrainCalls.KnowledgePath)}";
        }

        var two = Find(topics, Required(other, "other", "the other topic"));
        var otherSlug = (string)two["slug"]!;
        var otherId = (string)two["id"]!;
        switch (what)
        {
            case "same":
                await BrainCalls.Post(services, $"/brain/api/topics/{id}/same-as", new JsonObject { ["target_id"] = otherId }, cancellationToken);
                return $"{slugOf} is now another name for {otherSlug}: whatever names {slugOf} is read as {otherSlug}, and action=separate undoes it. Its page: {Answers.Link(origin, BrainCalls.TopicPath(otherSlug))}";
            case "broader":
                {
                    var relation = await BrainCalls.Post(services, $"/brain/api/topics/{id}/broader", new JsonObject { ["broader_id"] = otherId }, cancellationToken);
                    return $"{slugOf} is now under {otherSlug}, the relation {(string?)relation["id"]}. Its page: {page}";
                }

            case "related":
                {
                    var relation = await BrainCalls.Post(services, $"/brain/api/topics/{id}/related", new JsonObject { ["related_id"] = otherId }, cancellationToken);
                    return $"{slugOf} and {otherSlug} are now related, the relation {(string?)relation["id"]}. Its page: {page}";
                }

            default:
                return await Unlink(services, topics, one, two, page, cancellationToken);
        }
    }

    /// <summary>Ends every relation that holds between the two topics, either way round, each end
    /// read through its other names.</summary>
    private static async Task<string> Unlink(PlatformServices services, List<JsonNode> topics, JsonNode one, JsonNode two, string page, CancellationToken cancellationToken)
    {
        var resolves = topics.ToDictionary(t => (string)t["id"]!, t => (string)t["resolves_to"]!, StringComparer.Ordinal);
        string Resolved(JsonNode? id) => resolves.TryGetValue((string)id!, out var to) ? to : (string)id!;
        var a = (string)one["resolves_to"]!;
        var b = (string)two["resolves_to"]!;
        var relations = (await BrainCalls.Read(services, "/brain/api/topic-relations", cancellationToken)).AsArray().OfType<JsonNode>()
            .Where(r => (Resolved(r["from_topic"]) == a && Resolved(r["to_topic"]) == b) || (Resolved(r["from_topic"]) == b && Resolved(r["to_topic"]) == a))
            .ToList();
        var slugA = (string)one["slug"]!;
        var slugB = (string)two["slug"]!;
        if (relations.Count == 0)
        {
            throw new McpException($"No link holds between {slugA} and {slugB}. See the topics and their links with brain_search and what=topics.");
        }

        var text = new StringBuilder();
        foreach (var relation in relations)
        {
            var ended = await BrainCalls.Post(services, $"/brain/api/topic-relations/{(string)relation["id"]!}/end", null, cancellationToken);
            text.Append(CultureInfo.InvariantCulture, $"Ended the {((string?)ended["kind"])?.Replace('_', ' ')} relation {(string?)ended["id"]} between {slugA} and {slugB}; it stays in the brain's history.\n");
        }

        return text.Append(CultureInfo.InvariantCulture, $"Its page: {page}").ToString();
    }

    [McpServerTool(Name = "brain_record_event", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Records an event in the owner's brain: something that happened, such as him working on a topic in this chat, with readable evidence of it. The verb is one of exposed, opened, completed, saved, abandoned, skipped, rated, accepted, rejected, worked, recalled or forgot. It may be about one topic, by slug, made provisional when the brain has none, or one named thing, by name. The brain marks it for good as recorded through this agent key. It never changes what the brain says about him: that is his own.")]
    public static async Task<string> RecordEvent(
        PlatformServices services,
        AgentsSettings settings,
        [Description("What happened, one of the verbs above, such as worked.")] string verb,
        [Description("Readable text saying what happened and how it is known, at most 4000 characters.")] string evidence,
        [Description("The topic it is about, by slug.")] string? topic = null,
        [Description("The named thing it is about, by name, instead of a topic.")] string? entity = null,
        [Description("When it happened, such as 2026-12-20 or 2026-12-20T14:30:00Z; when it is recorded when left out.")] string? when = null,
        [Description("How precisely when is known: instant, the default, day, month or year.")] string? precision = null,
        [Description("A key of your own for this event, so that recording it again records it once; a new one when left out.")] string? key = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        if (!string.IsNullOrWhiteSpace(topic) && !string.IsNullOrWhiteSpace(entity))
        {
            throw new McpException("An event is about a topic or a named thing, at most one of them: leave out one.");
        }

        var body = new JsonObject
        {
            ["verb"] = Required(verb, "verb", "what happened"),
            ["origin"] = Origin,
            ["evidence"] = Required(evidence, "evidence", "what happened and how it is known"),
            ["payload"] = new JsonObject(),
            ["payload_version"] = 1,
            ["idempotency_key"] = string.IsNullOrWhiteSpace(key) ? Guid.NewGuid().ToString() : key.Trim(),
        };
        if (!string.IsNullOrWhiteSpace(topic))
        {
            body["topic"] = topic.Trim();
        }

        if (!string.IsNullOrWhiteSpace(entity))
        {
            body["entity"] = entity.Trim();
        }

        if (!string.IsNullOrWhiteSpace(when))
        {
            if (!DateTimeOffset.TryParse(when.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
            {
                throw new McpException($"\"{when}\" is no time: give one such as 2026-12-20 or 2026-12-20T14:30:00Z.");
            }

            body["occurred_at"] = at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(precision))
        {
            if (!Precisions.Contains(precision.Trim()))
            {
                throw new McpException($"precision is one of {string.Join(", ", Precisions)}, not \"{precision}\".");
            }

            body["occurred_precision"] = precision.Trim();
        }

        var recorded = await BrainCalls.Post(services, "/brain/api/events", body, cancellationToken);
        var text = new StringBuilder();
        text.Append("Recorded in the brain, for good: an event is never changed or removed.\n");
        text.Append(BrainCalls.Event(recorded)).Append('\n');
        if ((string?)recorded["source"] is { } source && source.StartsWith(BrainCalls.AgentSource, StringComparison.Ordinal))
        {
            text.Append(CultureInfo.InvariantCulture, $"It says it came through an agent: its source is {source}, the id of this agent key, so the owner can tell it from what he recorded himself.\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"Activity: {Answers.Link(settings.PublicOrigin, BrainCalls.ActivityPath)}");
        return text.ToString();
    }

    /// <summary><paramref name="value"/>, trimmed.</summary>
    /// <exception cref="McpException">It is missing.</exception>
    private static string Required(string? value, string parameter, string what) =>
        string.IsNullOrWhiteSpace(value) ? throw new McpException($"Give {parameter}, {what}.") : value.Trim();

    /// <summary>The topic <paramref name="given"/> names, by its id or its slug.</summary>
    /// <exception cref="McpException">The brain has none by it.</exception>
    private static JsonNode Find(List<JsonNode> topics, string given)
    {
        var found = topics.FirstOrDefault(t => string.Equals((string?)t["id"], given, StringComparison.OrdinalIgnoreCase)
            || string.Equals((string?)t["slug"], given, StringComparison.Ordinal));
        return found ?? throw new McpException($"The brain has no topic \"{given}\". Make it with action=topic, or see the topics with brain_search and what=topics.");
    }

    private static string TopicText(JsonNode topic) =>
        $"{(string?)topic["slug"]} ({(string?)topic["name"]}), {(string?)topic["state"]}, id {(string?)topic["id"]}";
}