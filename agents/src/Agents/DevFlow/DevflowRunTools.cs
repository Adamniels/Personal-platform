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

using static Agents.DevFlow.DevflowCalls;

namespace Agents.DevFlow;

/// <summary>
/// Reading Dev flow, at <c>read</c>: a run's stored log, cut to its newest part; what the owner's
/// projects used; and a project's settings, with when it runs, its workers and what holds it. Each
/// calls only Dev flow's routes that take a read token. See "Dev flow" in agents/README.md.
/// </summary>
[McpServerToolType]
public sealed class DevflowRunTools
{
    private const string ProjectHelp = "The project, by its name, owner/name or id; left out when the owner has only one.";

    /// <summary>The lines of a log an answer shows when not asked for another number.</summary>
    public const int LogLines = 200;

    /// <summary>The most lines of a log one answer shows.</summary>
    public const int MostLogLines = 1_000;

    /// <summary>The most characters of a log one answer shows, about 15,000 tokens; older lines
    /// are left out first.</summary>
    public const int MostLogCharacters = 60_000;

    /// <summary>The most characters of one line of a log an answer shows.</summary>
    public const int MostLineCharacters = 2_000;

    /// <summary>The most pages of a log read, past the most lines Dev flow keeps of a run,
    /// 20,000 and its note, at 1,000 a page.</summary>
    private const int MostPages = 25;

    private static string? S(JsonNode? node, string key) => node?[key] is JsonValue value ? (string?)value : null;

    private static long? L(JsonNode? node, string key) => node?[key] is JsonValue value ? (long?)value : null;

    private static bool B(JsonNode? node, string key) => node?[key] is JsonValue value && (bool)value;

    private static IEnumerable<JsonNode> Each(JsonNode? node, string key) => (node?[key] as JsonArray ?? []).OfType<JsonNode>();

