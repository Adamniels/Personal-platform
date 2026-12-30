using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

using Agents.Tools;

using static Agents.DevFlow.DevflowCalls;

namespace Agents.DevFlow;

/// <summary>
/// A card's or a feature's whole story as text for a model, from what Dev flow's card and feature
/// routes answer: its state and why, in the words the page uses, its pull request, its runs with
/// the last one first, its checks, its report and decisions, its reviews and rounds, and its CI
/// failures. Everything an agent, the reviewer, GitHub or a check wrote is quoted. See "Dev flow"
/// in agents/README.md.
/// </summary>
internal static class DevflowStory
{
    /// <summary>The most lines of a check's output or a CI job's log an answer shows.</summary>
    public const int OutputLines = 40;

    private static string? S(JsonNode? node, string key) => node?[key] is JsonValue value ? (string?)value : null;

    /// <summary>", asked as 'the question'", the decision's question as the agent wrote it, or
    /// nothing for one stored before decisions had one.</summary>
    internal static string Asked(JsonNode decision) =>
        S(decision, "question") is { Length: > 0 } question ? $", asked as {Said(question)}" : "";

    private static long? L(JsonNode? node, string key) => node?[key] is JsonValue value ? (long?)value : null;

    private static bool B(JsonNode? node, string key) => node?[key] is JsonValue value && (bool)value;

    private static IEnumerable<JsonNode> Each(JsonNode? node, string key) => (node?[key] as JsonArray ?? []).OfType<JsonNode>();

    private static string Short(string? commit) => commit is null ? "none" : commit[..Math.Min(7, commit.Length)];

    /// <summary>A card's story, as <c>GET .../cards/{number}</c> answers it.</summary>
    public static string Card(JsonNode story, Project project, string origin)
    {
        var number = (int)story["number"]!;
        var text = new StringBuilder();
        var state = S(story, "state");
        text.Append(CultureInfo.InvariantCulture, $"Card #{number} {Said(S(story, "title"))} of {project.FullName}");
        if (story["feature"] is JsonObject feature)
        {
            text.Append(CultureInfo.InvariantCulture, $", a card of the feature #{(int)feature["number"]!} {Said(S(feature, "title"))}");
        }
        else
        {
            text.Append(", a card on its own");
        }

        text.Append(CultureInfo.InvariantCulture, $". In the app: {Answers.Link(origin, CardPath(project.Id, number))}; on GitHub: {S(story, "web_url")}\n");
        text.Append(OthersAreQuoted).Append("\n\n");

        StateAndWhy(text, state, S(story, "reason"));
        if (state == "refused" && Each(story["reading"], "missing").Any())
        {
            text.Append("It lacks: ").Append(string.Join("; ", Each(story["reading"], "missing").Select(m => Said((string?)m)))).Append(".\n");
        }

        PullRequest(text, story["pull_request"]);
        if (story["merge"] is JsonObject merge)
        {
            text.Append(CultureInfo.InvariantCulture, $"Merged into {S(merge, "base")} by Dev flow as the app, merge commit {Short(S(merge, "commit"))} of the approved {Short(S(merge, "approved"))}, on {Time(merge["merged_at"])}.\n");
        }

        Runs(text, story, "card", project, number, origin);
        Report(text, story["report"]);
        Reviews(text, story);
        Rounds(text, story);
        CiFailures(text, story);
        Reading(text, story["reading"]);
        return text.ToString().TrimEnd();
    }

