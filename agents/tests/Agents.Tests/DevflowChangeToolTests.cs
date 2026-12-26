using System.Net;
using System.Text.Json.Nodes;

using Agents.Tools;

using PlatformAuth;

using static Agents.Tests.ReviewToolCall;

// The test the card #668 names is named as it names it, rather than in the service's own
// PascalCase, so the card's acceptance finds it by name.
#pragma warning disable CA1707

namespace Agents.Tests;

/// <summary>
/// The Dev flow tools at change, pausing, holding, prioritising, marking for review and reading a
/// project again, against Dev flow answered from memory: what each asks Dev flow, and the text it
/// answers. Whether Dev flow takes the token at each route, and writes as the owner, is Dev flow's
/// own test, <c>tests/DevFlow.Tests/AgentLevelTests.cs</c>.
/// </summary>
public sealed class DevflowChangeToolTests
{
    private const string Origin = "https://platform.test";

    private static readonly string[] ChangeTools = ["devflow_pause", "devflow_hold", "devflow_prioritise", "devflow_mark_for_review", "devflow_refresh"];

    private static readonly string ProjectPage = $"{Origin}/devflow/projects/{FakeDevflow.ProjectId}";

    /// <summary>Dev flow answering each change with 204.</summary>
    private static FakeDevflow Accepting() => new()
    {
        Answer = sent => sent.Method is "PUT" or "POST" ? new HttpResponseMessage(HttpStatusCode.NoContent) : null,
    };

    /// <summary>The changes the tools sent, each as method, path and body.</summary>
    private static List<(string Method, string Path, string? Body)> Changes(FakeDevflow devflow) =>
        [.. devflow.Requests.Where(sent => sent.Method != "GET").Select(sent => (sent.Method, sent.PathAndQuery, sent.Body?.ToJsonString()))];

    [Fact]
    public async Task Devflow_change_tools_carry_no_mark()
    {
        await using var agents = await Harness.Start(devflow: Accepting());

        // A change key sees each, and none asks every time.
        await using var change = await agents.Connect(agents.Core.NewKey(Level.Change));
        var listed = (await change.ListToolsAsync(cancellationToken: Ct)).ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        foreach (var name in ChangeTools)
        {
            Assert.True(listed.ContainsKey(name), name);
            Assert.False(listed[name].ProtocolTool.Meta?.ContainsKey(ToolLevels.RequiresUserInteraction) ?? false, name);
            Assert.NotEqual(true, listed[name].ProtocolTool.Annotations?.ReadOnlyHint);
        }

        // An everything key sees them as they are, unmarked too.
        await using var everything = await agents.Connect(agents.Core.NewKey(Level.Everything));
        var all = (await everything.ListToolsAsync(cancellationToken: Ct)).ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        Assert.All(ChangeTools, name => Assert.False(all[name].ProtocolTool.Meta?.ContainsKey(ToolLevels.RequiresUserInteraction) ?? false, name));

        // A read key sees none of them, and a call is refused as a tool it does not have.
        await using var read = await agents.Connect(agents.Core.NewKey(Level.Read));
        var forRead = (await read.ListToolsAsync(cancellationToken: Ct)).Select(tool => tool.Name).ToList();
        Assert.All(ChangeTools, name => Assert.DoesNotContain(name, forRead));
        await Assert.ThrowsAnyAsync<Exception>(async () => await read.CallToolAsync("devflow_hold", new Dictionary<string, object?> { ["number"] = 20 }, cancellationToken: Ct));
    }

    [Fact]
    public async Task Devflow_pause_pauses_and_continues_everything_or_one_project()
    {
        var devflow = Accepting();
        devflow.Routes["/devflow/api/paused"] = new JsonObject { ["paused"] = true, ["paused_at"] = "2026-12-25T08:00:00Z" };
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var everything = await Text(client, "devflow_pause", new());
        Assert.Contains("Paused every project", everything, StringComparison.Ordinal);
        Assert.Contains($"{Origin}/devflow/projects", everything, StringComparison.Ordinal);

        var one = await Text(client, "devflow_pause", new() { ["project"] = "personal-platform" });
        Assert.Contains("Paused Adamniels/Personal-platform", one, StringComparison.Ordinal);
        Assert.Contains(ProjectPage, one, StringComparison.Ordinal);

        // Continuing the project while everything is paused says it still waits.
        var continued = await Text(client, "devflow_pause", new() { ["project"] = "Adamniels/Personal-platform", ["paused"] = false });
        Assert.Contains("Continued Adamniels/Personal-platform", continued, StringComparison.Ordinal);
        Assert.Contains("Everything is still paused", continued, StringComparison.Ordinal);

        // Continuing everything names a project still paused on its own.
        devflow.Routes["/devflow/api/projects"] = new JsonObject
        {
            ["projects"] = new JsonArray(new JsonObject { ["id"] = FakeDevflow.ProjectId.ToString(), ["owner"] = "Adamniels", ["name"] = "Personal-platform", ["paused_at"] = "2026-12-25T08:00:00Z" }),
        };
        var all = await Text(client, "devflow_pause", new() { ["paused"] = false });
        Assert.Contains("Continued every project", all, StringComparison.Ordinal);
        Assert.Contains("Still paused on their own: Adamniels/Personal-platform.", all, StringComparison.Ordinal);

        Assert.Equal(
            [
                ("PUT", "/devflow/api/paused", """{"paused":true}"""),
                ("PUT", FakeDevflow.Project("/paused"), """{"paused":true}"""),
                ("PUT", FakeDevflow.Project("/paused"), """{"paused":false}"""),
                ("PUT", "/devflow/api/paused", """{"paused":false}"""),
            ],
            Changes(devflow));
        Assert.All(devflow.Requests, sent => Assert.False(sent.HasOrigin));
    }

