using System.Text.Json;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Reading;
using DevFlow.Settings;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Reading;

/// <summary>
/// <c>GET /devflow/api/display</c>, what Dev flow offers the core's front page: how many things
/// of Dev flow's own wait for the caller and how many stopped, how many projects they have, and whether the
/// picture is stale or their link needs renewing. Read from the stored snapshot alone. The data is
/// a contract between Dev flow and the core, pinned by contracts/display/devflow.json. See "What a
/// feature exposes for the front page" in Core/docs/core-architecture.md.
/// </summary>
public sealed class DisplayTests
{
    private const string Display = "/devflow/api/display";

    /// <summary>The retired runner's pull requests, one waiting for the owner and one it stopped on,
    /// which are nothing of Dev flow's own.</summary>
    private static readonly Staged[] RunnersPulls = [Reading.RunnersPull(), Reading.RunnersPull(43, 'c', "owner-blocked")];

    private static async Task<JsonObject> Displayed(Routes routes)
    {
        var response = await routes.App.Get(Display, Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.StartsWith("application/json", response.Response.ContentType, StringComparison.Ordinal);
        return JsonNode.Parse(await Harness.Body(response))!.AsObject();
    }

    /// <summary>The display data expected, with <paramref name="stopped"/> projects stopped, each an
    /// item of its own, and <paramref name="others"/> more counted; the items are compared by their
    /// kind, see <see cref="AssertDisplay"/>. A needed relink is counted, as the list counts it, but
    /// is no item.</summary>
    private static JsonObject Expected(int others, int stopped, int projects, bool stale = false, bool needsRelink = false) => new()
    {
        ["needs"] = new JsonObject
        {
            ["count"] = others + stopped + (needsRelink ? 1 : 0),
            ["first"] = new JsonArray([.. Enumerable.Range(0, stopped).Select(_ => (JsonNode?)"project_stopped")]),
        },
        ["projects"] = projects,
        ["stale"] = stale,
        ["needs_relink"] = needsRelink,
        ["claude_login"] = "none",
    };

    /// <summary>The answer is the one expected, each of its items named by its kind, with a box of
    /// workers for each project; what the boxes hold is WorkerStatesTests', and what happened and
    /// the week WhatHappenedTests'.</summary>
    private static void AssertDisplay(JsonObject expected, JsonObject actual)
    {
        var shown = actual.DeepClone().AsObject();
        Assert.Equal((int)expected["projects"]!, shown["workers"]!.AsArray().Count);
        shown.Remove("workers");
        Assert.Equal(7, shown["week"]!.AsArray().Count);
        shown.Remove("recent");
        shown.Remove("week");
        shown["needs"]!["first"] = new JsonArray([.. actual["needs"]!["first"]!.AsArray().Select(item => (JsonNode?)(string)item!["kind"]!)]);
        Assert.True(JsonNode.DeepEquals(expected, shown), actual.ToJsonString());
    }

    [Fact]
    public async Task TheDisplayDataCountsWhatWaits()
    {
        await using var routes = await Routes.Start();
        var mine = await routes.Project(Routes.User);
        var bobs = await routes.Project(Routes.Bob, name: "bobs-repository");
        await Reading.Link(routes.Door, Routes.User, "Adamniels");
        routes.Fake.Replace(Routes.User, Reading.Staging(RunnersPulls));
        Assert.Equal(ReadResult.Read, await routes.Read(mine, Routes.User));
        // Bob's are never the caller's.
        await routes.Stop(bobs, Routes.Bob);

        // The runner's pull requests are counted in neither.
        AssertDisplay(Expected(others: 0, stopped: 0, projects: 1), await Displayed(routes));

        // The caller's project stopped is.
        await routes.Stop(mine, Routes.User);
        AssertDisplay(Expected(others: 0, stopped: 1, projects: 1), await Displayed(routes));
    }

    [Fact]
    public async Task NoProjectAndNothingWaitingAreDifferent()
    {
        await using var routes = await Routes.Start();

        // Nothing connected: no project, and nothing about one is stale.
        AssertDisplay(Expected(0, 0, projects: 0), await Displayed(routes));

        // Connected and read, with nothing that is his turn.
        var project = await routes.Project(Routes.User);
        routes.Fake.Replace(Routes.User, Reading.Staging([Reading.RunnersPull(44, 'd', "in-review")]));
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));