    /// <summary>A feature's story, as <c>GET .../features/{number}</c> answers it.</summary>
    public static string Feature(JsonNode story, Project project, string origin)
    {
        var number = (int)story["number"]!;
        var text = new StringBuilder();
        var state = S(story, "state");
        text.Append(CultureInfo.InvariantCulture, $"Feature #{number} {Said(S(story, "title"))} of {project.FullName}. In the app: {Answers.Link(origin, FeaturePath(project.Id, number))}; on GitHub: {S(story, "web_url")}\n");
        text.Append(OthersAreQuoted).Append("\n\n");
        StateAndWhy(text, state, S(story, "reason"));
        if (B(story, "stopped_by_owner"))
        {
            text.Append("The owner stopped it.\n");
        }

        if (story["branch"] is JsonObject branch)
        {
            text.Append(CultureInfo.InvariantCulture, $"Its branch: {S(branch, "name")}, at {Short(S(branch, "commit"))}.\n");
        }

        PullRequest(text, story["pull_request"]);
        if (story["merge"] is JsonObject merge)
        {
            text.Append(CultureInfo.InvariantCulture, $"Merge is offered: into {S(merge, "into")}, naming head {S(merge, "head_commit")}.\n");
        }

        var cards = Each(story, "cards").ToList();
        text.Append(CultureInfo.InvariantCulture, $"\nIts {Plural(cards.Count, "card")}, in order:\n");
        foreach (var card in cards)
        {
            var cardNumber = (int)card["number"]!;
            text.Append(CultureInfo.InvariantCulture, $"- #{cardNumber} {Said(S(card, "title"))}: {State(S(card, "state"))}");
            if (S(card, "reason") is { } reason)
            {
                text.Append(CultureInfo.InvariantCulture, $", why: {Said(reason)}");
            }

            text.Append(CultureInfo.InvariantCulture, $". {Plural(L(card, "fix_rounds") ?? 0, "fix round")}, {Count(L(card, "tokens") ?? 0)} tokens. {Answers.Link(origin, CardPath(project.Id, cardNumber))}\n");
            foreach (var decision in Each(card, "decisions"))
            {
                var answer = decision["answer"] is JsonObject answered ? $"answered {S(answered, "answer")} on {Time(answered["answered_at"])}" : "not answered yet";
                // Its run and position name it to devflow_answer and devflow_send_back.
                text.Append(CultureInfo.InvariantCulture, $"   A decision marked for the owner, run {S(decision, "run_id")} position {L(decision, "position")}, {answer}{Asked(decision)}: chose {Said(S(decision, "chosen"))} over {Said(S(decision, "alternative"))}, because {Said(S(decision, "why"))}");
                if (S(decision, "reviewer_view") is { } view)
                {
                    text.Append(CultureInfo.InvariantCulture, $"; the reviewer's view: {Said(view)}");
                }

                text.Append(".\n");
            }

            if (card["sent_back"] is JsonObject sent)
            {
                text.Append(CultureInfo.InvariantCulture, $"   Sent back {Plural(L(sent, "times") ?? 0, "time")}.\n");
            }
        }

        Runs(text, story, "feature", project, number, origin);
        Reviews(text, story);
        Rounds(text, story);
        CiFailures(text, story);
        return text.ToString().TrimEnd();
    }

    private static void StateAndWhy(StringBuilder text, string? state, string? reason)
    {
        text.Append(CultureInfo.InvariantCulture, $"State: {State(state)}.");
        if (Banner(state) is { } banner)
        {
            text.Append(' ').Append(banner);
        }

        text.Append('\n');
        if (reason is not null)
        {
            text.Append(state == "stopped" ? "Why it stopped, as the page says it: " : "Why, as the page says it: ").Append(Said(reason)).Append('\n');
        }
    }

    private static void PullRequest(StringBuilder text, JsonNode? pull) =>
        text.Append(pull is JsonObject pr
            ? string.Create(CultureInfo.InvariantCulture, $"Pull request: #{(int)pr["number"]!}, {S(pr, "url")}\n")
            : "Pull request: none opened yet.\n");

    /// <summary>The last run in full, its check among it, then the others, newest first.</summary>
    private static void Runs(StringBuilder text, JsonNode story, string of, Project project, int number, string origin)
    {
        var runs = Each(story, "runs").ToList();
        if (runs.Count == 0)
        {
            text.Append("\nNo run yet.\n");
            return;
        }

        var last = runs[0];
        text.Append("\nThe last run: ");
        Run(text, last, of);
        if (last["check"] is JsonObject check)
        {
            var exit = L(check, "exit_code");
            if (check["trial"] is JsonObject trial)
            {
                Trial(text, check, trial, exit);
            }
            else
            {
                text.Append("   Its check: ").Append(Exit(exit)).Append(B(check, "own_recipe") ? ", checked on its own recipe.\n" : ".\n");
            }

            var failures = S(check, "failures");
            var output = failures ?? S(check, "output");
            if (!string.IsNullOrWhiteSpace(output) && exit != 0)
            {
                text.Append(Quoted(failures is null ? "the check's output, its last lines" : "the check's output, the lines that show what failed", Tail(output, OutputLines))).Append('\n');
            }

            TrialLogHint(text, last, of, project, number);
        }

        if (S(last, "stderr_tail") is { Length: > 0 } stderr && S(last, "result") is not ("succeeded" or null))
        {
            text.Append(Quoted("the worker's last lines of error output", Tail(stderr, OutputLines))).Append('\n');
        }

        LogHint(text, last, of, project, number);
        if (runs.Count > 1)
        {
            text.Append(CultureInfo.InvariantCulture, $"Earlier runs, newest first:\n");
            foreach (var run in runs.Skip(1))
            {
                text.Append("- ");
                Run(text, run, of);
                LogHint(text, run, of, project, number);
                TrialLogHint(text, run, of, project, number);
            }
        }
    }

