using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using Agents.Tools;

using PlatformAuth;

using static Agents.Tests.ReviewToolCall;

// The tests the card #669 names are named as it names them, rather than in the service's own
// PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace Agents.Tests;

/// <summary>
/// The Dev flow tools at everything, which Claude Code asks the owner about on every call: what
/// each asks Dev flow, and the text it answers, against Dev flow answered from memory. Whether Dev
/// flow takes an everything token at each route, and refuses a change token, is Dev flow's own test,
/// <c>tests/DevFlow.Tests/AgentEverythingTests.cs</c>.
/// </summary>
public sealed class DevflowEverythingToolTests
{
    private const string Origin = "https://platform.test";

    private static readonly string[] EverythingTools = ["devflow_run", "devflow_send_back", "devflow_answer", "devflow_mark_done", "devflow_merge", "devflow_change_settings"];

    private const string Head = "0123456789abcdef0123456789abcdef01234567";

    private static readonly Guid Run = Guid.Parse("0190a8f0-0000-7000-8000-0000000000a1");

    private static readonly Guid CardId = Guid.Parse("0190a8f0-0000-7000-8000-0000000000c1");

    private static readonly Guid ReadingId = Guid.Parse("0190a8f0-0000-7000-8000-0000000000d1");

    /// <summary>Dev flow with card 20 on its own, feature 56, and each change answered 204, or with
    /// what the route answers where it answers a body.</summary>
    private static FakeDevflow Accepting()
    {
        var devflow = new FakeDevflow
        {
            Answer = sent => (sent.Method, sent.PathAndQuery) switch
            {
                ("GET", _) => null,
                (_, var path) when path.EndsWith("/stop-now", StringComparison.Ordinal) => FakeReview.Json(HttpStatusCode.OK, new JsonObject { ["stopped"] = 2 }),
                (_, var path) when path.EndsWith("/runs/" + Run + "/stop", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.Accepted),
                (_, var path) when path.EndsWith("/schedules", StringComparison.Ordinal) => FakeReview.Json(HttpStatusCode.OK, Schedules(sent.Body!)),
                (_, var path) when path.EndsWith("/run-settings", StringComparison.Ordinal) => FakeReview.Json(HttpStatusCode.OK, Merged(StoredSettings(), sent.Body!.AsObject())),
                _ => new HttpResponseMessage(HttpStatusCode.NoContent),
            },
        };
        devflow.Routes[FakeDevflow.Project("/cards/20")] = new JsonObject { ["number"] = 20, ["state"] = "queued" };
        devflow.Routes[FakeDevflow.Project("/features/56")] = new JsonObject { ["number"] = 56, ["state"] = "ready" };
        devflow.Routes[FakeDevflow.Project("/settings")] = StoredSettings();
        devflow.Routes[FakeDevflow.Project("/schedules")] = new JsonObject
        {
            ["runs_by"] = "schedule",
            ["time_zone"] = "Europe/Stockholm",
            ["schedules"] = new JsonArray(Window("Nights", "22:00", "06:00")),
        };
        return devflow;
    }

    private static JsonObject Window(string name, string from, string to) => new()
    {
        ["id"] = "0190a8f0-0000-7000-8000-0000000000e1",
        ["name"] = name,
        ["days"] = new JsonArray("mon", "tue"),
        ["from"] = from,
        ["to"] = to,
        ["active"] = true,
    };

    /// <summary>What the schedules route answers to a body: what it took.</summary>
    private static JsonObject Schedules(JsonNode body) => new()
    {
        ["runs_by"] = body["runs_by"]!.DeepClone(),
        ["time_zone"] = "Europe/Stockholm",
        ["schedules"] = body["schedules"]!.DeepClone(),
    };

    /// <summary>A project's settings, as Dev flow answers them, with what protects the owner.</summary>
    private static JsonObject StoredSettings() => new()
    {
        ["model_reading"] = "opus",
        ["model_building"] = "opus",
        ["model_reviewing"] = "opus",
        ["run_budget_usd"] = 25,
        ["daily_token_budget"] = 5_000_000,
        ["api_daily_usd"] = null,
        ["runs_on"] = "subscription",
        ["trusted_logins"] = new JsonArray(new JsonObject { ["login"] = "octo-owner", ["mine"] = true }),
        ["wait_paths"] = new JsonArray(".github/**"),
        ["pickup_label"] = "devflow",
    };

