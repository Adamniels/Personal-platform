using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DevFlow.Protocol;

/// <summary>Whether the agent built the card, or stopped.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReportOutcome>))]
public enum ReportOutcome
{
    [JsonStringEnumMemberName("done")]
    Done,

    [JsonStringEnumMemberName("stopped")]
    Stopped,
}

/// <summary>
/// The report a developer agent hands back, the fixed form Dev flow reads. Every field is
/// required, and lists may be empty. Its JSON Schema, contracts/devflow/report.schema.json, is
/// <see cref="Schema"/>, written from this type, and the agent is given it; .NET can write a JSON
/// Schema but not validate against one, so <see cref="TryRead"/> reads a report into this type with
/// a missing, unknown or mistyped field refused. The report guides Dev flow and decides nothing. See
/// "Handing out work" in devflow/docs/devflow-architecture.md.
/// </summary>
/// <param name="Outcome">Done, or stopped when the card could not be built.</param>
/// <param name="StoppedReason">Why it stopped; empty when it is done.</param>
/// <param name="Summary">What was built, in a few sentences.</param>
/// <param name="Tasks">Each task of the card, and whether it is done.</param>
/// <param name="Decisions">Each decision the agent made.</param>
/// <param name="Tests">Each test written or run, and its result.</param>
/// <param name="Pages">The pages the change affects, and whether the agent looked at each.</param>
/// <param name="Pictures">For a project whose check saves pictures, the names of those that show
/// what the card changed, the most telling first, each a page's part of a picture's name without
/// its size, such as <c>board-whole-feature</c>; empty for any other, and on a report stored before
/// it. Data, never a path: the worker takes the first <see cref="PageShots.MostPages"/> of them from
/// its own check, see "Screenshots" in devflow/README.md.</param>
/// <param name="Installed">Each tool the agent installed.</param>
/// <param name="FollowUps">Work it suggests that is not this card's.</param>
/// <param name="Replies">Its answer to each finding of a review and each of the owner's comments,
/// each naming its label; empty on a first build.</param>
/// <param name="Handover">A short note for whoever works on the card next.</param>
public sealed record Report(
    ReportOutcome Outcome,
    string StoppedReason,
    string Summary,
    IReadOnlyList<ReportTask> Tasks,
    IReadOnlyList<ReportDecision> Decisions,
    IReadOnlyList<ReportTest> Tests,
    IReadOnlyList<ReportPage> Pages,
    IReadOnlyList<string> Pictures,
    IReadOnlyList<string> Installed,
    IReadOnlyList<string> FollowUps,
    IReadOnlyList<ReportReply> Replies,
    string Handover)
{
    /// <summary>How a report is written and read: snake case, every constructor parameter
    /// required, no field the type does not have, no null where the type has none.</summary>
    public static JsonSerializerOptions Json => Form.Json;

    /// <summary>The report's JSON Schema, written from this type with <see cref="Json"/>: every
    /// object closed, every field required, and nothing nullable; a page's <c>path</c> also
    /// matches <see cref="ReportPage.PathPattern"/>.</summary>
    public static JsonObject Schema()
    {
        var schema = Form.Schema<Report>("Dev flow's developer report");
        schema["properties"]!["pages"]!["items"]!["properties"]!["path"]!["pattern"] = ReportPage.PathPattern;
        schema["properties"]!["pictures"]!["items"]!["pattern"] = PageShots.PagePattern;
        schema["properties"]!["pictures"]!["items"]!["maxLength"] = PageShots.MostNameLength;
        return schema;
    }

    /// <summary>
    /// Reads <paramref name="report"/> as a report. False, with <paramref name="error"/> saying
    /// what is wrong, when it is not an object, a field is missing, unknown, null or of another type,
    /// <c>outcome</c> is neither word, <c>stopped_reason</c> is empty on a stop or written on a
    /// done, or a reply's <c>to</c> is not a label's form, <see cref="ReportReply.IsLabel"/>. This is
    /// the read a run is judged by.
    /// </summary>
    public static bool TryRead(JsonElement report, [NotNullWhen(true)] out Report? read, [NotNullWhen(false)] out string? error) =>
        TryRead(report, new Dictionary<int, string>(), out read, out error);

    /// <summary>
    /// Reads a report as it was stored, for showing it or acting on it later, never for judging a
    /// run: as <see cref="TryRead(JsonElement, out Report?, out string?)"/>, except that a reply
    /// stored before replies named labels, <c>{finding, answer}</c>, still reads, with its words in
    /// <see cref="ReportReply.StoredFinding"/> and an empty <c>to</c>, and a report stored before
    /// <c>pictures</c> reads with none. Nothing stored is rewritten. False when it does not read even
    /// so.
    /// </summary>
    public static bool TryReadStored(JsonElement stored, [NotNullWhen(true)] out Report? read)
    {
        var (current, old) = Form.Stored(WithPictures(stored), addReplies: false);
        if (!TryRead(current, old, out var parsed, out _))
        {
            read = null;
            return false;
        }

        read = parsed with { Replies = Form.WithFindings(parsed.Replies, old) };
        return true;
    }

    /// <summary><paramref name="stored"/> with an empty <c>pictures</c> where a report stored before
    /// it has none; anything else as it is.</summary>
    private static JsonElement WithPictures(JsonElement stored)
    {
        if (stored.ValueKind != JsonValueKind.Object || stored.TryGetProperty("pictures", out _)
            || JsonNode.Parse(stored.GetRawText()) is not JsonObject report)
        {
            return stored;
        }

        report["pictures"] = new JsonArray();
        return JsonSerializer.SerializeToElement(report);
    }

    private static bool TryRead(JsonElement report, IReadOnlyDictionary<int, string> old, [NotNullWhen(true)] out Report? read, [NotNullWhen(false)] out string? error)
    {
        read = null;
        if (!Form.TryRead<Report>(report, "report", out var parsed, out error))
        {
            return false;
        }

        if (NullIn(parsed) is { } field)
        {
            error = $"{field}: holds a null";
            return false;
        }

        switch (parsed.Outcome)
        {
            case ReportOutcome.Stopped when parsed.StoppedReason.Trim().Length == 0:
                error = "stopped_reason: must say why when the outcome is stopped";
                return false;
            case ReportOutcome.Done when parsed.StoppedReason.Length > 0:
                error = "stopped_reason: must be empty when the outcome is done";
                return false;
        }

        if (Form.ReplyProblem(parsed.Replies, old) is { } wrong)
        {
            error = wrong;
            return false;
        }

        read = parsed;
        error = null;
        return true;
    }

    /// <summary>The first list that holds a null, which nullable annotations do not cover inside a
    /// list; null when none does.</summary>
    private static string? NullIn(Report report) =>
        report.Tasks.Contains(null) ? "tasks"
        : report.Decisions.Contains(null) ? "decisions"
        : report.Tests.Contains(null) ? "tests"
        : report.Pages.Contains(null) ? "pages"
        : report.Pictures.Contains(null) ? "pictures"
        : report.Installed.Contains(null) ? "installed"
        : report.FollowUps.Contains(null) ? "follow_ups"
        : report.Replies.Contains(null) ? "replies"
        : null;
}

