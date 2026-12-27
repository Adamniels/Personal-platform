using System.Diagnostics.CodeAnalysis;
using System.Globalization;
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
        ReportDecision.AskQuestion(schema["properties"]!["decisions"]!);
        return schema;
    }

    /// <summary>
    /// Reads <paramref name="report"/> as a report. False, with <paramref name="error"/> saying
    /// what is wrong, when it is not an object, a field is missing, unknown, null or of another type,
    /// <c>outcome</c> is neither word, <c>stopped_reason</c> is empty on a stop or written on a
    /// done, a reply's <c>to</c> is not a label's form, <see cref="ReportReply.IsLabel"/>,
    /// or a decision's <c>question</c> is missing or not a question's form,
    /// <see cref="ReportDecision.IsQuestion"/>. This is the read a run is judged by.
    /// </summary>
    public static bool TryRead(JsonElement report, [NotNullWhen(true)] out Report? read, [NotNullWhen(false)] out string? error) =>
        TryRead(report, new Dictionary<int, string>(), stored: false, out read, out error);

    /// <summary>
    /// Reads a report as it was stored, for showing it or acting on it later, never for judging a
    /// run: as <see cref="TryRead(JsonElement, out Report?, out string?)"/>, except that a reply
    /// stored before replies named labels, <c>{finding, answer}</c>, still reads, with its words in
    /// <see cref="ReportReply.StoredFinding"/> and an empty <c>to</c>, a report stored before
    /// <c>pictures</c> reads with none, and a decision stored before decisions had a <c>question</c>
    /// reads with it null, as does one whose question is not in its form. Nothing stored is
    /// rewritten. False when it does not read even so.
    /// </summary>
    public static bool TryReadStored(JsonElement stored, [NotNullWhen(true)] out Report? read)
    {
        var (current, old) = Form.Stored(ReportDecision.WithQuestions(WithPictures(stored)), addReplies: false);
        if (!TryRead(current, old, stored: true, out var parsed, out _))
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

    private static bool TryRead(JsonElement report, IReadOnlyDictionary<int, string> old, bool stored, [NotNullWhen(true)] out Report? read, [NotNullWhen(false)] out string? error)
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

        if (!stored && ReportDecision.QuestionProblem(parsed.Decisions) is { } unasked)
        {
            error = unasked;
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
/// <param name="Question">The decision asked as the owner would answer it, without having read the
/// code: one line of at most <see cref="MostQuestionLength"/> characters ending with a question
/// mark, such as "Should Claude be able to drop a card?". The form a run answers with requires it,
/// on every decision; null only on a report stored before decisions had one, see
/// <see cref="Report.TryReadStored"/>.</param>
/// <param name="Chosen">What it chose.</param>
/// <param name="Alternative">What else it could have done.</param>
/// <param name="Why">Why it chose so.</param>
/// <param name="ForOwner">Whether the owner would want a say.</param>
public sealed partial record ReportDecision(string? Question, string Chosen, string Alternative, string Why, bool ForOwner)
{
    /// <summary>The most characters a <see cref="Question"/> holds.</summary>
    public const int MostQuestionLength = 120;

    /// <summary>What a <see cref="Question"/> matches in the schema the agent answers in: one line
    /// that starts with something other than a space and ends with a question mark.</summary>
    public const string QuestionPattern = "^\\S[^\\r\\n]*\\?$";

    /// <summary>Whether <paramref name="question"/> is a question in its form: one line, no more
    /// than <see cref="MostQuestionLength"/> characters, that starts with something other than a
    /// space and ends with a question mark.</summary>
    public static bool IsQuestion(string? question) =>
        question is { Length: <= MostQuestionLength } && !question.Contains('\n', StringComparison.Ordinal) && Asked().IsMatch(question);

    /// <summary>The schema of a form's decisions, <paramref name="decisions"/>, with
    /// <c>question</c> a string of a question's form, never null; the type's own is nullable, since
    /// a stored report may have none.</summary>
    internal static void AskQuestion(JsonNode decisions) =>
        decisions["items"]!["properties"]!["question"] = new JsonObject
        {
            ["type"] = "string",
            ["pattern"] = QuestionPattern,
            ["maxLength"] = MostQuestionLength,
        };

    /// <summary>The first of <paramref name="decisions"/> whose question is not in its form, as an
    /// error, or null when none is.</summary>
    internal static string? QuestionProblem(IReadOnlyList<ReportDecision> decisions)
    {
        for (var at = 0; at < decisions.Count; at++)
        {
            if (!IsQuestion(decisions[at].Question))
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"decisions: the decision at {at} has no question in its form; `question` is one line of at most {MostQuestionLength} characters that ends with a question mark");
            }
        }

        return null;
    }

    /// <summary><paramref name="stored"/> with a null <c>question</c> on each decision stored
    /// before decisions had one; anything else as it is, for the read to judge.</summary>
    internal static JsonElement WithQuestions(JsonElement stored)
    {
        if (stored.ValueKind != JsonValueKind.Object
            || !stored.TryGetProperty("decisions", out var decisions)
            || decisions.ValueKind != JsonValueKind.Array
            || !decisions.EnumerateArray().Any(decision => decision.ValueKind == JsonValueKind.Object && !decision.TryGetProperty("question", out _))
            || JsonNode.Parse(stored.GetRawText()) is not JsonObject report)
        {
            return stored;
        }

        foreach (var decision in report["decisions"]!.AsArray())
        {
            if (decision is JsonObject each && !each.ContainsKey("question"))
            {
                each["question"] = null;
            }
        }

        return JsonSerializer.SerializeToElement(report);
    }

    [GeneratedRegex(QuestionPattern, RegexOptions.CultureInvariant)]
    private static partial Regex Asked();
}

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