    private static JsonObject Merged(JsonObject stored, JsonObject change)
    {
        foreach (var (field, value) in change)
        {
            stored[field] = value?.DeepClone();
        }

        return stored;
    }

    /// <summary>The changes the tools sent, each as method, path and body.</summary>
    private static List<(string Method, string Path, string? Body)> Changes(FakeDevflow devflow) =>
        [.. devflow.Requests.Where(sent => sent.Method != "GET").Select(sent => (sent.Method, sent.PathAndQuery, sent.Body?.ToJsonString()))];

    [Fact]
    public async Task Every_devflow_everything_tool_carries_requires_user_interaction()
    {
        await using var agents = await Harness.Start(devflow: Accepting());

        // An everything key sees each, marked so Claude Code asks every time, and none read-only.
        await using var everything = await agents.Connect(agents.Core.NewKey(Level.Everything));
        var listed = (await everything.ListToolsAsync(cancellationToken: Ct)).ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        foreach (var name in EverythingTools)
        {
            Assert.True(listed.ContainsKey(name), name);
            var meta = listed[name].ProtocolTool.Meta;
            Assert.NotNull(meta);
            Assert.True(meta.TryGetPropertyValue(ToolLevels.RequiresUserInteraction, out var mark), name);
            Assert.Equal(JsonValueKind.True, mark!.GetValueKind());
            Assert.NotEqual(true, listed[name].ProtocolTool.Annotations?.ReadOnlyHint);
        }

        // Every other Dev flow tool is unmarked.
        foreach (var (name, tool) in listed.Where(pair => pair.Key.StartsWith("devflow_", StringComparison.Ordinal) && !EverythingTools.Contains(pair.Key)))
        {
            Assert.False(tool.ProtocolTool.Meta?.ContainsKey(ToolLevels.RequiresUserInteraction) ?? false, name);
        }

        // A change key sees none of them, and a call is refused as a tool it does not have, with
        // nothing sent to Dev flow.
        foreach (var level in new[] { Level.Read, Level.Change })
        {
            await using var below = await agents.Connect(agents.Core.NewKey(level));
            var seen = (await below.ListToolsAsync(cancellationToken: Ct)).Select(tool => tool.Name).ToList();
            Assert.All(EverythingTools, name => Assert.DoesNotContain(name, seen));
            await Assert.ThrowsAnyAsync<Exception>(async () => await below.CallToolAsync("devflow_merge", new Dictionary<string, object?> { ["number"] = 20, ["head_commit"] = Head }, cancellationToken: Ct));
        }
    }