    private static void Run(StringBuilder text, JsonNode run, string of)
    {
        text.Append(CultureInfo.InvariantCulture, $"{Kind(S(run, "kind"))}, {Result(S(run, "result"))}, run {S(run, "id")} on {S(run, "worker")}, started {Time(run["started_at"])}");
        if (L(run, "duration_ms") is { } ms)
        {
            text.Append(CultureInfo.InvariantCulture, $", took {Took(ms)}");
        }

        if (L(run, "tokens") is { } tokens)
        {
            text.Append(CultureInfo.InvariantCulture, $", {Count(tokens)} tokens and {Count(L(run, "cache_reads") ?? 0)} cache reads");
        }

        if (S(run, "head_commit") is { } head)
        {
            text.Append(CultureInfo.InvariantCulture, $", left {Short(head)}");
        }

        text.Append(".\n");
        if (S(run, "reason") is { } reason)
        {
            text.Append("   Its reason: ").Append(Said(reason)).Append('.');
            if (run["in_card"] is JsonValue inCard)
            {
                text.Append((bool)inCard
                    ? of == "card" ? " It lay in the card, which has to change." : " It lay in the job, so the feature waits for you."
                    : of == "card" ? " It lay outside the card, so it goes back in the queue." : " It lay outside the job, so it runs again.");
            }

            text.Append('\n');
        }
    }

    /// <summary>A check a trial ran on a worker built from the card's own recipe: the trial's run,
    /// whose log is the check's, how it ended and its exit code, or that it never ran the check.</summary>
    private static void Trial(StringBuilder text, JsonNode check, JsonNode trial, long? exit)
    {
        var state = S(trial, "state");
        text.Append("   Its check: ").Append(Exit(exit)).Append(". ");
        text.Append(S(trial, "run_id") is { } run
            ? string.Create(CultureInfo.InvariantCulture, $"Checked on its own recipe, trial run {run}, which {(state == "lost" ? "was lost" : state)}")
            : string.Create(CultureInfo.InvariantCulture, $"Checked on its own recipe, by a trial that {(state == "lost" ? "was lost" : state)} before a worker ran its check, so it has no run and no log"));
        text.Append(exit is null && S(check, "output") is { Length: > 0 } ? "; what the trial stored is below.\n" : ".\n");
    }

    private static string Exit(long? exit) => exit is { } code ? string.Create(CultureInfo.InvariantCulture, $"exit {code}") : "no exit code";

    /// <summary>Where the whole log of the trial that ran a run's check on its own recipe is read,
    /// for a trial whose run has one.</summary>
    private static void TrialLogHint(StringBuilder text, JsonNode run, string of, Project project, int number)
    {
        if (run["check"]?["trial"] is JsonObject trial && S(trial, "run_id") is { } trialRun && B(trial, "has_log"))
        {
            text.Append(CultureInfo.InvariantCulture, $"   The trial's whole log, its check's: devflow_run_log with project {project.Id}, run {trialRun} and {of} {number}.\n");
        }
    }

    private static void LogHint(StringBuilder text, JsonNode run, string of, Project project, int number)
    {
        if (B(run, "has_log"))
        {
            text.Append(CultureInfo.InvariantCulture, $"   Its log: devflow_run_log with project {project.Id}, run {S(run, "id")} and {of} {number}.\n");
        }
        else if (B(run, "log_pruned"))
        {
            text.Append("   Its log was deleted once kept its 90 days.\n");
        }
    }

    private static void Report(StringBuilder text, JsonNode? report)
    {
        if (report is not JsonObject)
        {
            return;
        }

        text.Append(CultureInfo.InvariantCulture, $"\nThe latest report, {S(report, "outcome")?.ToLowerInvariant()}:\n");
        if (S(report, "stopped_reason") is { Length: > 0 } stopped)
        {
            text.Append(Quoted("the agent's report, why it stopped", stopped)).Append('\n');
        }

        if (S(report, "summary") is { Length: > 0 } summary)
        {
            text.Append(Quoted("the agent's report, its summary", summary)).Append('\n');
        }

        var tasks = Each(report, "tasks").ToList();
        if (tasks.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"   Tasks, {tasks.Count(t => B(t, "done"))} of {tasks.Count} done: ");
            text.Append(string.Join("; ", tasks.Select(t => $"{Said(S(t, "text"))} {(B(t, "done") ? "done" : "not done")}"))).Append(".\n");
        }

