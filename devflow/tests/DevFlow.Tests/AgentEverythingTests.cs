using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Tests.Features;
using DevFlow.Tests.PullRequests;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;
using PlatformAuth;

using Merged = DevFlow.Tests.Merging.Merged;

// The tests below are named as the card that asked for them names them, #669, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests;

/// <summary>
/// The routes Dev flow opens at <c>everything</c>, the owner's table's last column, each called as
/// the MCP service calls it: refused to a read or a change token, and answered to an everything token
/// as the owner is from the page. Merging takes the commit the owner was shown, as from the page; the
/// models and budgets have a route of their own; and the full settings, which hold what protects the
/// owner, never take an agent token. See "Agents" in devflow/README.md.
/// </summary>
public sealed class AgentEverythingTests
{
    /// <summary>Every one of the full settings route's twenty-six, none at a new project's value
    /// where it has a choice, the owner's linked login among the trusted accounts.</summary>
    private static JsonObject FullSettings() => new()
    {
        ["pickup_label"] = "pick-me",
        ["hold_label"] = "wait-a-bit",
        ["attention_label"] = "look-here",
        ["review_label"] = "mine-to-see",
        ["owner_task_label"] = "my-step",
        ["waits_for_owner"] = "sometimes",
        ["wait_when_marked"] = true,
        ["wait_when_paths"] = true,
        ["wait_when_decision"] = false,
        ["wait_paths"] = new JsonArray("docs/**", ".github/**"),
        ["trusted_logins"] = new JsonArray("octo-owner", "octo-friend"),
        ["model_reading"] = "haiku",
        ["model_building"] = "sonnet",
        ["model_reviewing"] = "sonnet",
        ["run_minutes"] = 45,
        ["run_turns"] = 120,
        ["run_budget_usd"] = 30,
        ["fix_rounds_card"] = 2,
        ["fix_rounds_feature"] = 1,
        ["questions"] = false,
        ["daily_token_budget"] = null,
        ["runs_on"] = "subscription",
        ["api_daily_usd"] = null,
        ["agents_change_ci"] = true,
        ["check_minutes"] = 40,
        ["rerun_failed_ci"] = false,
    };

    private static string SettingsPath(Guid project) => $"/devflow/api/projects/{project}/settings";

    private static async Task<JsonObject> Settings(Routes routes, Guid project)
    {
        var answer = await routes.App.Get(SettingsPath(project), Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, answer.Response.StatusCode);
        return JsonNode.Parse(await Harness.Body(answer))!.AsObject();
    }

