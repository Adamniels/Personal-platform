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
/// Changing what the brain says about the owner, its items, at <c>everything</c>, so Claude Code
/// asks him on every call. The text stored is a parameter of the call, sent to the brain exactly
/// as given and never composed here, so the question he answers shows what will be stored. What he
/// approves is his own, <c>asserted</c>, and the brain marks it for good with the agent key's id.
/// See "The brain" in agents/README.md and "Through an agent" in Brain/docs/trust-model.md.
/// </summary>
[McpServerToolType]
public sealed class BrainItemTools
{
    private static readonly string[] Actions = ["add", "edit", "replace", "confirm", "retire", "restore"];

    // The kinds a text of the owner's makes: a level and a focus are set on a topic, with text the
    // brain writes, so they are not added here.
    private static readonly string[] Kinds = ["profile", "rule", "state", "history", "decision"];

    private static readonly string[] Categories = ["identity", "goals", "values", "interests", "preferences", "working_style"];

    private static readonly string[] Precisions = ["instant", "day", "month", "year"];

    [McpServerTool(Name = "brain_change_item", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Everything)]
    [Description("Changes what the owner's brain says about him, one action per call, and only once he has asked for it in this chat: he is asked to approve every call, and what he approves is his own, as if he typed it in the app. action=add stores text as a new entry of a kind: profile, with a category; rule, how to work with him, which stands until he retires it; state, what is going on now; history, something that happened, with when; or decision, with its reasoning. action=edit corrects an entry's text, keeping its old version. action=replace replaces a decision with a newer one, by. action=confirm says a claim still holds; retire puts an entry away; restore brings a retired one back. The text is stored exactly as you give it: write it whole, the words he approved, never a summary. Something he says in the chat, such as be more concise, stays for this chat only unless he asks for it to be a rule. The brain marks everything changed here, for good, as having come through this agent key.")]
    public static async Task<string> ChangeItem(
        PlatformServices services,
        AgentsSettings settings,
        [Description("add, edit, replace, confirm, retire or restore.")] string action,
        [Description("The entry acted on, by id, for every action but add.")] string? item = null,
        [Description("For add: profile, rule, state, history or decision.")] string? kind = null,
        [Description("For add and edit: the text stored, exactly as given, whole, the words the owner approved. Nothing is added to it, cut from it or rewritten.")] string? text = null,
        [Description("For a profile entry: identity, goals, values, interests, preferences or working_style. With edit, it moves the entry to that category.")] string? category = null,
        [Description("For add, the topics it is about, by slug, each one the brain has. Not for a rule, which is global.")] string[]? topics = null,
        [Description("For add, the named things it is about, by name, made when the brain has none. Not for a rule.")] string[]? entities = null,
        [Description("For a decision: why it was made, stored exactly as given.")] string? reasoning = null,
        [Description("For history, required, and a decision: when it happened, such as 2026-11-01 or 2026-11-01T14:30:00Z.")] string? when = null,
        [Description("How precisely when is known: instant, the default, day, month or year.")] string? precision = null,
        [Description("For replace: the newer decision, by id, that replaces this one.")] string? by = null,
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

        if (what == "add")
        {
            var made = await BrainCalls.Post(services, "/brain/api/items", NewEntry(kind, text, category, topics, entities, reasoning, when, precision), cancellationToken);
            return Answer("Stored in the brain as his own, asserted, as if he typed it in the app", made, origin);
        }

        var id = Id(item, "item", "the entry acted on");
        switch (what)
        {
            case "edit":
                {
                    var content = Whole(text);
                    var old = await BrainCalls.Read(services, $"/brain/api/items/{id}", cancellationToken);
                    var body = new JsonObject { ["kind"] = (string?)old["kind"], ["content"] = content };
                    if (category is not null)
                    {
                        body["category"] = Category(category);
                    }

                    var edited = await BrainCalls.Post(services, $"/brain/api/items/{id}/edit", body, cancellationToken);
                    return Answer($"Corrected; the old version, {id}, stays in the entry's history, superseded, and the new one is his own, asserted", edited, origin);
                }

            case "replace":
                {
                    var newer = Id(by, "by", "the newer decision that replaces it");
                    var replaced = await BrainCalls.Post(services, $"/brain/api/items/{id}/replace", new JsonObject { ["replaced_by"] = newer }, cancellationToken);
                    return Answer($"Replaced by the decision {newer}; this one stays readable, superseded", replaced, origin);
                }

            case "confirm":
                return Answer("Confirmed: he says it still holds", await BrainCalls.Post(services, $"/brain/api/items/{id}/confirm", null, cancellationToken), origin);
            case "retire":
                return Answer("Retired: it no longer applies, stays readable, and can be restored", await BrainCalls.Post(services, $"/brain/api/items/{id}/retire", null, cancellationToken), origin);
            default:
                return Answer("Restored: it applies again", await BrainCalls.Post(services, $"/brain/api/items/{id}/restore", null, cancellationToken), origin);
        }
    }

