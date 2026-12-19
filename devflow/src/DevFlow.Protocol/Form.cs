using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;

namespace DevFlow.Protocol;

/// <summary>
/// What an agent's answer is read by, the developer's <see cref="Report"/> and the reviewer's
/// <see cref="ReviewVerdict"/> alike: a fixed form whose JSON Schema is written from its type, and
/// which is read into that type with a missing, unknown, null or mistyped field refused, since
/// .NET can write a JSON Schema but not validate against one.
/// </summary>
internal static class Form
{
    /// <summary>How a form is written and read: snake case, every constructor parameter required,
    /// no field the type does not have, no null where the type has none.</summary>
    public static JsonSerializerOptions Json { get; } = CreateJson();

    /// <summary>The JSON Schema of <typeparamref name="T"/>, written with <see cref="Json"/>: every
    /// object closed, every field required, and nothing nullable that the type does not declare
    /// nullable, under <paramref name="title"/>; such a field is still required, written as null.
    /// It says draft-07, since Claude Code's <c>--json-schema</c> refuses any draft it does not
    /// know, 2020-12 among them ("no schema with key or ref"), and fails before the agent starts;
    /// the keywords the exporter writes here mean the same in both.</summary>
    public static JsonObject Schema<T>(string title)
    {
        var schema = JsonSchemaExporter.GetJsonSchemaAsNode(Json, typeof(T), new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
        }).AsObject();
        var document = new JsonObject
        {
            ["$schema"] = "http://json-schema.org/draft-07/schema#",
            ["title"] = title,
        };
        foreach (var (name, value) in schema)
        {
            document[name] = value?.DeepClone();
        }

        return document;
    }

    /// <summary>Reads <paramref name="answer"/> as a <typeparamref name="T"/>, its rules beyond the
    /// schema's left to the caller. False, with <paramref name="error"/> saying what is wrong, when
    /// it is not an object, or a field is missing, unknown, null or of another type.</summary>
    public static bool TryRead<T>(JsonElement answer, string what, [NotNullWhen(true)] out T? read, [NotNullWhen(false)] out string? error)
        where T : class
    {
        read = null;
        if (answer.ValueKind != JsonValueKind.Object)
        {
            error = $"the {what} is not a JSON object";
            return false;
        }

        try
        {
            read = answer.Deserialize<T>(Json);
        }
        catch (JsonException e)
        {
            // System.Text.Json names the field by its path, and says what it found.
            error = e.Path is { Length: > 1 } path ? $"{path[2..]}: {Plain(e.Message)}" : Plain(e.Message);
            return false;
        }

        if (read is null)
        {
            error = $"the {what} is null";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// The first reply in <paramref name="replies"/> whose <c>to</c> is not a label's form, as an
    /// error, or null when none is; a reply at a place in <paramref name="old"/>, one stored before
    /// replies named labels, is not held to it.
    /// </summary>
    public static string? ReplyProblem(IReadOnlyList<ReportReply> replies, IReadOnlyDictionary<int, string> old)
    {
        if (replies.Contains(null))
        {
            return "replies: holds a null";
        }

        for (var at = 0; at < replies.Count; at++)
        {
            if (!old.ContainsKey(at) && !ReportReply.IsLabel(replies[at].To))
            {
                return $"replies: \"{replies[at].To}\" is not a label; `to` names one the brief gave, such as B1, N1, C1 or F1";
            }
        }

        return null;
    }

    /// <summary>
    /// A stored report as the form reads it: each reply stored before replies named labels,
    /// <c>{finding, answer}</c> with no <c>to</c>, given an empty <c>to</c> and its words kept apart
    /// by its place; and, with <paramref name="addReplies"/>, an empty <c>replies</c> where a report
    /// stored before it had them has none. Anything that is not such a report is given back as it is,
    /// for the read to refuse.
    /// </summary>
    public static (JsonElement Current, IReadOnlyDictionary<int, string> Old) Stored(JsonElement stored, bool addReplies)
    {
        var old = new Dictionary<int, string>();
        if (stored.ValueKind != JsonValueKind.Object || JsonNode.Parse(stored.GetRawText()) is not JsonObject report)
        {
            return (stored, old);
        }

        if (!report.ContainsKey("replies") && addReplies)
        {
            report["replies"] = new JsonArray();
        }

        if (report["replies"] is JsonArray replies)
        {
            for (var at = 0; at < replies.Count; at++)
            {
                if (replies[at] is JsonObject reply && !reply.ContainsKey("to")
                    && reply["finding"] is JsonValue finding && finding.TryGetValue<string>(out var words))
                {
                    reply.Remove("finding");
                    reply["to"] = "";
                    old[at] = words;
                }
            }
        }

        return (JsonSerializer.SerializeToElement(report), old);
    }

    /// <summary><paramref name="replies"/> with each old one's words, by its place in
    /// <paramref name="old"/>, put back in <see cref="ReportReply.StoredFinding"/>.</summary>
    public static IReadOnlyList<ReportReply> WithFindings(IReadOnlyList<ReportReply> replies, IReadOnlyDictionary<int, string> old) =>
        old.Count == 0 ? replies : [.. replies.Select((reply, at) => old.TryGetValue(at, out var words) ? reply with { StoredFinding = words } : reply)];

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            AllowTrailingCommas = false,
            PropertyNameCaseInsensitive = false,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    /// <summary>The message without .NET's own advice and the type names it adds.</summary>
    private static string Plain(string message)
    {
        var cut = message.IndexOf(" Path:", StringComparison.Ordinal);
        return (cut < 0 ? message : message[..cut]).Replace("DevFlow.Protocol.", "", StringComparison.Ordinal);
    }
}