/// <summary>One task of the card.</summary>
public sealed record ReportTask(string Text, bool Done);

/// <summary>A decision the agent made where the card left it open.</summary>
/// <param name="Chosen">What it chose.</param>
/// <param name="Alternative">What else it could have done.</param>
/// <param name="Why">Why it chose so.</param>
/// <param name="ForOwner">Whether the owner would want a say.</param>
public sealed record ReportDecision(string Chosen, string Alternative, string Why, bool ForOwner);

/// <summary>A test the agent wrote or ran.</summary>
public sealed record ReportTest(string What, string Result);

/// <summary>A page the change affects.</summary>
/// <param name="Path">Its address in the project, such as <c>/habits</c>.</param>
/// <param name="Why">How the change affects it.</param>
/// <param name="Looked">Whether the agent looked at it itself.</param>
public sealed record ReportPage(string Path, string Why, bool Looked)
{
    /// <summary>What <see cref="Path"/> must match in the schema the agent answers in: no
    /// <c>&lt;</c>, <c>&gt;</c>, <c>{</c>, <c>}</c> or whitespace, so a placeholder for an id is
    /// refused while the agent still runs and it names a literal path a fresh start opens. The
    /// schema's alone: <see cref="Report.TryRead"/> and <see cref="Report.TryReadStored"/> do not
    /// hold a path to it, so a stored report still reads, and the worker's own check names a path
    /// that slips through. See "Screenshots" in devflow/README.md.</summary>
    public const string PathPattern = "^[^<>{}\\s]*$";
}

/// <summary>
/// The agent's answer to one thing a fix was handed: a review's finding or one of the owner's
/// comments, named by its label, as the fix brief gave it. See "Fixing" in devflow/README.md.
/// </summary>
/// <param name="To">The label it answers, <c>B1</c>, <c>N1</c> or <c>C1</c> and so on, see
/// <see cref="IsLabel"/>; empty only on a reply stored before replies named labels.</param>
/// <param name="Answer">What was changed, or why not.</param>
public sealed partial record ReportReply(string To, string Answer)
{
    /// <summary>
    /// The finding a reply stored before replies named labels named in its own words, read by
    /// <see cref="Report.TryReadStored"/> so its page still shows it; null on every reply in the
    /// form. Never part of the form: not written, not read and not in the schema; it is not named
    /// <c>Finding</c>, since an ignored member keeps its JSON name, <c>finding</c>, from being
    /// refused as unknown.
    /// </summary>
    [JsonIgnore]
    public string? StoredFinding { get; init; }

    /// <summary>Whether <paramref name="to"/> is a label's form: <c>B</c>, <c>N</c>, <c>C</c> or <c>F</c> and
    /// a number from 1, with no leading zero.</summary>
    public static bool IsLabel(string to) => Label().IsMatch(to);

    [GeneratedRegex("^[BNCF][1-9][0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Label();
}