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
/// Reading Dev flow, at <c>read</c>: a project's board, what waits for the owner with each reason,
/// and a card's or a feature's whole story, why it stopped among it, each in one call. Each calls
/// only Dev flow's routes that take a read token. See "Dev flow" in agents/README.md.
/// </summary>
[McpServerToolType]
public sealed class DevflowBoardTools
{
    private const string ProjectHelp = "The project, by its name, owner/name or id; left out when the owner has only one.";

    private static string? S(JsonNode? node, string key) => node?[key] is JsonValue value ? (string?)value : null;

    private static IEnumerable<JsonNode> Each(JsonNode? node, string key) => (node?[key] as JsonArray ?? []).OfType<JsonNode>();

    private static bool B(JsonNode? node, string key) => node?[key] is JsonValue value && (bool)value;

    private static string Column(string? key) => key switch
    {
        "backlog" => "Backlog",
        "queued" => "Queued",
        "in_progress" => "In progress",
        "needs_you" => "Needs you",
        "done" => "Done",
        _ => key ?? "unknown",
    };

    [McpServerTool(Name = "devflow_board", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("A Dev flow project's board, as its last read of GitHub found it: how many cards are in each column, Backlog, Queued, In progress, Needs you and Done, then each feature's lane with its state and progress and its cards, each with its column and one sentence of where it is, then the cards on their own. Use devflow_card for one card's or feature's whole story.")]
    public static async Task<string> Board(
        PlatformServices services,
        AgentsSettings settings,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var origin = settings.PublicOrigin;
        var found = await FindProject(services, project, cancellationToken);
        var board = await Read(services, $"/devflow/api/projects/{found.Id}/board", cancellationToken);

        var text = new StringBuilder();
        text.Append(Heading(found, "The board", origin, ProjectPath(found.Id))).Append('\n');
        text.Append(OthersAreQuoted).Append('\n');
        text.Append("Columns: ").Append(string.Join(", ", Each(board, "columns").Select(c => $"{Column(S(c, "key"))} {(int)c["count"]!}"))).Append(".\n");
        foreach (var lane in Each(board, "lanes"))
        {
            var cards = Each(lane, "cards").ToList();
            text.Append('\n');
            if (S(lane, "kind") == "own")
            {
                text.Append(CultureInfo.InvariantCulture, $"On their own, {Plural(cards.Count, "card")}:\n");
            }
            else
            {
                var number = (int)lane["number"]!;
                text.Append(CultureInfo.InvariantCulture, $"Feature #{number} {Said(S(lane, "title"))}, {State(S(lane, "state"))}");
                if (lane["progress"] is JsonObject progress)
                {
                    text.Append(CultureInfo.InvariantCulture, $", {(int)progress["merged"]!} of {(int)progress["total"]!} cards merged");
                }

                if (S(lane, "merged_on") is { } on)
                {
                    text.Append(CultureInfo.InvariantCulture, $", merged on {on}");
                }

                text.Append(CultureInfo.InvariantCulture, $". {Answers.Link(origin, FeaturePath(found.Id, number))}\n");
                if (lane["collapsed"] is JsonValue collapsed && (bool)collapsed)
                {
                    text.Append(CultureInfo.InvariantCulture, $"   Collapsed on the board: {Plural(cards.Count, "card")}, all done.\n");
                    continue;
                }
            }

            foreach (var card in cards)
            {
                var number = (int)card["number"]!;
                var link = card["card"] is JsonValue isCard && (bool)isCard ? Answers.Link(origin, CardPath(found.Id, number)) : $"an issue, no card: {S(card, "web_url")}";
                text.Append(CultureInfo.InvariantCulture, $"- #{number} {Said(S(card, "title"))}: {Column(S(card, "column"))}, {Said(S(card, "line"))}");
                var tags = Each(card, "tags").Select(t => (string?)t).ToList();
                if (tags.Count > 0)
                {
                    text.Append("; ").Append(string.Join(", ", tags));
                }

                if (card["merge"] is JsonObject merge)
                {
                    text.Append(CultureInfo.InvariantCulture, $"; its merge waits for the owner, pull request #{(int)merge["pull_request_number"]!} into {S(merge, "base")}");
                }

                text.Append(". ").Append(link).Append('\n');
            }
        }

        // What runs in it now, and what comes next, from Running now across the owner's projects.
        var running = await Read(services, "/devflow/api/running", cancellationToken);
        var runs = Each(running, "runs").Where(r => S(r, "project_id") == found.Id).ToList();
        text.Append(CultureInfo.InvariantCulture, $"\nRunning now in it: {(runs.Count == 0 ? "nothing" : Plural(runs.Count, "run"))}. Running now: {Answers.Link(origin, RunningPath)}\n");
        foreach (var run in runs)
        {
            var of = run["card_number"] is JsonValue card ? $"card #{(int)card}" : run["feature_number"] is JsonValue feature ? $"feature #{(int)feature}" : "its setup";
            text.Append(CultureInfo.InvariantCulture, $"- {Kind(S(run, "kind"))} of {of} {Said(S(run, "title"))}, {(B(run, "stopping") ? "stopping" : S(run, "state"))}{(run["fix_round"] is JsonValue round ? $", round {(int)round}" : "")}, run {S(run, "run_id")} on {S(run, "worker_name")}{(S(run, "model") is { } model ? $" with {model}" : "")}, started {Time(run["started_at"])}, {Count((long)run["tokens"]!)} tokens so far.\n");
        }

        var next = Each(running, "next").Where(c => S(c, "project_id") == found.Id).ToList();
        if (next.Count > 0)
        {
            text.Append("Next up in it:\n");
            foreach (var card in next)
            {
                text.Append(CultureInfo.InvariantCulture, $"- #{(int)card["number"]!} {Said(S(card, "title"))}: {State(S(card, "state"))}{(S(card, "job") is { } job ? $", its {job} due" : "")}{(S(card, "reason") is { } reason ? $", why it waits: {Said(reason)}" : ", runs as soon as a worker asks")}.\n");
            }
        }

        return text.ToString().TrimEnd();
    }

    [McpServerTool(Name = "devflow_waiting", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("What waits for the owner in Dev flow, across his projects, as Needs you lists it, with the one number the menu, the board and the Projects page say, each with its reason in the page's words: projects stopped by something landing on their default branch, daily budgets reached, pull requests waiting for his merge, stopped cards and features with why they stopped, cards too thin to build, questions to answer, features ready for him, each open decision of a feature, his own steps he can do now, decisions to look at, projects that cannot be read, and setups; and, counted nowhere, his steps that come later with what each waits for. Also says which projects' reads are stale, and when his GitHub link has expired.")]
    public static async Task<string> Waiting(
        PlatformServices services,
        AgentsSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var origin = settings.PublicOrigin;
        var waiting = await Read(services, "/devflow/api/waiting", cancellationToken);
        var count = (int)waiting["count"]!;
        var text = new StringBuilder();
        text.Append(count == 0
            ? "Nothing waits for the owner in Dev flow, as last read."
            : $"{Plural(count, "thing")} wait{(count == 1 ? "s" : "")} for the owner in Dev flow, as last read.");
        text.Append(CultureInfo.InvariantCulture, $" Needs you: {Answers.Link(origin, WaitingPath)}\n");
        text.Append(OthersAreQuoted).Append('\n');
        if (waiting["needs_relink"] is JsonValue relink && (bool)relink)
        {
            text.Append(CultureInfo.InvariantCulture, $"The owner's GitHub link has expired, so nothing is read until he links it again on the Projects page: {Answers.Link(origin, ProjectsPath)}\n");
        }

        foreach (var p in Each(waiting, "projects").Where(p => (bool)p["stale"]! || (bool)p["failing"]!))
        {
            text.Append(CultureInfo.InvariantCulture, $"{S(p, "owner")}/{S(p, "name")} was last read {Time(p["last_success_at"])}, so what it shows may be out of date.\n");
        }

        static string Name(JsonNode item) => $"{S(item, "owner")}/{S(item, "project_name")}";
        string Card(JsonNode item, string numberKey = "number") =>
            Answers.Link(origin, CardPath(S(item, "project_id")!, (int)item[numberKey]!));

        void Section(string title, IEnumerable<JsonNode> items, Action<JsonNode> write)
        {
            var list = items.ToList();
            if (list.Count == 0)
            {
                return;
            }

            text.Append('\n').Append(title).Append(":\n");
            foreach (var item in list)
            {
                write(item);
            }
        }

        var own = Each(waiting, "own_items").ToList();
        Section("Projects stopped, because something landed on a branch it watches that Dev flow did not put there", own.Where(i => S(i, "kind") == "project_stopped"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)}: a {S(item, "activity_type")} by {Said(S(item, "actor"))} landed {S(item, "commit")?[..7]} on {S(item, "branch")} at {Time(item["landed_at"])}, {S(item, "commit_url")}. Dev flow starts nothing in it until the owner resumes it on Needs you.\n"));
        Section("Daily budgets reached", own.Where(i => S(i, "kind") == "budget_reached"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)}: its runs used {Count((long)item["used"]!)} of its {Count((long)item["budget"]!)} tokens today, so it starts nothing new until {Time(item["lifts_at"])} ({S(item, "time_zone")}).\n"));
        Section("Pull requests that wait for the owner's merge", Each(waiting, "cards"), item =>
        {
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} #{(int)item["number"]!} {Said(S(item, "title"))}: pull request #{(int)item["pull_request_number"]!}, {S(item, "pull_request_url")}, head {S(item, "head_commit")} into {S(item, "base")}. ");
            text.Append((bool)item["can_merge"]! ? "Merge is offered." : $"Merge is not offered yet: {Said(S(item, "reason"))}.");
            if (!(bool)item["ci_passed"]!)
            {
                text.Append(" CI has not passed on its head.");
            }

            if (item["review"] is JsonObject review)
            {
                text.Append(CultureInfo.InvariantCulture, $" The review: {Verdict(S(review, "verdict"))}, {Plural((int)review["blocking"]!, "blocking finding")}.");
            }

            var decisions = Each(item, "decisions").ToList();
            text.Append(CultureInfo.InvariantCulture, $" It marked {Plural(decisions.Count, "decision")} for the owner. Its summary: {Said(S(item, "summary"))}. {Card(item)}\n");
        });
        Section("Decisions of features that wait for the owner's answer, each one counted", Each(waiting, "feature_decisions"), item =>
        {
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} feature #{(int)item["feature_number"]!} {Said(S(item, "feature_title"))}, card #{(int)item["card_number"]!} {Said(S(item, "card_title"))}{(DevflowStory.Asked(item) is { Length: > 0 } asked ? asked + "," : "")} chose {Said(S(item, "chosen"))}");
            if (S(item, "alternative") is { } alternative)
            {
                text.Append(CultureInfo.InvariantCulture, $" over {Said(alternative)}");
            }

            if (S(item, "why") is { } why)
            {
                text.Append(CultureInfo.InvariantCulture, $", because {Said(why)}");
            }

            text.Append(CultureInfo.InvariantCulture, $"; run {S(item, "run_id")}, position {(int)item["position"]!}, answered on the feature's page: {Answers.Link(origin, FeaturePath(S(item, "project_id")!, (int)item["feature_number"]!))}\n");
        });
        Section("The owner's own steps he can do now", Each(waiting, "steps"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} #{(int)item["number"]!} {Said(S(item, "title"))}: his step, done when he closes its issue, {S(item, "web_url")}.\n"));
        Section("Stopped cards", Each(waiting, "stopped_cards"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} #{(int)item["number"]!} {Said(S(item, "title"))}: {((bool)item["stopped_by_owner"]! ? "Stopped by you" : "It stopped, and runs again on your comment")}. Why it stopped: {Said(S(item, "reason"))}, at {Time(item["stopped_at"])}. {Card(item)}\n"));
        Section("Stopped features", Each(waiting, "stopped_features"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} #{(int)item["number"]!} {Said(S(item, "title"))}: {State(S(item, "state"))}. Why it stopped: {Said(S(item, "reason"))}, at {Time(item["stopped_at"])}. {Answers.Link(origin, FeaturePath(S(item, "project_id")!, (int)item["number"]!))}\n"));
        Section("Too thin to build, waiting for the owner's edit or comment", Each(waiting, "refused_cards"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} #{(int)item["number"]!} {Said(S(item, "title"))}: it lacks {string.Join("; ", Each(item, "missing").Select(m => Said((string?)m)))}. {Card(item)}\n"));
        Section("Questions waiting for the owner's answers", Each(waiting, "question_cards"), item =>
        {
            var questions = Each(item, "questions").ToList();
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} #{(int)item["number"]!} {Said(S(item, "title"))}: {Plural(questions.Count, "question")}. {Card(item)}\n");
            foreach (var question in questions)
            {
                text.Append(CultureInfo.InvariantCulture, $"   {Said(S(question, "question"))}, recommended {Said(S(question, "recommendation"))}.\n");
            }
        });
        Section("Features that wait for the owner", Each(waiting, "features"), item =>
        {
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} #{(int)item["number"]!} {Said(S(item, "title"))}: {State(S(item, "state"))}");
            if (S(item, "reason") is { } reason)
            {
                text.Append(CultureInfo.InvariantCulture, $", why: {Said(reason)}");
            }

            if (item["review"] is JsonObject review)
            {
                text.Append(CultureInfo.InvariantCulture, $"; its review: {Verdict(S(review, "verdict"))}, {Plural((int)review["blocking"]!, "blocking finding")}");
            }

            text.Append(CultureInfo.InvariantCulture, $"; {Plural((int)item["unanswered"]!, "decision")} unanswered");
            if (S(item, "pull_request_url") is { } url)
            {
                text.Append(CultureInfo.InvariantCulture, $"; pull request {url}");
            }

            if (item["merge"] is JsonObject)
            {
                text.Append("; Merge is offered");
            }

            text.Append(CultureInfo.InvariantCulture, $". {Answers.Link(origin, FeaturePath(S(item, "project_id")!, (int)item["number"]!))}\n");
        });
        Section("Decisions to look at", Each(waiting, "decisions"), item =>
        {
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} card #{(int)item["card_number"]!} {Said(S(item, "card_title"))}{(DevflowStory.Asked(item) is { Length: > 0 } asked ? asked + "," : "")} chose {Said(S(item, "chosen"))} over {Said(S(item, "alternative"))}, because {Said(S(item, "why"))}");
            if (S(item, "reviewer_view") is { } view)
            {
                text.Append(CultureInfo.InvariantCulture, $"; the reviewer's view: {Said(view)}");
            }

            text.Append(CultureInfo.InvariantCulture, $". Its issue: {S(item, "issue_url")}. Decision {S(item, "id")}, which devflow_answer answers. {Card(item, "card_number")}\n");
        });
        Section("Projects Dev flow cannot read", Each(waiting, "failing_projects"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)}: {Said(S(item, "message"))}, why: {Said(S(item, "reason"))}; {Plural((int)item["failures"]!, "failure")} since {Time(item["since"])}, tried again from {Time(item["wait_until"])}.\n"));
        Section("Setups that wait for the owner", Each(waiting, "setup_projects"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)}: its setup is {S(item, "state")}, the recipe {S(item, "version")} checked with exit {(int)item["exit_code"]!} at {Time(item["checked_at"])}. {Answers.Link(origin, ProjectPath(S(item, "project_id")!))}\n"));
        Section("Setup runs that wait for the owner", Each(waiting, "setup_runs"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)}: {S(item, "state")}{(S(item, "reason") is { } reason ? $", why: {Said(reason)}" : "")}{(S(item, "pull_request_url") is { } url ? $", pull request {url}" : "")}. {Answers.Link(origin, ProjectPath(S(item, "project_id")!))}\n"));
        Section("Coming up for the owner, not counted: his steps that cannot be done yet", Each(waiting, "later"), item =>
            text.Append(CultureInfo.InvariantCulture, $"- {Name(item)} #{(int)item["number"]!} {Said(S(item, "title"))}: {Said(S(item, "waits"))}.\n"));
        return text.ToString().TrimEnd();
    }

    [McpServerTool(Name = "devflow_card", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("A Dev flow card's or feature's whole story, by its issue number: its state and why it is there, in the words the page uses, so \"why did this card stop?\" is this call alone; its pull request; its last run in full with its check, then its other runs; its latest report with its decisions; its reviews and their findings; its fix rounds with the comments they took; and CI's failures on its head. For a feature, its cards with theirs and the decisions they marked for the owner.")]
    public static async Task<string> Card(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The card's or the feature's issue number, such as 667.")] int number,
        [Description(ProjectHelp)] string? project = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var found = await FindProject(services, project, cancellationToken);
        var path = string.Create(CultureInfo.InvariantCulture, $"/devflow/api/projects/{found.Id}");
        if (await ReadOrNone(services, string.Create(CultureInfo.InvariantCulture, $"{path}/cards/{number}"), cancellationToken) is { } card)
        {
            var story = DevflowStory.Card(card, found, settings.PublicOrigin);
            return (string?)card["state"] == "waiting_for_owner"
                ? story + await MergeOffer(services, found, number, cancellationToken)
                : story;
        }

        if (await ReadOrNone(services, string.Create(CultureInfo.InvariantCulture, $"{path}/features/{number}"), cancellationToken) is { } feature)
        {
            return DevflowStory.Feature(feature, found, settings.PublicOrigin);
        }

        throw new McpException(string.Create(CultureInfo.InvariantCulture,
            $"{found.FullName} has no card or feature #{number} in Dev flow. devflow_board lists them: {Answers.Link(settings.PublicOrigin, ProjectPath(found.Id))}"));
    }

    /// <summary>
    /// What merging a card that waits for the owner would merge, from the waiting list, with the
    /// whole head commit <c>devflow_merge</c> takes as <c>head_commit</c>: the card's story does not
    /// hold it.
    /// </summary>
    private static async Task<string> MergeOffer(PlatformServices services, Project project, int number, CancellationToken cancellationToken)
    {
        var item = Each(await Read(services, "/devflow/api/waiting", cancellationToken), "cards")
            .FirstOrDefault(each => S(each, "project_id") == project.Id && (int?)each["number"] == number);
        if (item is null)
        {
            return "\n\nIts merge: not on Needs you as last read, so there is nothing to merge yet.";
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture,
            $"\n\nIts merge: pull request #{(int)item["pull_request_number"]!}, {S(item, "pull_request_url")}, into {S(item, "base")}, head_commit {S(item, "head_commit")}. ");
        text.Append((bool)item["can_merge"]!
            ? "Merge is offered: show the owner this, ask him, and on his yes call devflow_merge with this head_commit."
            : $"Merge is not offered yet: {Said(S(item, "reason"))}.");
        return text.ToString();
    }
}