        var decisions = Each(report, "decisions").ToList();
        foreach (var decision in decisions)
        {
            text.Append(CultureInfo.InvariantCulture, $"   A decision{(B(decision, "for_owner") ? " marked for the owner" : "")}{Asked(decision)}: chose {Said(S(decision, "chosen"))} over {Said(S(decision, "alternative"))}, because {Said(S(decision, "why"))}.\n");
        }

        if (decisions.Count == 0)
        {
            text.Append("   It recorded no decision.\n");
        }
    }

    private static void Reviews(StringBuilder text, JsonNode story)
    {
        var reviews = Each(story, "reviews").ToList();
        if (reviews.Count == 0)
        {
            return;
        }

        text.Append("\nReviews, newest first:\n");
        foreach (var review in reviews)
        {
            var findings = Each(review, "findings").ToList();
            text.Append(CultureInfo.InvariantCulture, $"- {Verdict(S(review, "verdict"))} on {Short(S(review, "commit"))}, {(B(review, "current") ? "the head" : "an older commit")}, {Time(review["reviewed_at"])}, {Plural(findings.Count(f => B(f, "blocking")), "blocking finding")} of {findings.Count}.\n");
            if (S(review, "summary") is { Length: > 0 } summary)
            {
                text.Append(Quoted("the reviewer, its summary", summary)).Append('\n');
            }

            foreach (var finding in findings)
            {
                text.Append(Quoted(
                    string.Create(CultureInfo.InvariantCulture, $"the reviewer, a {(B(finding, "blocking") ? "blocking" : "non-blocking")} finding at {S(finding, "file")}:{L(finding, "line")}"),
                    $"{S(finding, "what")}\nWhy: {S(finding, "why")}")).Append('\n');
            }

            foreach (var view in Each(review, "for_owner"))
            {
                text.Append(Quoted("the reviewer, its view on a decision for the owner", $"{S(view, "decision")}: {S(view, "view")}")).Append('\n');
            }
        }
    }

    private static void Rounds(StringBuilder text, JsonNode story)
    {
        var rounds = Each(story, "rounds").ToList();
        if (rounds.Count == 0)
        {
            return;
        }

        text.Append(CultureInfo.InvariantCulture, $"\nFix rounds, newest first, at most {L(story, "most_rounds")}:\n");
        foreach (var round in rounds)
        {
            var which = L(round, "round") is { } n ? string.Create(CultureInfo.InvariantCulture, $"Round {n}") : "A fix outside the rounds";
            text.Append(CultureInfo.InvariantCulture, $"- {which}, run {S(round, "run_id")}: {Result(S(round, "result"))}{(S(round, "fixed_commit") is { } fixedAt ? $", fixed at {Short(fixedAt)}" : "")}.\n");
            foreach (var comment in Each(round, "comments"))
            {
                text.Append(Quoted("GitHub, a comment the fix took", (string?)comment ?? "")).Append('\n');
            }

            foreach (var reply in Each(round, "replies"))
            {
                text.Append(Quoted($"the agent's report, its reply to {S(reply, "to") ?? "a comment"}", S(reply, "answer") ?? "")).Append('\n');
            }
        }
    }

    private static void CiFailures(StringBuilder text, JsonNode story)
    {
        foreach (var failure in Each(story, "ci_failures").Where(f => B(f, "current")))
        {
            text.Append(CultureInfo.InvariantCulture, $"\nCI failed on {Short(S(failure, "commit"))}, the head, as read {Time(failure["read_at"])}:\n");
            foreach (var job in Each(failure, "jobs"))
            {
                text.Append(CultureInfo.InvariantCulture, $"- The job {Said(S(job, "name"))}{(S(job, "url") is { } url ? $", {url}" : "")}:\n");
                if (S(job, "lines") is { Length: > 0 } lines)
                {
                    text.Append(Quoted("CI's log on GitHub", Tail(lines, OutputLines))).Append('\n');
                }
            }
        }
    }

    private static void Reading(StringBuilder text, JsonNode? reading)
    {
        if (reading is not JsonObject)
        {
            return;
        }

        var questions = Each(reading, "questions").ToList();
        text.Append(CultureInfo.InvariantCulture, $"\nIts reading, {Time(reading["read_at"])}: {S(reading, "outcome")}, {Plural(questions.Count, "question")}.\n");
        foreach (var question in questions)
        {
            text.Append(CultureInfo.InvariantCulture, $"- {Said(S(question, "question"))}, recommended {Said(S(question, "recommendation"))} because {Said(S(question, "why"))}");
            if (S(question, "answer") is { Length: > 0 } answer)
            {
                text.Append(CultureInfo.InvariantCulture, $"; answered {Said(answer)}");
            }

            text.Append(".\n");
        }
    }
}