    [Fact]
    public async Task Devflow_merge_shows_the_commit_and_what_it_merges()
    {
        var devflow = Accepting();
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything));

        // head_commit is a parameter it needs, and the description has Claude show the owner the
        // confirmation, and the commit, before it calls it.
        var merge = (await client.ListToolsAsync(cancellationToken: Ct)).Single(tool => tool.Name == "devflow_merge").ProtocolTool;
        var schema = merge.InputSchema;
        Assert.True(schema.GetProperty("properties").TryGetProperty("head_commit", out _));
        Assert.Contains("head_commit", schema.GetProperty("required").EnumerateArray().Select(each => each.GetString()));
        Assert.Contains("Before calling it, show the owner what it merges and ask him", merge.Description, StringComparison.Ordinal);
        Assert.Contains("merge confirmation", merge.Description, StringComparison.Ordinal);
        Assert.Contains("Pass the head_commit he was shown", merge.Description, StringComparison.Ordinal);

        // A card's merge and a feature's each go to Dev flow's own merge with the commit given.
        var card = await Text(client, "devflow_merge", new() { ["number"] = 20, ["head_commit"] = Head });
        Assert.Contains($"Merged card #20 into its base at {Head}, through Dev flow as the owner's GitHub account.", card, StringComparison.Ordinal);
        Assert.Contains($"{Origin}/devflow/projects/{FakeDevflow.ProjectId}/cards/20", card, StringComparison.Ordinal);
        var feature = await Text(client, "devflow_merge", new() { ["number"] = 56, ["head_commit"] = Head });
        Assert.Contains("Merged feature #56 into its default branch", feature, StringComparison.Ordinal);
        Assert.Equal(
            [
                ("POST", FakeDevflow.Project("/cards/20/merge"), $$"""{"head_commit":"{{Head}}"}"""),
                ("POST", FakeDevflow.Project("/features/56/merge"), $$"""{"head_commit":"{{Head}}"}"""),
            ],
            Changes(devflow));

        // Dev flow's own checks decide: its refusal, the head having moved, is the tool's answer.
        devflow.Answer = sent => sent.Method == "POST"
            ? FakeReview.Json(HttpStatusCode.Conflict, new JsonObject { ["status"] = 409, ["title"] = "The pull request has changed since this was shown", ["detail"] = "Its head is now 89abcde." })
            : null;
        var moved = await Error(client, "devflow_merge", new() { ["number"] = 20, ["head_commit"] = Head });
        Assert.Contains("Dev flow refused it (409): The pull request has changed since this was shown", moved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Devflow_merge_waits_for_a_slow_github_and_never_says_a_merge_it_did_not_see_failed()
    {
        // Dev flow's merge waits on GitHub before it answers. The tool waits for it longer than a
        // read is given, so a slow GitHub is a merge done, not Dev flow down.
        var devflow = Accepting();
        devflow.Delay = sent => sent.Method == "POST" ? TimeSpan.FromMilliseconds(600) : TimeSpan.Zero;
        await using var agents = await Harness.Start(devflow: devflow, waits: new(Read: TimeSpan.FromMilliseconds(300), Change: TimeSpan.FromSeconds(2)));
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything));

        Assert.Contains("Merged card #20", await Text(client, "devflow_merge", new() { ["number"] = 20, ["head_commit"] = Head }), StringComparison.Ordinal);

        // When even that wait runs out, the answer says the merge may have gone through and has
        // it read before anything is tried again, so the owner is not asked to approve it twice.
        devflow.Delay = sent => sent.Method == "POST" ? TimeSpan.FromSeconds(6) : TimeSpan.Zero;
        var unknown = await Error(client, "devflow_merge", new() { ["number"] = 20, ["head_commit"] = Head });
        Assert.Contains("Dev flow did not answer in time", unknown, StringComparison.Ordinal);
        Assert.Contains("may still have happened", unknown, StringComparison.Ordinal);
        Assert.DoesNotContain("try this one again later", unknown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Devflow_card_shows_the_commit_a_card_merges_at()
    {
        var devflow = Accepting();
        devflow.Routes[FakeDevflow.Project("/cards/20")] = new JsonObject
        {
            ["number"] = 20,
            ["title"] = "Merge me",
            ["state"] = "waiting_for_owner",
            ["web_url"] = "https://github.com/Adamniels/Personal-platform/issues/20",
            ["pull_request"] = new JsonObject { ["number"] = 801, ["url"] = "https://github.com/p/801" },
        };
        devflow.Routes["/devflow/api/waiting"] = new JsonObject
        {
            ["cards"] = new JsonArray(new JsonObject
            {
                ["project_id"] = FakeDevflow.ProjectId.ToString(),
                ["number"] = 20,
                ["pull_request_number"] = 801,
                ["pull_request_url"] = "https://github.com/p/801",
                ["head_commit"] = Head,
                ["base"] = "feature-656",
                ["can_merge"] = true,
            }),
        };
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Read));

        var story = await Text(client, "devflow_card", new() { ["number"] = 20 });
        Assert.Contains($"Its merge: pull request #801, https://github.com/p/801, into feature-656, head_commit {Head}. Merge is offered", story, StringComparison.Ordinal);
        Assert.Contains("call devflow_merge with this head_commit", story, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Devflow_run_starts_runs_and_stops()
    {
        var devflow = Accepting();
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything));

        Assert.Contains("Started #30 of Adamniels/Personal-platform", await Text(client, "devflow_run", new() { ["action"] = "start", ["number"] = 30 }), StringComparison.Ordinal);
        Assert.Contains("card #20 runs now", await Text(client, "devflow_run", new() { ["action"] = "now", ["number"] = 20 }), StringComparison.Ordinal);
        Assert.Contains("feature #56 keeps to", await Text(client, "devflow_run", new() { ["action"] = "by_schedule", ["number"] = 56 }), StringComparison.Ordinal);
        Assert.Contains("runs again", await Text(client, "devflow_run", new() { ["action"] = "again", ["number"] = 20 }), StringComparison.Ordinal);
        Assert.Contains($"Asked run {Run}", await Text(client, "devflow_run", new() { ["action"] = "stop", ["run"] = Run.ToString() }), StringComparison.Ordinal);
        Assert.Contains("asked 2 runs of it under way to stop", await Text(client, "devflow_run", new() { ["action"] = "stop_now" }), StringComparison.Ordinal);

        Assert.Equal(
            [
                ("POST", FakeDevflow.Project("/board/30/start"), "{}"),
                ("POST", FakeDevflow.Project("/cards/20/run-now"), null),
                ("DELETE", FakeDevflow.Project("/features/56/run-now"), null),
                ("POST", FakeDevflow.Project("/cards/20/run-again"), null),
                ("POST", FakeDevflow.Project($"/runs/{Run}/stop"), null),
                ("POST", FakeDevflow.Project("/stop-now"), null),
            ],
            Changes(devflow));
        Assert.All(devflow.Requests, sent => Assert.False(sent.HasOrigin));

        // What it cannot tell is refused before Dev flow is asked.
        var before = devflow.Requests.Count;
        Assert.Contains("action is one of", await Error(client, "devflow_run", new() { ["action"] = "merge", ["number"] = 20 }), StringComparison.Ordinal);
        Assert.Contains("stop needs run", await Error(client, "devflow_run", new() { ["action"] = "stop" }), StringComparison.Ordinal);
        Assert.Equal(before + 1, devflow.Requests.Count);
        Assert.Contains("no card or feature #99", await Error(client, "devflow_run", new() { ["action"] = "now", ["number"] = 99 }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Devflow_send_back_and_mark_done_post_as_the_owner()
    {
        var devflow = Accepting();
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything));

        const string Comment = "Use the existing helper, not a new one.";
        Assert.Contains("Sent card #20 back", await Text(client, "devflow_send_back", new() { ["number"] = 20, ["comment"] = Comment }), StringComparison.Ordinal);
        Assert.Contains("Sent feature #56 back", await Text(client, "devflow_send_back", new() { ["number"] = 56, ["comment"] = Comment }), StringComparison.Ordinal);
        Assert.Contains("Sent decision 1 of run", await Text(client, "devflow_send_back", new() { ["number"] = 56, ["comment"] = Comment, ["run"] = Run.ToString(), ["position"] = 1 }), StringComparison.Ordinal);
        Assert.Contains("Marked #40 of Adamniels/Personal-platform done", await Text(client, "devflow_mark_done", new() { ["number"] = 40 }), StringComparison.Ordinal);

        var body = $$"""{"comment":"{{Comment}}"}""";
        Assert.Equal(
            [
                ("POST", FakeDevflow.Project("/cards/20/send-back"), body),
                ("POST", FakeDevflow.Project("/features/56/send-back"), body),
                ("POST", FakeDevflow.Project($"/features/56/decisions/{Run}/1/send-back"), body),
                ("POST", FakeDevflow.Project("/board/40/done"), "{}"),
            ],
            Changes(devflow));

        Assert.Contains("needs both run", await Error(client, "devflow_send_back", new() { ["number"] = 56, ["comment"] = Comment, ["position"] = 1 }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Devflow_answer_answers_questions_and_decisions()
    {
        var devflow = Accepting();
        devflow.Routes["/devflow/api/waiting"] = new JsonObject
        {
            ["question_cards"] = new JsonArray(new JsonObject
            {
                ["id"] = CardId.ToString(),
                ["project_id"] = FakeDevflow.ProjectId.ToString(),
                ["number"] = 20,
                ["reading_id"] = ReadingId.ToString(),
                ["questions"] = new JsonArray(
                    new JsonObject { ["question"] = "Which table?", ["recommendation"] = "cards", ["why"] = "It exists." },
                    new JsonObject { ["question"] = "Which colour?", ["recommendation"] = "blue", ["why"] = "The theme." }),
            }),
        };
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything));

        var answered = await Text(client, "devflow_answer", new()
        {
            ["number"] = 20,
            ["answers"] = new object[] { new Dictionary<string, object> { ["accept"] = true }, new Dictionary<string, object> { ["text"] = "Green, as the logo." } },
        });
        Assert.Contains("Answered #20 of Adamniels/Personal-platform's questions", answered, StringComparison.Ordinal);
        Assert.Contains("- \"Which table?\": \"cards\" (recommended)", answered, StringComparison.Ordinal);
        Assert.Contains("- \"Which colour?\": \"Green, as the logo.\"", answered, StringComparison.Ordinal);
        Assert.Contains("fine as it is", await Text(client, "devflow_answer", new() { ["number"] = 56, ["run"] = Run.ToString(), ["position"] = 0 }), StringComparison.Ordinal);

        Assert.Equal(
            [
                ("POST", $"/devflow/api/cards/{CardId}/answers", $$"""{"reading_id":"{{ReadingId}}","answers":[{"accept":true},{"text":"Green, as the logo."}]}"""),
                ("POST", FakeDevflow.Project($"/features/56/decisions/{Run}/0/fine"), null),
            ],
            Changes(devflow));

        // A card with no questions waiting is said so, and nothing is sent.
        Assert.Contains("has no questions waiting", await Error(client, "devflow_answer", new() { ["number"] = 21, ["answers"] = new object[] { new Dictionary<string, object> { ["accept"] = true } } }), StringComparison.Ordinal);
        Assert.Equal(2, Changes(devflow).Count);
    }

    [Fact]
    public async Task Devflow_change_settings_sends_the_schedule_models_and_budgets_alone()
    {
        var devflow = Accepting();
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything));

        // A model and the daily budget switched off: the run settings route gets the six, the rest
        // as stored, and nothing else of the settings.
        var changed = await Text(client, "devflow_change_settings", new() { ["building"] = "sonnet", ["tokens"] = 0 });
        Assert.Contains("- model_building: opus to sonnet.", changed, StringComparison.Ordinal);
        Assert.Contains("- daily_token_budget: 5000000 to off.", changed, StringComparison.Ordinal);
        Assert.Contains($"{Origin}/devflow/projects/{FakeDevflow.ProjectId}/settings", changed, StringComparison.Ordinal);

        // Running always keeps the windows; a list given replaces them.
        Assert.Contains("It runs always, with 1 window", await Text(client, "devflow_change_settings", new() { ["when"] = "always" }), StringComparison.Ordinal);
        var windows = new object[] { new Dictionary<string, object> { ["name"] = "Days", ["days"] = new[] { "sat" }, ["from"] = "09:00", ["to"] = "17:00" } };
        Assert.Contains("\"Days\" sat 09:00 to 17:00", await Text(client, "devflow_change_settings", new() { ["schedules"] = windows }), StringComparison.Ordinal);

        var sent = Changes(devflow);
        Assert.Equal(
            [
                ("PUT", FakeDevflow.Project("/run-settings"), """{"model_reading":"opus","model_building":"sonnet","model_reviewing":"opus","run_budget_usd":25,"daily_token_budget":null,"api_daily_usd":null}"""),
                ("PUT", FakeDevflow.Project("/schedules"), """{"runs_by":"always","schedules":[{"id":"0190a8f0-0000-7000-8000-0000000000e1","name":"Nights","days":["mon","tue"],"from":"22:00","to":"06:00","active":true}]}"""),
                ("PUT", FakeDevflow.Project("/schedules"), """{"runs_by":"schedule","schedules":[{"name":"Days","days":["sat"],"from":"09:00","to":"17:00","active":true}]}"""),
            ],
            sent);
        Assert.DoesNotContain(devflow.Requests, request => request.Method != "GET" && request.PathAndQuery.EndsWith("/settings", StringComparison.Ordinal));

        Assert.Contains("Nothing to change", await Error(client, "devflow_change_settings", new()), StringComparison.Ordinal);
    }
}