    /// <summary>The body of a new entry, as <c>POST /brain/api/items</c> takes it.</summary>
    /// <exception cref="McpException">Something its kind needs is missing or not one of its
    /// values.</exception>
    private static JsonObject NewEntry(string? kind, string? text, string? category, string[]? topics, string[]? entities, string? reasoning, string? when, string? precision)
    {
        var which = kind?.Trim().ToLowerInvariant();
        if (which is null || !Kinds.Contains(which))
        {
            throw new McpException($"kind is one of {string.Join(", ", Kinds)}, not \"{kind}\".");
        }

        var body = new JsonObject { ["kind"] = which, ["content"] = Whole(text) };
        if (which == "profile")
        {
            body["category"] = Category(category ?? throw new McpException($"Give category for a profile entry, one of {string.Join(", ", Categories)}."));
        }

        if (which != "rule")
        {
            if (topics is { Length: > 0 })
            {
                body["topics"] = new JsonArray([.. topics.Select(t => (JsonNode)t.Trim())]);
            }

            if (entities is { Length: > 0 })
            {
                body["entities"] = new JsonArray([.. entities.Select(e => (JsonNode)e.Trim())]);
            }
        }

        if (which == "decision")
        {
            body["details"] = new JsonObject
            {
                ["reasoning"] = string.IsNullOrWhiteSpace(reasoning) ? throw new McpException("Give reasoning for a decision, why it was made, in the words he approved.") : reasoning,
            };
        }

        if (which == "history" && string.IsNullOrWhiteSpace(when))
        {
            throw new McpException("Give when for a history entry, when it happened, such as 2026-11-01.");
        }

        if (!string.IsNullOrWhiteSpace(when))
        {
            if (!DateTimeOffset.TryParse(when.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
            {
                throw new McpException($"\"{when}\" is no time: give one such as 2026-11-01 or 2026-11-01T14:30:00Z.");
            }

            body["occurred_at"] = at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            var how = string.IsNullOrWhiteSpace(precision) ? "instant" : precision.Trim();
            if (!Precisions.Contains(how))
            {
                throw new McpException($"precision is one of {string.Join(", ", Precisions)}, not \"{precision}\".");
            }

            body["occurred_precision"] = how;
        }

        return body;
    }

    /// <summary>The text to store, exactly as given: never trimmed or rewritten here, so what is
    /// stored is what the question showed. The brain drops surrounding whitespace itself.</summary>
    /// <exception cref="McpException">There is none.</exception>
    private static string Whole(string? text) =>
        string.IsNullOrWhiteSpace(text) ? throw new McpException("Give text, the whole text to store, in the words he approved.") : text;

    private static string Category(string category)
    {
        var which = category.Trim().ToLowerInvariant();
        return Categories.Contains(which)
            ? which
            : throw new McpException($"category is one of {string.Join(", ", Categories)}, not \"{category}\".");
    }

    private static string Id(string? value, string parameter, string what)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new McpException($"Give {parameter}, {what}, by id: find it with brain_search.");
        }

        return Guid.TryParse(value.Trim(), out var id)
            ? id.ToString()
            : throw new McpException($"{parameter} is an entry's id, such as one brain_search gives, not \"{value}\".");
    }

    /// <summary>What was done, the entry as the brain now holds it, and the mark it carries.</summary>
    private static string Answer(string done, JsonNode item, string origin)
    {
        var text = new StringBuilder();
        text.Append(done).Append(".\n");
        text.Append(BrainCalls.Item(item, origin)).Append('\n');
        if ((string?)item["agent_key_id"] is { } key)
        {
            text.Append(CultureInfo.InvariantCulture, $"It is marked for good as having come through an agent, the key {key}, so the owner can find and retire all that came through it.");
        }
        else
        {
            text.Append("The owner made it in the app; the change through this agent is marked on its event.");
        }

        return text.ToString();
    }
}