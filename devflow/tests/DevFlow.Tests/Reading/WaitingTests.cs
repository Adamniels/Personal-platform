using System.Globalization;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Reading;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Reading;

/// <summary>
/// <c>GET /devflow/api/waiting</c>: what is stored for the caller, never the code host, with how
/// many things wait for them, whether their link needs renewing, and how old each project's picture
/// is. See "What waits" in devflow/README.md.
/// </summary>
public sealed class WaitingTests
{
    private static CancellationToken Ct => Reading.Ct;

    private static async Task<JsonObject> Waited(Routes routes)
    {
        var response = await routes.App.Get(Routes.WaitingPath, Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return JsonNode.Parse(await Harness.Body(response))!.AsObject();
    }

    private static string At(DateTimeOffset at) => at.ToString("yyyy-MM-ddTHH:mm:ss+00:00", CultureInfo.InvariantCulture);

    [Fact]
    public async Task TheListIsWhatIsStoredForTheCaller()
    {
        await using var routes = await Routes.Start();
        var mine = await routes.Project(Routes.User);
        await routes.Project(Routes.Bob, name: "bobs-repository");
        routes.Fake.Replace(Routes.User, Reading.Staging([]));
        Assert.Equal(ReadResult.Read, await routes.Read(mine, Routes.User));
        var readAt = routes.Time.GetUtcNow();
        // The code host is not asked again, and what it says now does not change the answer.
        routes.Fake.SetUnavailable(Routes.User, true);
        var asked = routes.Host.Calls.Count;

        var waited = await Waited(routes);

        Assert.Equal(asked, routes.Host.Calls.Count);
        var expected = new JsonObject
        {
            ["count"] = 0,
            ["needs_relink"] = false,
            // Only the caller's project, never Bob's.
            ["projects"] = new JsonArray(new JsonObject
            {
                ["id"] = mine.ToString(),
                ["owner"] = "Adamniels",
                ["name"] = "Personal-platform",
                ["last_success_at"] = At(readAt),
                ["stale"] = false,
                ["failing"] = false,
            }),
            // Nothing landed on the default branch, so nothing of Dev flow's own waits, and no
            // card of its own was built.
            ["own_items"] = new JsonArray(),
            ["cards"] = new JsonArray(),
            ["stopped_cards"] = new JsonArray(),
            // Nor a feature I stopped.
            ["stopped_features"] = new JsonArray(),
            ["refused_cards"] = new JsonArray(),
            ["failing_projects"] = new JsonArray(),
            ["decisions"] = new JsonArray(),
            // No feature of its own is ready or waits.
            ["features"] = new JsonArray(),
            // And no card of its own waits for answers.
            ["question_cards"] = new JsonArray(),
            // Nor has a check of its setup failed.
            ["setup_projects"] = new JsonArray(),
            ["setup_runs"] = new JsonArray(),
            // No feature of its own has a decision open, nor is any step of mine read, now or later.
            ["feature_decisions"] = new JsonArray(),
            ["steps"] = new JsonArray(),
            ["later"] = new JsonArray(),
        };
        Assert.True(JsonNode.DeepEquals(expected, waited), waited.ToJsonString());
    }

    [Fact]
    public async Task TheWaitingListHasNoRunnerItems()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        await Reading.Link(routes.Door, Routes.User, "Adamniels");
        routes.Fake.Replace(Routes.User, Reading.Staging([Reading.RunnersPull()]));

        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));

        // The runner's pull request costs nothing past the list: its conversation and its head's
        // checks are never asked for, since nothing reads them.
        Assert.DoesNotContain(routes.Host.Calls, call => call.Operation is "Comments" or "Statuses" or "CheckRuns");
        // Nothing stores an item of the runner's kind: its table is gone.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            Assert.False(await admin.QuerySingleAsync<bool>(new CommandDefinition(
                "SELECT to_regclass('public.waiting_items') IS NOT NULL", cancellationToken: Ct)));
        }

        // And the list answers only Dev flow's own: no runner item, and nothing counted for one.
        var waited = await Waited(routes);
        Assert.False(waited.ContainsKey("items"), waited.ToJsonString());
        Assert.Equal(0, (int)waited["count"]!);
        Assert.All(waited.Where(pair => pair.Key != "projects" && pair.Value is JsonArray), pair => Assert.Empty(pair.Value!.AsArray()));

        // Something of Dev flow's own beside it, the project stopped, is listed and counted, and it
        // is the one item there.
        await routes.Stop(project, Routes.User);
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));
        var beside = await Waited(routes);
        Assert.False(beside.ContainsKey("items"), beside.ToJsonString());
        Assert.Equal(1, (int)beside["count"]!);
        var own = Assert.Single(beside["own_items"]!.AsArray())!.AsObject();
        Assert.Equal("project_stopped", (string)own["kind"]!);
        Assert.Equal(project, (Guid)own["project_id"]!);
        Assert.All(beside.Where(pair => pair.Key is not ("projects" or "own_items") && pair.Value is JsonArray), pair => Assert.Empty(pair.Value!.AsArray()));
    }

    [Fact]
    public async Task TheRunnerRoutesAreGone()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        await Reading.Link(routes.Door, Routes.User, "Adamniels");
        routes.Fake.Replace(Routes.User, Reading.Staging([Reading.RunnersPull()]));
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));
        var id = Guid.CreateVersion7();

        var merge = await routes.App.SendJson("POST", $"/devflow/api/waiting/{id}/merge", Contract.Token, $$"""{"head_commit":"{{new string('a', 40)}}"}""");
        var sendBack = await routes.App.SendJson("POST", $"/devflow/api/waiting/{id}/send-back", Contract.Token, """{"comment":"Rename it."}""");
        var screenshot = await routes.App.Get($"/devflow/api/waiting/{id}/screenshots/item-desktop", Contract.Token);

        Assert.Equal(StatusCodes.Status404NotFound, merge.Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, sendBack.Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, screenshot.Response.StatusCode);
        // Not an item it could not find: no route answers there at all, and nothing was sent.
        var patterns = routes.App.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>().Select(endpoint => endpoint.RoutePattern.RawText ?? "");
        Assert.DoesNotContain(patterns, pattern => pattern.StartsWith("/devflow/api/waiting/{", StringComparison.Ordinal));
        Assert.DoesNotContain(routes.Host.Calls, call => call.Operation is "Merge" or "Comment");
    }

    [Fact]
    public async Task StoppedByYouIsListed()
    {
        // A card I stopped and one Dev flow stopped, twice failing in it: both are listed under
        // Stopped, and only mine says it was me.
        await using (var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1), Jobs.Jobs.Card(2)]))
        {
            var mine = (int)(await PullRequests.Built.Run(jobs, Jobs.StopRunTests.PreparedStopped()))["card"]!;
            await Stops.Stop.Run(jobs, Stops.Stop.InCard(), leaveNoCommit: true);
            await Stops.Stop.Run(jobs, Stops.Stop.InCard(), leaveNoCommit: true);

            var (_, list) = await PullRequests.Built.Get(jobs, "/devflow/api/waiting");
            var stopped = list!["stopped_cards"]!.AsArray();
            Assert.Equal(2, stopped.Count);
            var byMe = Assert.Single(stopped, card => (bool)card!["stopped_by_owner"]!)!;
            Assert.Equal(mine, (int)byMe["number"]!);
            Assert.Equal(DevFlow.Jobs.RunStore.StoppedByYou, (string)byMe["reason"]!);
            Assert.False((bool)Assert.Single(stopped, card => (int)card!["number"]! != mine)!["stopped_by_owner"]!);
            Assert.Null(byMe["feature_number"]);
            Assert.Empty(list["stopped_features"]!.AsArray());
        }

        // A feature whose whole review I stopped is listed, and counted, until I run it again.
        await using (var jobs = await Features.Ending.Feature())
        {
            await Features.Reviewing.Published(jobs);
            jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
            var (_, before) = await PullRequests.Built.Get(jobs, "/devflow/api/waiting");
            await PullRequests.Built.Run(jobs, Jobs.StopRunTests.PreparedStopped());

            var (_, list) = await PullRequests.Built.Get(jobs, "/devflow/api/waiting");
            var feature = Assert.Single(list!["stopped_features"]!.AsArray())!;
            Assert.Equal(Features.Ending.Parent, (int)feature["number"]!);
            Assert.Equal("reviewing", (string)feature["state"]!);
            Assert.Equal(DevFlow.Jobs.RunStore.StoppedByYou, (string)feature["reason"]!);
            Assert.Equal(jobs.Project, (Guid)feature["project_id"]!);
            Assert.NotNull(feature["title"]);
            Assert.NotNull(feature["stopped_at"]);
            Assert.Equal((int)before!["count"]! + 1, (int)list["count"]!);

            Assert.Equal(StatusCodes.Status204NoContent, (await Acting.RunAgainTests.RunFeatureAgain(jobs, Features.Ending.Parent)).Response.StatusCode);
            (_, list) = await PullRequests.Built.Get(jobs, "/devflow/api/waiting");
            Assert.Empty(list!["stopped_features"]!.AsArray());
        }
    }

    [Fact]
    public async Task AProjectNotReadForFiveMinutesIsStale()
    {
        await using var routes = await Routes.Start();
        var read = await routes.Project(Routes.User);
        var never = await routes.Project(Routes.User, repository: 9002, name: "zz-never-read");
        routes.Fake.Replace(Routes.User, Reading.Staging([]));
        Assert.Equal(ReadResult.Read, await routes.Read(read, Routes.User));
        var readAt = routes.Time.GetUtcNow();

        async Task<(JsonNode Read, JsonNode Never)> Projects()
        {
            var projects = (await Waited(routes))["projects"]!.AsArray();
            return (projects.Single(p => (string)p!["id"]! == read.ToString())!, projects.Single(p => (string)p!["id"]! == never.ToString())!);
        }

        // At five minutes it is not, and a project never read is, without a success to name.
        routes.Time.Advance(TimeSpan.FromMinutes(5));
        var (atFive, neverRead) = await Projects();
        Assert.False((bool)atFive["stale"]!);
        Assert.Equal(At(readAt), (string)atFive["last_success_at"]!);
        Assert.True((bool)neverRead["stale"]!);
        Assert.Null(neverRead["last_success_at"]);
        Assert.False((bool)neverRead["failing"]!);

        // One second later it is.
        routes.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.True((bool)(await Projects()).Read["stale"]!);

        // A read that fails leaves it stale, and failing; the next that succeeds ends both.
        routes.Fake.SetUnavailable(Routes.User, true);
        Assert.Equal(ReadResult.Failed, await routes.Read(read, Routes.User));
        var failed = (await Projects()).Read;
        Assert.Equal((true, true), ((bool)failed["stale"]!, (bool)failed["failing"]!));
        routes.Fake.SetUnavailable(Routes.User, false);
        Assert.Equal(ReadResult.Read, await routes.Read(read, Routes.User));
        var fresh = (await Projects()).Read;
        Assert.Equal((false, false), ((bool)fresh["stale"]!, (bool)fresh["failing"]!));
    }

    [Fact]
    public async Task ANeededRelinkIsCountedAndNamed()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        routes.Fake.Replace(Routes.User, Reading.Staging([]));
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));

        // Without a link, and linked, nothing more waits.
        var unlinked = await Waited(routes);
        Assert.Equal((0, false), ((int)unlinked["count"]!, (bool)unlinked["needs_relink"]!));
        await Reading.Link(routes.Door, Routes.User, "Adamniels");
        var linked = await Waited(routes);
        Assert.Equal((0, false), ((int)linked["count"]!, (bool)linked["needs_relink"]!));

        // A link GitHub stopped taking is one thing more for him to do.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await TestDatabaseExtensions.Execute(admin, "UPDATE github_accounts SET state = 'needs_relink'");
        }

        var relink = await Waited(routes);
        Assert.Equal((1, true), ((int)relink["count"]!, (bool)relink["needs_relink"]!));
    }

    [Fact]
    public async Task ABudgetReachedIsAnItem()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var routes = jobs.Routes;
        var before = await Waited(routes);
        Assert.Empty(before["own_items"]!.AsArray());
        var count = (int)before["count"]!;

        // The project's runs used 1.2 million of its million today: it is an own item, counted.
        await Jobs.BudgetTests.SetBudget(jobs, 1_000_000);
        var now = routes.Time.GetUtcNow();
        await Jobs.BudgetTests.Spent(jobs, now - TimeSpan.FromHours(1), input: 700_000, cacheCreation: 100_000, cacheRead: 3_000_000, output: 400_000);
        var reached = await Waited(routes);
        var item = Assert.Single(reached["own_items"]!.AsArray())!.AsObject();
        var midnight = Jobs.BudgetTests.NextMidnight(now);
        var expected = new JsonObject
        {
            ["kind"] = "budget_reached",
            ["project_id"] = jobs.Project,
            ["project_name"] = "Personal-platform",
            ["owner"] = "Adamniels",
            ["used"] = 1_200_000,
            ["budget"] = 1_000_000,
            ["lifts_at"] = midnight.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            ["time_zone"] = "Europe/Stockholm",
        };
        Assert.True(JsonNode.DeepEquals(expected, item), $"{item.ToJsonString()} is {expected.ToJsonString()}");
        Assert.Equal(count + 1, (int)reached["count"]!);

        // Raised above what was used, it is gone at once.
        await Jobs.BudgetTests.SetBudget(jobs, 2_000_000);
        var raised = await Waited(routes);
        Assert.Empty(raised["own_items"]!.AsArray());
        Assert.Equal(count, (int)raised["count"]!);

        // Lowered again it is back; and once the day's runs are yesterday's, past midnight, it is
        // gone with nothing stored to clear.
        await Jobs.BudgetTests.SetBudget(jobs, 1_000_000);
        Assert.Single((await Waited(routes))["own_items"]!.AsArray());
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await TestDatabaseExtensions.Execute(admin,
                $"UPDATE runs SET started_at = started_at - interval '1 day', finished_at = finished_at - interval '1 day' WHERE project_id = '{jobs.Project}'");
        }

        var lifted = await Waited(routes);
        Assert.Empty(lifted["own_items"]!.AsArray());
        Assert.Equal(count, (int)lifted["count"]!);
    }

    [Fact]
    public async Task WithoutATokenItIs401()
    {
        await using var routes = await Routes.Start();

        var response = await routes.App.Get(Routes.WaitingPath);

        Assert.Equal(StatusCodes.Status401Unauthorized, response.Response.StatusCode);
        Assert.Equal("", await Harness.Body(response));
    }
}