        AssertDisplay(Expected(0, 0, projects: 1), await Displayed(routes));
    }

    [Fact]
    public async Task AStaleOrFailingProjectIsSaid()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);

        // Never read is stale, by the rule the waiting list says it with.
        AssertDisplay(Expected(0, 0, 1, stale: true), await Displayed(routes));

        routes.Fake.Replace(Routes.User, Reading.Staging([]));
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));
        await routes.Stop(project, Routes.User);
        AssertDisplay(Expected(0, 1, 1), await Displayed(routes));

        // Five minutes without a read is not stale yet; a second more is.
        routes.Time.Advance(WaitingStore.StaleAfter);
        AssertDisplay(Expected(0, 1, 1), await Displayed(routes));
        routes.Time.Advance(TimeSpan.FromSeconds(1));
        AssertDisplay(Expected(0, 1, 1, stale: true), await Displayed(routes));

        // A read that fails is said at once, though the last success is a minute old, and what
        // was stored still counts.
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));
        routes.Time.Advance(TimeSpan.FromMinutes(1));
        routes.Fake.SetUnavailable(Routes.User, true);
        Assert.Equal(ReadResult.Failed, await routes.Read(project, Routes.User));
        AssertDisplay(Expected(0, 1, 1, stale: true), await Displayed(routes));

        // One fresh project does not hide another that is stale.
        routes.Fake.SetUnavailable(Routes.User, false);
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));
        AssertDisplay(Expected(0, 1, 1), await Displayed(routes));
        await routes.Project(Routes.User, repository: 9002, name: "never-read");
        AssertDisplay(Expected(0, 1, 2, stale: true), await Displayed(routes));
    }

    [Fact]
    public async Task ANeededRelinkIsSaid()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        routes.Fake.Replace(Routes.User, Reading.Staging([]));
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));

        // Without a link, and linked, there is nothing to renew.
        AssertDisplay(Expected(0, 0, 1), await Displayed(routes));
        await Reading.Link(routes.Door, Routes.User, "Adamniels");
        AssertDisplay(Expected(0, 0, 1), await Displayed(routes));

        await using (var admin = await routes.Database.OpenAdmin(Reading.Ct))
        {
            await TestDatabaseExtensions.Execute(admin, "UPDATE github_accounts SET state = 'needs_relink'");
        }

        // Said on its own, and counted, as the list and the menu count it, though it is no item.
        AssertDisplay(Expected(0, 0, 1, needsRelink: true), await Displayed(routes));
    }

    [Fact]
    public async Task TheResponseMatchesTheCommittedFixture()
    {
        var fixture = JsonNode.Parse(await File.ReadAllTextAsync(
            Repository.Path("contracts", "display", "devflow.json"), Reading.Ct));
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        routes.Fake.Replace(Routes.User, Reading.Staging(RunnersPulls));
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));
        // A project stopped, so the list has an item, of no feature, as the fixture's first.
        await routes.Stop(project, Routes.User);
        // A worker slot its machine has not reported, as the fixture's first row: a problem, never
        // heard from.
        await Machines.Slots.WorkerKey(routes, Routes.User, project);
        // A card of a feature merged into its branch, as the fixture's first line of what happened.
        await using (var admin = await routes.Database.OpenAdmin(Reading.Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO features (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at, picked_body_sha256, picked_title, picked_body)
                SELECT gen_random_uuid(), id, user_id, 701, 'Find your way around', 'https://github.com/o/r/issues/701', 'building', 'none', now(), now(), now(), sha256('b'::bytea), 'Find your way around', 'b'
                FROM projects WHERE id = @project;
                INSERT INTO cards (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at, feature_id, position, picked_body_sha256, picked_title, pull_request_number, pull_request_url, merged_at)
                SELECT gen_random_uuid(), f.project_id, f.user_id, 702, 'Settings', 'https://github.com/o/r/issues/702', 'done', 'none', now(), @now, now(), f.id, 1, sha256('b'::bytea), 'Settings', 800, 'https://github.com/o/r/pull/800', @now
                FROM features f WHERE f.project_id = @project
                """,
                new { project, now = routes.Time.GetUtcNow() },
                cancellationToken: Reading.Ct));
        }

        var display = await Displayed(routes);

        Assert.Equal(Shape(fixture), Shape(display));
    }

    /// <summary>A JSON value's keys and the JSON type of each value, as one line: what the core's
    /// type reads. Review's DisplayTests has the same, for its nested shape.</summary>
    private static string Shape(JsonNode? node) => node switch
    {
        JsonObject obj => "{" + string.Join(", ", obj
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}: {Shape(pair.Value)}")) + "}",
        JsonArray array => "[" + (array.Count == 0 ? "" : Shape(array[0])) + "]",
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.Number => value.ToString().Contains('.', StringComparison.Ordinal) ? "float" : "integer",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            var kind => kind.ToString().ToLowerInvariant(),
        },
        _ => "null",
    };

    [Fact]
    public async Task WithoutATokenIs401()
    {
        await using var routes = await Routes.Start();

        var without = await routes.App.Get(Display);
        Assert.Equal(StatusCodes.Status401Unauthorized, without.Response.StatusCode);
        Assert.Equal("", await Harness.Body(without));

        var forged = await routes.App.Send("GET", Display, token: null, ("Authorization", $"Bearer {Contract.Token}x"));
        Assert.Equal(StatusCodes.Status401Unauthorized, forged.Response.StatusCode);
        Assert.Equal("", await Harness.Body(forged));
    }

    [Fact]
    public async Task TheTokenIsReadFromTheAuthorizationHeader()
    {
        await using var routes = await Routes.Start();
        await routes.Project(Routes.User);

        // The core has no cookie jar, so it sends the user's token as a bearer token.
        var response = await routes.App.Send("GET", Display, token: null, ("Authorization", $"Bearer {Contract.Token}"));

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        // The token's user, whose one project this is.
        Assert.Equal(1, (int)JsonNode.Parse(await Harness.Body(response))!["projects"]!);
    }

    [Fact]
    public async Task ItAnswersFromWhatIsStoredAndCallsNoCodeHost()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        routes.Fake.Replace(Routes.User, Reading.Staging(RunnersPulls));
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));
        await routes.Stop(project, Routes.User);
        // What the code host says now would change the answer, were it asked.
        routes.Fake.Replace(Routes.User, Reading.Staging([], []));
        routes.Fake.SetUnavailable(Routes.User, true);
        var asked = routes.Host.Calls.Count;

        var display = await Displayed(routes);

        Assert.Equal(asked, routes.Host.Calls.Count);
        AssertDisplay(Expected(0, 1, 1), display);
    }

    [Fact]
    public async Task TheFakeHoldsTheCallersDisplayAsLongAsAsked()
    {
        await using var routes = await Routes.Start();
        await routes.Project(Routes.User);
        const string Delay = "/devflow/api/fake/display-delay";

        // Held for the caller alone, and answered as it would be otherwise.
        Assert.Equal(StatusCodes.Status204NoContent, (await routes.App.SendJson("PUT", Delay, Contract.Token, """{"ms": 400}""")).Response.StatusCode);
        var delays = routes.App.Services.GetRequiredService<FakeDisplayDelays>();
        Assert.Equal(TimeSpan.FromMilliseconds(400), delays.For(Routes.User));
        Assert.Equal(TimeSpan.Zero, delays.For(Routes.Bob));
        var held = System.Diagnostics.Stopwatch.StartNew();
        AssertDisplay(Expected(0, 0, 1, stale: true), await Displayed(routes));
        Assert.True(held.Elapsed >= TimeSpan.FromMilliseconds(400), $"answered after {held.Elapsed}");

        // 0 holds it no longer; what is not a number from 0 to 10000 is refused and changes nothing.
        foreach (var refused in new[] { """{"ms": -1}""", """{"ms": 10001}""", """{"ms": "1000"}""", """{"ms": 1.5}""", "[]" })
        {
            Assert.Equal(StatusCodes.Status400BadRequest, (await routes.App.SendJson("PUT", Delay, Contract.Token, refused)).Response.StatusCode);
        }

        Assert.Equal(TimeSpan.FromMilliseconds(400), delays.For(Routes.User));
        Assert.Equal(StatusCodes.Status204NoContent, (await routes.App.SendJson("PUT", Delay, Contract.Token, """{"ms": 0}""")).Response.StatusCode);
        Assert.Equal(TimeSpan.Zero, delays.For(Routes.User));
    }

    [Fact]
    public async Task NothingIsHeldInTheGitHubMode()
    {
        await using var devflow = await Harness.Start(Harness.Defaults with { CodeHost = CodeHostMode.GitHub }, codeHost: new FakeCodeHost());

        Assert.Null(devflow.Services.GetService<FakeDisplayDelays>());
    }
}