    [Fact]
    public async Task Devflow_board_tools_call_the_boards_actions()
    {
        var devflow = Accepting();
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var held = await Text(client, "devflow_hold", new() { ["number"] = 20 });
        Assert.Contains("Held #20 of Adamniels/Personal-platform, on GitHub as the owner's account.", held, StringComparison.Ordinal);
        Assert.Contains(ProjectPage, held, StringComparison.Ordinal);
        Assert.Contains("Released #20", await Text(client, "devflow_hold", new() { ["number"] = 20, ["hold"] = false }), StringComparison.Ordinal);
        Assert.Contains("It is high now.", await Text(client, "devflow_prioritise", new() { ["number"] = 20, ["priority"] = "High" }), StringComparison.Ordinal);
        await Text(client, "devflow_prioritise", new() { ["number"] = 56, ["priority"] = "normal" });
        Assert.Contains("Marked for the owner's review #56", await Text(client, "devflow_mark_for_review", new() { ["number"] = 56 }), StringComparison.Ordinal);
        await Text(client, "devflow_mark_for_review", new() { ["number"] = 56, ["review"] = false });

        Assert.Equal(
            [
                ("POST", FakeDevflow.Project("/board/20/hold"), "{}"),
                ("POST", FakeDevflow.Project("/board/20/release"), "{}"),
                ("POST", FakeDevflow.Project("/board/20/priority"), """{"priority":"high"}"""),
                ("POST", FakeDevflow.Project("/board/56/priority"), """{"priority":"normal"}"""),
                ("POST", FakeDevflow.Project("/board/56/review"), "{}"),
                ("POST", FakeDevflow.Project("/board/56/unreview"), "{}"),
            ],
            Changes(devflow));

        // A priority that is none of the three is refused before Dev flow is asked.
        var before = devflow.Requests.Count;
        Assert.Contains("high, normal or low", await Error(client, "devflow_prioritise", new() { ["number"] = 20, ["priority"] = "urgent" }), StringComparison.Ordinal);
        Assert.Equal(before, devflow.Requests.Count);
    }

    [Fact]
    public async Task Devflow_board_tools_say_why_dev_flow_refused()
    {
        var devflow = new FakeDevflow
        {
            Answer = sent => sent.Method == "POST"
                ? new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = new StringContent(
                        new JsonObject { ["status"] = 409, ["title"] = "This is not offered for #20", ["detail"] = "The board, as Dev flow last read it, does not offer it. Read the board again." }.ToJsonString(),
                        System.Text.Encoding.UTF8,
                        "application/problem+json"),
                }
                : null,
        };
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var error = await Error(client, "devflow_hold", new() { ["number"] = 20 });
        Assert.Contains("Dev flow refused it (409): This is not offered for #20: The board, as Dev flow last read it, does not offer it. Read the board again.", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Devflow_refresh_reads_a_project_again()
    {
        var devflow = Accepting();
        await using var agents = await Harness.Start(devflow: devflow);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var read = await Text(client, "devflow_refresh", new());
        Assert.Contains("Dev flow read Adamniels/Personal-platform from GitHub again", read, StringComparison.Ordinal);
        Assert.Contains(ProjectPage, read, StringComparison.Ordinal);

        devflow.Answer = sent => sent.Method == "POST" ? new HttpResponseMessage(HttpStatusCode.Accepted) : null;
        Assert.Contains("still reading", await Text(client, "devflow_refresh", new() { ["project"] = FakeDevflow.ProjectId.ToString() }), StringComparison.Ordinal);

        Assert.Equal([("POST", FakeDevflow.Project("/refresh"), null), ("POST", FakeDevflow.Project("/refresh"), null)], Changes(devflow));
    }

    [Fact]
    public async Task Devflow_refresh_waits_for_dev_flow_longer_than_a_read_is_given()
    {
        // Dev flow's refresh waits for the read before it answers, by design, and answers 202 when
        // the read takes longer than its own wait. The tool waits for that answer, though it comes
        // later than a read's would have to, and says the read goes on, not that Dev flow is down.
        var devflow = Accepting();
        devflow.Answer = sent => sent.Method == "POST" ? new HttpResponseMessage(HttpStatusCode.Accepted) : null;
        devflow.Delay = sent => sent.Method == "POST" ? TimeSpan.FromMilliseconds(600) : TimeSpan.Zero;
        await using var agents = await Harness.Start(devflow: devflow, waits: new(Read: TimeSpan.FromMilliseconds(300), Change: TimeSpan.FromSeconds(10)));
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        Assert.Contains("still reading", await Text(client, "devflow_refresh", new()), StringComparison.Ordinal);

        // A read that takes longer than a read is given is Dev flow not answering in time.
        devflow.Delay = sent => sent.Method == "GET" ? TimeSpan.FromSeconds(3) : TimeSpan.Zero;
        Assert.Contains("Dev flow did not answer in time", await Error(client, "devflow_board", new()), StringComparison.Ordinal);
    }
}