    [McpServerTool(Name = "devflow_run_log", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("A Dev flow run's log as stored, cut to its newest part, which is where a run says why it ended: the last lines, 200 unless asked for another number up to 1,000, and at most about 60,000 characters, with how many lines were left out before them and a link to the whole log in the app. devflow_card gives each run's id. A run under way shows what it has logged so far.")]
    public static async Task<string> RunLog(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The run's id, as devflow_card gives it.")] string run,
        [Description("The number of the card the run is of, for the link to its page, where the whole log is.")] int? card = null,
        [Description("The number of the feature the run is of, when it is the feature's own run, for the link to its page.")] int? feature = null,
        [Description("How many of the newest lines to show, 1 to 1,000; 200 when left out.")] int? lines = null,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        if (!Guid.TryParse(run, out var runId))
        {
            throw new McpException($"\"{run}\" is no run id: devflow_card gives each run's id.");
        }

        var found = await FindProject(services, project, cancellationToken);
        var want = Math.Clamp(lines ?? LogLines, 1, MostLogLines);

        // Dev flow answers a page at a time from the oldest; only the newest are kept here.
        var kept = new Queue<JsonNode>();
        long total = 0, after = 0;
        var more = true;
        for (var page = 0; more && page < MostPages; page++)
        {
            var read = await Read(services, string.Create(CultureInfo.InvariantCulture, $"/devflow/api/projects/{found.Id}/runs/{runId}/log?after={after}"), cancellationToken);
            var got = Each(read, "lines").ToList();
            more = B(read, "more") && got.Count > 0;
            foreach (var line in got)
            {
                total++;
                kept.Enqueue(line.DeepClone());
                if (kept.Count > want)
                {
                    kept.Dequeue();
                }
            }

            if (got.Count > 0)
            {
                after = L(got[^1], "seq") ?? after;
            }
        }

        var where = card is int c
            ? $"on its card's page, under the run: {Answers.Link(settings.PublicOrigin, CardPath(found.Id, c))}"
            : feature is int f
            ? $"on its feature's page, under the run: {Answers.Link(settings.PublicOrigin, FeaturePath(found.Id, f))}"
            : $"on its card's or feature's page, under the run, from its project: {Answers.Link(settings.PublicOrigin, ProjectPath(found.Id))}";
        if (total == 0)
        {
            return $"Run {runId} of {found.FullName} has no lines of its log stored: it logged none yet, or it is from before logs were kept, or its log was deleted once kept its 90 days. Its story says which: devflow_card. The run is {where}";
        }

        // The newest lines that fit, each cut to a length a model can read.
        var shown = new List<string>();
        var characters = 0;
        foreach (var line in kept.Reverse())
        {
            var text = S(line, "text") ?? "";
            if (text.Length > MostLineCharacters)
            {
                text = string.Create(CultureInfo.InvariantCulture, $"{text[..MostLineCharacters]} [{Count(text.Length - MostLineCharacters)} more characters left out]");
            }

            var written = $"{TimeOfDay(line["at"])} {S(line, "kind")}: {text}";
            if (shown.Count > 0 && characters + written.Length > MostLogCharacters)
            {
                break;
            }

            characters += written.Length + 1;
            shown.Add(written);
        }

        shown.Reverse();
        var left = total - shown.Count;
        var answer = new StringBuilder();
        answer.Append(CultureInfo.InvariantCulture, $"The log of run {runId} of {found.FullName}, {Plural(total, "line")} stored");
        answer.Append(left == 0
            ? ", all shown.\n"
            : string.Create(CultureInfo.InvariantCulture, $"; the newest {Plural(shown.Count, "line")} shown, the {Plural(left, "line")} before them left out.\n"));
        if (more)
        {
            answer.Append("Dev flow holds more lines than were read, so these may not be the very last.\n");
        }

        answer.Append(CultureInfo.InvariantCulture, $"The whole log is {where}\n");
        answer.Append("Each line is its time in UTC, its kind and its text.\n\n");
        answer.Append(Answers.Quote("the run's log, as the worker and its agent wrote it", string.Join('\n', shown)));
        return answer.ToString();
    }

    private static string TimeOfDay(JsonNode? at) =>
        at is null ? "--:--:--" : DateTimeOffset.Parse((string)at!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUniversalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    [McpServerTool(Name = "devflow_usage", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("What the owner's Dev flow projects used in a period, 7d, 30d or all, 30d when left out, as Usage and history counts it: per project its runs, agent time, tokens and cache reads, its setup's, its features and cards that used the most, and its tokens per day over the last 7 days, with what runs on the API key cost.")]
    public static async Task<string> Usage(
        PlatformServices services,
        AgentsSettings settings,
        [Description("7d, 30d or all; 30d when left out.")] string? period = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var asked = string.IsNullOrWhiteSpace(period) ? "30d" : period.Trim().ToLowerInvariant();
        if (asked is not ("7d" or "30d" or "all"))
        {
            throw new McpException($"period is 7d, 30d or all, not \"{period}\".");
        }

        var usage = await Read(services, $"/devflow/api/usage?period={asked}", cancellationToken);
        var counted = S(usage, "period") ?? asked;
        var over = counted switch { "7d" => "the last 7 days", "30d" => "the last 30 days", _ => "all time" };
        var projects = Each(usage, "projects").ToList();
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"What the owner's Dev flow projects used over {over}, by runs started in it. Tokens are input, cache creation and output; cache reads are beside them. Usage and history: {Answers.Link(settings.PublicOrigin, UsagePath(counted))}\n");
        if (projects.Count == 0)
        {
            text.Append("No run started in that period.");
            return text.ToString();
        }

        text.Append(OthersAreQuoted).Append('\n');
        foreach (var p in projects)
        {
            var id = S(p, "id")!;
            text.Append(CultureInfo.InvariantCulture, $"\n{S(p, "name")}, project {id}: {Figures(p)}.\n");
            if (p["setting_up"] is JsonObject setup)
            {
                text.Append(CultureInfo.InvariantCulture, $"   Setting up and checks: {Figures(setup)}.\n");
            }

            foreach (var feature in Each(p, "features").Take(10))
            {
                text.Append(CultureInfo.InvariantCulture, $"   Feature #{(int)feature["number"]!} {Said(S(feature, "title"))}: {Figures(feature)}, {Took(L(feature, "elapsed_ms"))} from first start to last end, {Plural(L(feature, "fix_rounds") ?? 0, "fix round")}, sent back {Plural(L(feature, "sent_back") ?? 0, "time")}. {Answers.Link(settings.PublicOrigin, FeaturePath(id, (int)feature["number"]!))}\n");
                foreach (var card in Each(feature, "cards").Take(10))
                {
                    text.Append(CultureInfo.InvariantCulture, $"      #{(int)card["number"]!} {Said(S(card, "title"))}: {Figures(card)}.\n");
                }
            }

            var own = Each(p, "cards").ToList();
            foreach (var card in own.Take(10))
            {
                text.Append(CultureInfo.InvariantCulture, $"   Card #{(int)card["number"]!} {Said(S(card, "title"))}, on its own: {Figures(card)}. {Answers.Link(settings.PublicOrigin, CardPath(id, (int)card["number"]!))}\n");
            }

            if (own.Count > 10)
            {
                text.Append(CultureInfo.InvariantCulture, $"   And {Plural(own.Count - 10, "card")} more on their own.\n");
            }

            var days = Each(p, "days").TakeLast(7).ToList();
            if (days.Count > 0)
            {
                text.Append("   The last 7 days, tokens: ").Append(string.Join(", ", days.Select(day =>
                {
                    var usd = day["api_key_usd"] is JsonValue cost ? string.Create(CultureInfo.InvariantCulture, $" and {(decimal)cost:0.00} USD on the API key") : "";
                    return $"{S(day, "date")} {Count(L(day, "tokens") ?? 0)}{usd}";
                }))).Append(".\n");
            }
        }

        return text.ToString().TrimEnd();
    }

    private static string Figures(JsonNode node) =>
        $"{Plural(L(node, "runs") ?? 0, "run")}, {Took(L(node, "agent_ms"))} of agent time, {Count(L(node, "tokens") ?? 0)} tokens and {Count(L(node, "cache_reads") ?? 0)} cache reads";

    [McpServerTool(Name = "devflow_settings", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("A Dev flow project's settings, as its settings page shows them: the preset, its labels, when a card waits for the owner and the paths he watches, the trusted accounts, the models and the limits of a run, the daily token budget, what its runs log in with and the cap on the API key, the check's longest time, CI switches; when it runs, always or by its schedules, in the owner's time zone; its workers and what holds it from handing out work; whether everything is paused; and the owner's GitHub link. Names and numbers only: Dev flow keeps no secret in them.")]
    public static async Task<string> ProjectSettings(
        PlatformServices services,
        AgentsSettings settings,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var found = await FindProject(services, project, cancellationToken);
        var root = $"/devflow/api/projects/{found.Id}";
        var read = await Task.WhenAll(
            Read(services, $"{root}/settings", cancellationToken),
            Read(services, $"{root}/schedules", cancellationToken),
            Read(services, $"{root}/workers", cancellationToken),
            Read(services, "/devflow/api/paused", cancellationToken),
            Read(services, "/devflow/api/status", cancellationToken));
        var (s, schedules, workers, paused, status) = (read[0], read[1], read[2], read[3], read[4]);

        var text = new StringBuilder();
        text.Append(Heading(found, "The settings", settings.PublicOrigin, SettingsPath(found.Id))).Append('\n');
        text.Append(OthersAreQuoted).Append("\n\n");
        text.Append(CultureInfo.InvariantCulture, $"Preset: {S(s, "preset")}.\n");
        text.Append(CultureInfo.InvariantCulture, $"Labels: pick up {Said(S(s, "pickup_label"))}, hold {Said(S(s, "hold_label"))}, needs the owner {Said(S(s, "attention_label"))}, for his review {Said(S(s, "review_label"))}, his step {Said(S(s, "owner_task_label"))}.\n");
        var waits = S(s, "waits_for_owner");
        text.Append(CultureInfo.InvariantCulture, $"A card's pull request waits for the owner: {waits}");
        if (waits == "sometimes")
        {
            var when = new List<string>();
            if (B(s, "wait_when_marked"))
            {
                when.Add("when marked for his review");
            }

            if (B(s, "wait_when_paths"))
            {
                when.Add("when it touches a path he watches");
            }

            if (B(s, "wait_when_decision"))
            {
                when.Add("when its agent marked a decision for him");
            }

            text.Append(", ").Append(string.Join(", ", when));
        }

        text.Append(".\n");
        var paths = Each(s, "wait_paths").Select(p => Said((string?)p)).ToList();
        text.Append("Paths he watches: ").Append(paths.Count == 0 ? "none" : string.Join(", ", paths)).Append(".\n");
        text.Append("Trusted accounts on GitHub: ").Append(string.Join(", ", Each(s, "trusted_logins").Select(l => $"{Said(S(l, "login"))}{(B(l, "mine") ? " (the owner's)" : "")}"))).Append(".\n");
        text.Append(CultureInfo.InvariantCulture, $"Models: reading {S(s, "model_reading")}, building {S(s, "model_building")}, reviewing {S(s, "model_reviewing")}.\n");
        text.Append(CultureInfo.InvariantCulture, $"A run: at most {L(s, "run_minutes")} minutes, {L(s, "run_turns")} turns and {L(s, "run_budget_usd")} USD. Fix rounds: {L(s, "fix_rounds_card")} for a card, {L(s, "fix_rounds_feature")} for a feature. The check: at most {L(s, "check_minutes")} minutes.\n");
        text.Append(B(s, "questions") ? "A card its reading found questions in waits for the owner's answers.\n" : "A card its reading found questions in goes on the reader's recommendations.\n");
        text.Append(L(s, "daily_token_budget") is { } budget ? $"Daily token budget: {Count(budget)}.\n" : "Daily token budget: off.\n");
        var runsOn = S(s, "runs_on") switch
        {
            "subscription" => "the owner's Claude subscription",
            "subscription_then_api_key" => "the subscription, then the API key while it is at its usage limit",
            "api_key" => "the API key alone",
            var other => other,
        };
        text.Append(CultureInfo.InvariantCulture, $"Its runs log in with {runsOn}{(L(s, "api_daily_usd") is { } cap ? $", the API key capped at {cap} USD a day" : "")}.\n");
        text.Append(CultureInfo.InvariantCulture, $"Agents may change CI: {(B(s, "agents_change_ci") ? "yes" : "no")}, the app's Workflows grant {S(s, "ci_grant")}. Failed CI is run again once: {(B(s, "rerun_failed_ci") ? "yes" : "no")}, the app's Actions grant {S(s, "actions_grant")}. Memory per worker: {L(s, "worker_memory_gb")} GB.\n");

        text.Append(CultureInfo.InvariantCulture, $"\nWhen it runs, in {S(schedules, "time_zone")}: ");
        var windows = Each(schedules, "schedules").ToList();
        if (S(schedules, "runs_by") == "always")
        {
            text.Append("always.\n");
        }
        else
        {
            text.Append("by its schedules");
            text.Append(schedules?["running_until"] is { } until ? $", inside one now until {Time(until)}" : schedules?["next_start"] is { } next ? $", next from {Time(next)}" : ", with none on ahead");
            text.Append(".\n");
        }

        foreach (var window in windows)
        {
            text.Append(CultureInfo.InvariantCulture, $"- {Said(S(window, "name"))}: {string.Join(", ", Each(window, "days").Select(d => (string?)d))} from {S(window, "from")} to {S(window, "to")}, {(B(window, "active") ? "on" : "off")}.\n");
        }

        text.Append('\n');
        if (B(paused, "paused"))
        {
            text.Append(CultureInfo.InvariantCulture, $"Everything is paused, since {Time(paused!["paused_at"])}.\n");
        }

        if (found.PausedAt is { } pausedAt)
        {
            text.Append(CultureInfo.InvariantCulture, $"This project is paused, since {Time(pausedAt)}.\n");
        }

        var listed = Each(workers, "workers").ToList();
        text.Append(CultureInfo.InvariantCulture, $"Workers: {listed.Count}, on the recipe {S(workers, "recipe_version") ?? "not read yet"}.\n");
        foreach (var worker in listed)
        {
            text.Append(CultureInfo.InvariantCulture, $"- {S(worker, "name")}, {S(worker, "slot_kind")} {L(worker, "slot_number")} on {S(worker, "machine_name")}, last seen {Time(worker["last_seen_at"])}{(S(worker, "rebuild") is { } rebuild ? $", to be rebuilt for its {rebuild}" : "")}.\n");
        }

        if (S(workers, "held") is { } held)
        {
            text.Append(CultureInfo.InvariantCulture, $"It hands out no work: {Held(held)}.\n");
        }

        if (S(workers, "cannot_run") is { } cannot)
        {
            text.Append("It cannot run its cards: ").Append(Said(cannot)).Append(".\n");
        }

        if (workers?["budget"] is JsonObject hold)
        {
            text.Append("Its budget: ").Append(Said(S(hold, "sentence"))).Append(".\n");
        }

        if (workers?["on_the_key"] is JsonObject key)
        {
            text.Append(CultureInfo.InvariantCulture, $"On the API key: {Said(S(key, "sentence"))}, {Said(S(key, "spend"))}.\n");
        }

        var github = status?["github"];
        text.Append(CultureInfo.InvariantCulture, $"The owner's GitHub link: {S(github, "state")}{(S(github, "login") is { } login ? $", as {Said(login)}" : "")}; Dev flow talks to {(S(status, "code_host") == "fake" ? "a fake GitHub" : "GitHub")}.");
        return text.ToString();
    }

    private static string Held(string held) => held switch
    {
        "all_paused" => "the owner paused everything",
        "paused" => "the owner paused the project",
        "stopped" => "something landed on its default branch that Dev flow did not put there",
        "unwatched" => "its default branch has not been read for five minutes",
        "no_claude_login" => "the owner has given no Claude login",
        "claude_login_expired" => "the owner's Claude login is past its renewal",
        _ => held,
    };
}