    [Fact]
    public async Task Devflow_everything_routes_take_everything_and_refuse_change()
    {
        await using var routes = await Routes.Start();
        var project = await AgentLevelTests.Staged(routes);
        var some = Guid.CreateVersion7();
        string P(string rest) => $"/devflow/api/projects/{project}{rest}";

        // Each route under Settled on the card, in a state where the owner from the page is answered
        // the same each time, so the two answers can be put side by side: 999 is on no board, card
        // 50 and feature 10 are queued, and a run or a reading of some id is none of the caller's.
        var calls = new (string Method, string Path, string Body)[]
        {
            ("POST", P("/board/999/start"), "{}"),
            ("POST", P("/board/999/back_to_backlog"), "{}"),
            ("POST", P("/board/999/done"), "{}"),
            ("POST", P("/cards/50/run-now"), "{}"),
            ("DELETE", P("/cards/50/run-now"), "{}"),
            ("POST", P("/features/10/run-now"), "{}"),
            ("DELETE", P("/features/10/run-now"), "{}"),
            ("POST", P("/cards/50/run-again"), "{}"),
            ("POST", P("/features/10/run-again"), "{}"),
            ("POST", P("/cards/50/send-back"), """{"comment": " "}"""),
            ("POST", P("/features/10/send-back"), "{}"),
            ("POST", P("/cards/50/drop"), "{}"),
            ("POST", P("/cards/50/merge"), "{}"),
            ("POST", P("/features/10/merge"), "{}"),
            ("POST", P($"/runs/{some}/stop"), "{}"),
            ("POST", $"/devflow/api/cards/{some}/answers", "{}"),
            ("POST", P($"/features/10/decisions/{some}/0/fine"), "{}"),
            ("POST", P($"/features/10/decisions/{some}/0/send-back"), """{"comment": "Not this way."}"""),
            ("PUT", P("/schedules"), """{"runs_by": "always", "schedules": []}"""),
            ("POST", P("/stop-now"), "{}"),
        };
        foreach (var (method, path, body) in calls)
        {
            var call = $"{method} {path}";
            foreach (var level in new[] { Level.Read, Level.Change })
            {
                var refused = await routes.App.AsAgent(method, path, Contract.Agent(level), body);
                Assert.True(refused.Response.StatusCode == StatusCodes.Status403Forbidden, $"{call} answered a {level.Name()} token {refused.Response.StatusCode}");
                Assert.Contains("everything", await Harness.Body(refused), StringComparison.Ordinal);
            }

            var owner = await routes.App.AndRead(routes.App.SendJson(method, path, Contract.Token, body), project);
            var agent = await routes.App.AndRead(routes.App.AsAgent(method, path, Contract.Agent(Level.Everything), body), project);
            Assert.True(owner.Response.StatusCode == agent.Response.StatusCode, $"{call}: the owner had {owner.Response.StatusCode}, an everything token {agent.Response.StatusCode}");
            Assert.True(agent.Response.StatusCode is not (StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden), $"{call} refused an everything token");
            Assert.Equal(AgentLevelTests.WithoutTrace(await Harness.Body(owner)), AgentLevelTests.WithoutTrace(await Harness.Body(agent)));
        }

        // Every route here is one the level check holds, and none of them was missed.
        Assert.Equal(AgentLevelTests.EverythingRoutes.Count, calls.Length);

        // Another user's project is as missing to an agent of the owner's as to the owner.
        var bobs = await routes.Project(Routes.Bob, repository: 9002, name: "bobs");
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.AsAgent("POST", $"/devflow/api/projects/{bobs}/stop-now", Contract.Agent(Level.Everything))).Response.StatusCode);
    }

    [Fact]
    public async Task Merge_through_an_agent_needs_the_commit_shown()
    {
        // A card on its own that waits for the owner, CI having passed on its head and its review
        // approving it.
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(4)], signIn: true);
        var ran = await Built.Run(jobs, Built.Prepared());
        await Merged.Waits(jobs, "always");
        var head = (string)ran["head_commit"]!;
        Merged.Ci(jobs, head, Merged.GreenRuns, Merged.GreenStatuses);
        await Built.Review(jobs);
        var path = $"/devflow/api/projects/{jobs.Project}/cards/4/merge";
        Task<HttpContext> Merge(Level level, string? commit) =>
            jobs.Routes.App.AndRead(jobs.Routes.App.AsAgent("POST", path, Contract.Agent(level), JsonSerializer.Serialize(new { head_commit = commit })), jobs.Project);

        // A change token is refused by the level; without head_commit 422, and with a commit the
        // head has moved from 409, as from the page, nothing asked of GitHub.
        Assert.Equal(StatusCodes.Status403Forbidden, (await Merge(Level.Change, head)).Response.StatusCode);
        var missing = await Acting.Acting.Problem(await Merge(Level.Everything, null), StatusCodes.Status422UnprocessableEntity);
        Assert.Contains("head_commit", (string)missing["detail"]!, StringComparison.Ordinal);
        var moved = await Acting.Acting.Problem(await Merge(Level.Everything, new string('f', 40)), StatusCodes.Status409Conflict);
        Assert.Equal("The pull request has changed since this was shown", (string)moved["title"]!);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.Jobs.User), write => write.Kind == "merge");

        // With the commit shown, it merges as the owner's linked account, never as the app.
        Assert.Equal(StatusCodes.Status204NoContent, (await Merge(Level.Everything, head)).Response.StatusCode);
        var merge = Assert.Single(jobs.Fake.Writes(Jobs.Jobs.User), write => write.Kind == "merge");
        Assert.Equal((Jobs.Jobs.Owner, (string?)null, head), (merge.By, merge.Purpose, merge.Commit));
        Assert.DoesNotContain(jobs.Routes.Host.Calls, call => call.Operation == "ForWrite" && call.Argument == "Merge");
        Assert.Equal("done", (await Built.Card(jobs, 4)).State);
    }

    [Fact]
    public async Task Merge_of_a_feature_through_an_agent_needs_the_commit_shown()
    {
        await using var jobs = await FeatureMerging.Feature();
        var head = await FeatureMerging.Reviewed(jobs);
        var path = FeatureMerging.MergePath(jobs.Project);
        Task<HttpContext> Merge(Level level, string? commit) =>
            jobs.Routes.App.AndRead(jobs.Routes.App.AsAgent("POST", path, Contract.Agent(level), JsonSerializer.Serialize(new { head_commit = commit })), jobs.Project);

        // The confirmation, read at read, names the commit the merge must name.
        var confirmation = await jobs.Routes.App.AsAgent("GET", path, Contract.Agent(Level.Read));
        Assert.Equal(head, (string)JsonNode.Parse(await Harness.Body(confirmation))!["head_commit"]!);

        Assert.Equal(StatusCodes.Status403Forbidden, (await Merge(Level.Change, head)).Response.StatusCode);
        await Acting.Acting.Problem(await Merge(Level.Everything, null), StatusCodes.Status422UnprocessableEntity);
        var moved = await Acting.Acting.Problem(await Merge(Level.Everything, new string('f', 40)), StatusCodes.Status409Conflict);
        Assert.Equal(FeatureMerging.Changed, (string)moved["title"]!);
        Assert.Empty(FeatureMerging.Merges(jobs));

        Assert.Equal(StatusCodes.Status204NoContent, (await Merge(Level.Everything, head)).Response.StatusCode);
        var merge = Assert.Single(FeatureMerging.Merges(jobs));
        Assert.Equal((Jobs.Jobs.Owner, head), (merge.By, merge.Commit));
    }

    [Fact]
    public async Task Full_settings_route_refuses_every_agent_token()
    {
        await using var routes = await Routes.Start();
        var project = await AgentLevelTests.Staged(routes);
        var before = await Settings(routes, project);

        // Whatever the level, as a missing token, with nothing saved: the full route holds the
        // trusted accounts and the paths that wait for the owner.
        foreach (var level in new[] { Level.Read, Level.Change, Level.Everything })
        {
            var answer = await routes.App.AsAgent("PUT", SettingsPath(project), Contract.Agent(level), FullSettings().ToJsonString());
            Assert.True(answer.Response.StatusCode == StatusCodes.Status401Unauthorized, $"a {level.Name()} token had {answer.Response.StatusCode}");
        }

        Assert.Equal(before.ToJsonString(), (await Settings(routes, project)).ToJsonString());

        // The owner, from the page, still saves them.
        Assert.Equal(StatusCodes.Status200OK, (await routes.App.SendJson("PUT", SettingsPath(project), Contract.Token, FullSettings().ToJsonString())).Response.StatusCode);
        Assert.Equal("pick-me", (string)(await Settings(routes, project))["pickup_label"]!);
    }
}