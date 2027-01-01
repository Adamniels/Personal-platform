using System.Text.Json.Nodes;

using DevFlow.CodeHost;
using DevFlow.Protocol;
using DevFlow.Tests.Reading;
using DevFlow.Tests.Values;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using PlatformAuth;

// The three tests below are named as the card that asked for them names them, #667, rather than
// in Dev flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests;

/// <summary>
/// The levels Dev flow's routes name for an agent token: the routes the MCP service's Dev flow
/// read tools call take one at <c>read</c>, and every other route stays closed to agents, as a
/// missing token. Each call is made as the MCP service makes it, the token in the
/// <c>Authorization</c> header and no <c>Origin</c>. See "Agents" in devflow/README.md.
/// </summary>
public sealed class AgentLevelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Every route open to an agent token, each at <c>read</c>, by method and pattern.</summary>
    public static readonly IReadOnlyList<string> ReadRoutes =
    [
        "GET /devflow/api/copy",
        "GET /devflow/api/paused",
        // The projects group's own route, as routing writes it.
        "GET /devflow/api/projects/",
        "GET /devflow/api/projects/{id:guid}/board",
        "GET /devflow/api/projects/{id:guid}/cards",
        "GET /devflow/api/projects/{id:guid}/cards/{number:int}",
        "GET /devflow/api/projects/{id:guid}/features/{number:int}",
        "GET /devflow/api/projects/{id:guid}/features/{number:int}/merge",
        "GET /devflow/api/projects/{id:guid}/runs/{run:guid}/log",
        "GET /devflow/api/projects/{id:guid}/schedules",
        "GET /devflow/api/projects/{id:guid}/settings",
        "GET /devflow/api/projects/{id:guid}/steps/{number:int}",
        "GET /devflow/api/projects/{id:guid}/workers",
        "GET /devflow/api/running",
        "GET /devflow/api/status",
        "GET /devflow/api/time-zone",
        "GET /devflow/api/usage",
        "GET /devflow/api/waiting",
    ];

    /// <summary>Every route open to an agent token at <c>change</c>, by method and pattern: the
    /// board's actions the owner's table puts in its middle column, each a literal route of its own,
    /// pausing and continuing, and reading a project again.</summary>
    public static readonly IReadOnlyList<string> ChangeRoutes =
    [
        "POST /devflow/api/projects/{id:guid}/board/{number:int}/hold",
        "POST /devflow/api/projects/{id:guid}/board/{number:int}/priority",
        "POST /devflow/api/projects/{id:guid}/board/{number:int}/release",
        "POST /devflow/api/projects/{id:guid}/board/{number:int}/review",
        "POST /devflow/api/projects/{id:guid}/board/{number:int}/unreview",
        "POST /devflow/api/projects/{id:guid}/refresh",
        "PUT /devflow/api/paused",
        "PUT /devflow/api/projects/{id:guid}/paused",
    ];

    /// <summary>Every route that names <c>everything</c>, by method and pattern: what the owner's
    /// table puts in its last column, starting, running now, running again, stopping, sending back,
    /// answering, a merged card's decision among it, marking done, dropping, merging, the schedules,
    /// the models and budgets alone, and the memory per worker,
    /// never the full settings.</summary>
    public static readonly IReadOnlyList<string> EverythingRoutes =
    [
        "DELETE /devflow/api/projects/{id:guid}/cards/{number:int}/run-now",
        "DELETE /devflow/api/projects/{id:guid}/features/{number:int}/run-now",
        "POST /devflow/api/cards/{id:guid}/answers",
        "POST /devflow/api/decisions/{id:guid}/answer",
        "POST /devflow/api/projects/{id:guid}/board/{number:int}/back_to_backlog",
        "POST /devflow/api/projects/{id:guid}/board/{number:int}/done",
        "POST /devflow/api/projects/{id:guid}/board/{number:int}/start",
        "POST /devflow/api/projects/{id:guid}/cards/{number:int}/drop",
        "POST /devflow/api/projects/{id:guid}/cards/{number:int}/merge",
        "POST /devflow/api/projects/{id:guid}/cards/{number:int}/run-again",
        "POST /devflow/api/projects/{id:guid}/cards/{number:int}/run-now",
        "POST /devflow/api/projects/{id:guid}/cards/{number:int}/send-back",
        "POST /devflow/api/projects/{id:guid}/features/{number:int}/decisions/{run:guid}/{position:int}/fine",
        "POST /devflow/api/projects/{id:guid}/features/{number:int}/decisions/{run:guid}/{position:int}/send-back",
        "POST /devflow/api/projects/{id:guid}/features/{number:int}/merge",
        "POST /devflow/api/projects/{id:guid}/features/{number:int}/run-again",
        "POST /devflow/api/projects/{id:guid}/features/{number:int}/run-now",
        "POST /devflow/api/projects/{id:guid}/features/{number:int}/send-back",
        "POST /devflow/api/projects/{id:guid}/runs/{run:guid}/stop",
        "POST /devflow/api/projects/{id:guid}/stop-now",
        "PUT /devflow/api/projects/{id:guid}/run-settings",
        "PUT /devflow/api/projects/{id:guid}/schedules",
        "PUT /devflow/api/projects/{id:guid}/worker-memory",
    ];

    /// <summary>Every route that names an agent policy, with the policy it names.</summary>
    private static IEnumerable<(string Route, string? Policy)> Opened =>
        ReadRoutes.Select(route => (route, (string?)PlatformAuthPolicies.ApiAtRead))
            .Concat(ChangeRoutes.Select(route => (route, (string?)PlatformAuthPolicies.ApiAtChange)))
            .Concat(EverythingRoutes.Select(route => (route, (string?)PlatformAuthPolicies.ApiAtEverything)));

    private static readonly string[] AgentPolicies = [PlatformAuthPolicies.ApiAtRead, PlatformAuthPolicies.ApiAtChange, PlatformAuthPolicies.ApiAtEverything];

    private static FakeIssue Issue(int number, IReadOnlyList<string>? labels = null, IReadOnlyList<int>? subIssues = null) => new(
        number, $"Issue {number}", "octo-owner", labels ?? [], "Build it.",
        new Uri($"https://github.com/Adamniels/Personal-platform/issues/{number}"),
        new DateTimeOffset(2026, 11, 17, 8, number, 0, TimeSpan.Zero), true, [], [],
        subIssues is null ? null : [.. subIssues.Select(sub => new FakeSubIssue(sub, null))]);

    /// <summary>A project read with a feature of one card, 10 and 11, and a card on its own, 50.</summary>
    internal static async Task<Guid> Staged(Routes routes)
    {
        var project = await routes.Project(Routes.User);
        await Reading.Reading.Link(routes.Door, Routes.User, "octo-owner");
        routes.Fake.Replace(Routes.User, new FakeWorld([
            new FakeInstallation(Reading.Reading.Installation, "Adamniels",
            [
                new FakeRepository(Reading.Reading.RepositoryId, "Adamniels", "Personal-platform", [], [], [], [],
                    [Issue(10, labels: ["devflow"], subIssues: [11]), Issue(11), Issue(50, labels: ["devflow"])]),
            ]),
        ]));
        await routes.Read(project, Routes.User);
        return project;
    }

    /// <summary>An answer's body without the problem document's <c>trace_id</c>, which differs
    /// from one request to the next.</summary>
    internal static string WithoutTrace(string body)
    {
        if (body.Length == 0 || body[0] != '{')
        {
            return body;
        }

        var json = JsonNode.Parse(body)!.AsObject();
        json.Remove("trace_id");
        return json.ToJsonString();
    }

    /// <summary>Every route of the app with the agent policy it names, if any, as
    /// <c>METHOD pattern</c>.</summary>
    private static List<(string Route, string? Policy)> Endpoints(Harness app) =>
        [.. app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"];
                var policy = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Select(data => data.Policy)
                    .FirstOrDefault(name => name is not null && AgentPolicies.Contains(name));
                return methods.Select(method => ($"{method} {endpoint.RoutePattern.RawText}", policy));
            })];

    [Fact]
    public async Task Devflow_read_routes_take_a_read_token()
    {
        await using var routes = await Routes.Start();
        var project = await Staged(routes);

        // Each route the read tools call names read, the change and everything routes name theirs,
        // and no other route names a level.
        var endpoints = Endpoints(routes.App);
        Assert.Equal(
            Opened.OrderBy(e => e.Route, StringComparer.Ordinal),
            endpoints.Where(e => e.Policy is not null).OrderBy(e => e.Route, StringComparer.Ordinal));

        // Each answers a read token in the header as it answers the owner in the browser.
        var run = Guid.CreateVersion7();
        string[] paths =
        [
            $"/devflow/api/projects/{project}/board",
            $"/devflow/api/projects/{project}/cards",
            $"/devflow/api/projects/{project}/cards/50",
            $"/devflow/api/projects/{project}/cards/11",
            $"/devflow/api/projects/{project}/features/10",
            $"/devflow/api/projects/{project}/features/10/merge",
            $"/devflow/api/projects/{project}/runs/{run}/log",
            $"/devflow/api/projects/{project}/schedules",
            $"/devflow/api/projects/{project}/workers",
            $"/devflow/api/projects/{project}/settings",
            "/devflow/api/projects",
            "/devflow/api/waiting",
            "/devflow/api/running",
            "/devflow/api/usage?period=7d",
            "/devflow/api/status",
            "/devflow/api/paused",
            "/devflow/api/time-zone",
        ];
        foreach (var path in paths)
        {
            var owner = await routes.App.Get(path, Contract.Token);
            var agent = await routes.App.AsAgent("GET", path, Contract.Agent(Level.Read));
            Assert.True(owner.Response.StatusCode == agent.Response.StatusCode, $"{path}: the owner had {owner.Response.StatusCode}, a read token {agent.Response.StatusCode}");
            Assert.True(agent.Response.StatusCode is not (StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden), $"{path} refused a read token");
            Assert.Equal(WithoutTrace(await Harness.Body(owner)), WithoutTrace(await Harness.Body(agent)));
        }

        // The ones a read with something stored answers in full are 200; a run there is not, and a
        // feature that is not ready, are refused by the route itself, as the owner's are.
        Assert.Equal(StatusCodes.Status200OK, (await routes.App.AsAgent("GET", $"/devflow/api/projects/{project}/cards/50", Contract.Agent(Level.Read))).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await routes.App.AsAgent("GET", $"/devflow/api/projects/{project}/features/10", Contract.Agent(Level.Read))).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.AsAgent("GET", $"/devflow/api/projects/{project}/runs/{run}/log", Contract.Agent(Level.Read))).Response.StatusCode);

        // Another user's project is as missing to an agent of the owner's as to the owner.
        var bobs = await routes.Project(Routes.Bob, repository: 9002, name: "bobs");
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.AsAgent("GET", $"/devflow/api/projects/{bobs}/board", Contract.Agent(Level.Read))).Response.StatusCode);

        // A token in the cookie is no agent token: only a browser session puts one there.
        Assert.Equal(StatusCodes.Status401Unauthorized, (await routes.App.Get("/devflow/api/waiting", Contract.Agent(Level.Read))).Response.StatusCode);
    }

    [Fact]
    public async Task Devflow_never_routes_stay_closed()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        var someId = Guid.CreateVersion7();

        // Values, setup, the GitHub link and repositories, machines and enrollment, the placements,
        // the fake worker, the worker and machine routes, display and attention; and beside them the
        // Claude login and the API key, changing anything, and the live streams.
        string[] never =
        [
            $"GET /devflow/api/projects/{project}/values",
            $"PUT /devflow/api/projects/{project}/values/STRIPE_TEST_KEY",
            $"DELETE /devflow/api/projects/{project}/values/STRIPE_TEST_KEY",
            $"GET /devflow/api/projects/{project}/setup",
            $"POST /devflow/api/projects/{project}/setup/merge",
            $"POST /devflow/api/projects/{project}/setup/run-again",
            "POST /devflow/api/github/link",
            "DELETE /devflow/api/github/link",
            "GET /devflow/api/github/repositories",
            "POST /devflow/api/projects",
            $"DELETE /devflow/api/projects/{project}",
            "GET /devflow/api/machines",
            "POST /devflow/api/machines/enrollment",
            $"DELETE /devflow/api/machines/{someId}",
            $"GET /devflow/api/projects/{project}/placements",
            $"PUT /devflow/api/projects/{project}/settings",
            "POST /devflow/api/fake/worker/run",
            "POST /devflow/api/fake/trials",
            $"POST {WorkerApi.HelloPath}",
            $"POST {WorkerApi.NextJobPath}",
            $"POST {MachineApi.HelloPath}",
            "GET /devflow/api/display",
            "GET /devflow/api/attention",
            "GET /devflow/api/claude-login",
            "GET /devflow/api/api-key",
            "GET /devflow/api/running/events",
            $"GET /devflow/api/projects/{project}/runs/{someId}/log/events",
            $"POST /devflow/api/projects/{project}/resume",
            $"POST /devflow/api/projects/{project}/board/50/merge",
            $"POST /devflow/api/projects/{project}/board/50/no_such_action",
            "PUT /devflow/api/time-zone",
        ];
        foreach (var level in new[] { Level.Read, Level.Change, Level.Everything })
        {
            foreach (var call in never)
            {
                var (method, path) = (call[..call.IndexOf(' ', StringComparison.Ordinal)], call[(call.IndexOf(' ', StringComparison.Ordinal) + 1)..]);
                var answer = await routes.App.AsAgent(method, path, Contract.Agent(level));
                Assert.True(answer.Response.StatusCode == StatusCodes.Status401Unauthorized, $"{call} answered {answer.Response.StatusCode} to a {level.Name()} token");
            }
        }

        // And by what every route names: none outside the opened routes names a level, so a route
        // added later is closed until a card opens it.
        var opened = Endpoints(routes.App).Where(e => e.Policy is not null).Select(e => e.Route).ToHashSet(StringComparer.Ordinal);
        Assert.Subset(Opened.Select(e => e.Route).ToHashSet(StringComparer.Ordinal), opened);
        foreach (var prefix in new[] { "/values", "/setup", "/github", "/machine", "/worker/", "/fake", "/display", "/attention", "/claude-login", "/api-key", "/placements", "/events" })
        {
            Assert.DoesNotContain(opened, route => route.Contains(prefix, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Settings_answer_holds_no_secret()
    {
        await using var routes = await Routes.Start();
        var project = await Staged(routes);

        // The owner has given every secret Dev flow keeps: a Claude login, an API key and a value.
        const string login = "sk-ant-oat01-Zm9yLXRlc3RzLW9ubHktbm90LWEtcmVhbC10b2tlbg_AAAAAA";
        const string key = "sk-ant-api03-Zm9yLXRlc3RzLW9ubHktbm90LWEtcmVhbC1rZXk_AAAAAAAAAAAAAAAAAAAAAAAA";
        Assert.Equal(StatusCodes.Status200OK, (await routes.App.SendJson("PUT", "/devflow/api/claude-login", Contract.Token, new JsonObject { ["token"] = login }.ToJsonString())).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await routes.App.SendJson("PUT", "/devflow/api/api-key", Contract.Token, new JsonObject { ["key"] = key }.ToJsonString())).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await ProjectValuesTests.Give(routes.App, project, "STRIPE_TEST_KEY", ProjectValuesTests.Value)).Response.StatusCode);

        var answer = await routes.App.AsAgent("GET", $"/devflow/api/projects/{project}/settings", Contract.Agent(Level.Read));
        Assert.Equal(StatusCodes.Status200OK, answer.Response.StatusCode);
        var text = await Harness.Body(answer);
        foreach (var secret in new[] { login, key, ProjectValuesTests.Value, "sk-ant-", "STRIPE_TEST_KEY", Contract.Token })
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }

        // Only names: labels, logins, models, limits and switches, and nothing named as a key, a
        // token or a secret, so a field added later that is one fails here first.
        var settings = JsonNode.Parse(text)!.AsObject();
        Assert.Equal(
            [
                "actions_grant", "agents_change_ci", "api_daily_usd", "attention_label", "check_minutes", "ci_grant",
                "daily_token_budget", "fix_rounds_card", "fix_rounds_feature", "hold_label", "model_building",
                "model_reading", "model_reviewing", "owner_task_label", "pickup_label", "preset", "questions",
                "rerun_failed_ci", "review_label", "run_budget_usd", "run_minutes", "run_turns", "runs_on",
                "trusted_logins", "wait_paths", "wait_when_decision", "wait_when_marked", "wait_when_paths",
                "waits_for_owner", "worker_memory_gb",
            ],
            settings.Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.All(settings["trusted_logins"]!.AsArray(), login => Assert.Equal(["login", "mine"], login!.AsObject().Select(pair => pair.Key).Order(StringComparer.Ordinal)));
    }

    /// <summary>An agent at <paramref name="level"/> acts on the card or lane, as the MCP service's
    /// Dev flow tools do, and the project's read it asks for is waited for.</summary>
    internal static Task<HttpContext> AgentActs(Jobs.Jobs jobs, int number, string action, Level level, string json = "{}") =>
        jobs.Routes.App.AndRead(jobs.Routes.App.AsAgent("POST", $"/devflow/api/projects/{jobs.Project}/board/{number}/{action}", Contract.Agent(level), json), jobs.Project);

    internal static IReadOnlyList<FakeWrite> WritesSince(Jobs.Jobs jobs, int before) => [.. jobs.Fake.Writes(Jobs.Jobs.User).Skip(before)];

    [Fact]
    public async Task Board_change_actions_take_change_and_refuse_read()
    {
        // 20 is a card on its own, queued, by Boards.BoardActTests.World.
        await using var jobs = await Jobs.Jobs.Start(Boards.BoardActTests.World(), signIn: true);
        var table = new (string Action, string Body, string Label)[]
        {
            ("hold", "{}", "devflow-hold"),
            ("release", "{}", "devflow-hold"),
            ("review", "{}", "devflow-review"),
            ("unreview", "{}", "devflow-review"),
            ("priority", """{"priority": "high"}""", "priority: high"),
        };
        foreach (var (action, body, label) in table)
        {
            // A read token is refused by the route's level, with nothing written.
            var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;
            var refused = await AgentActs(jobs, 20, action, Level.Read, body);
            Assert.True(refused.Response.StatusCode == StatusCodes.Status403Forbidden, $"{action} answered a read token {refused.Response.StatusCode}");
            Assert.Contains("change", await Harness.Body(refused), StringComparison.Ordinal);
            Assert.Empty(WritesSince(jobs, before));

            // A change token is answered as the owner is from the page.
            var answer = await AgentActs(jobs, 20, action, Level.Change, body);
            Assert.True(answer.Response.StatusCode == StatusCodes.Status204NoContent, $"{action} answered a change token {answer.Response.StatusCode} {await Harness.Body(answer)}");
            Assert.Single(WritesSince(jobs, before), write => write.Label == label);
        }

        // An everything token holds too, each level taking the ones before it.
        Assert.Equal(StatusCodes.Status204NoContent, (await AgentActs(jobs, 20, "hold", Level.Everything)).Response.StatusCode);

        // What the board does not offer, or a priority that is none of the three, is refused as the
        // owner's is.
        Assert.Equal(StatusCodes.Status409Conflict, (await AgentActs(jobs, 20, "hold", Level.Change)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, (await AgentActs(jobs, 20, "priority", Level.Change, """{"priority": "urgent"}""")).Response.StatusCode);
    }

    [Fact]
    public async Task Board_everything_actions_refuse_change()
    {
        // 30 is an open issue on its own, 20 a card on its own, 40 the owner's step, by
        // Boards.BoardActTests.World: each offers the action below.
        await using var jobs = await Jobs.Jobs.Start(Boards.BoardActTests.World(), signIn: true);
        foreach (var (number, action) in new[] { (30, "start"), (20, "back_to_backlog"), (40, "done") })
        {
            // A read or a change token is refused by the route's level, with nothing written.
            var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;
            foreach (var level in new[] { Level.Read, Level.Change })
            {
                var refused = await AgentActs(jobs, number, action, level);
                Assert.True(refused.Response.StatusCode == StatusCodes.Status403Forbidden, $"{action} answered a {level.Name()} token {refused.Response.StatusCode}");
                Assert.Contains("everything", await Harness.Body(refused), StringComparison.Ordinal);
            }

            Assert.Empty(WritesSince(jobs, before));

            // An everything token is answered as the owner is from the page, written as his account.
            var answer = await AgentActs(jobs, number, action, Level.Everything);
            Assert.True(answer.Response.StatusCode == StatusCodes.Status204NoContent, $"{action} answered an everything token {answer.Response.StatusCode} {await Harness.Body(answer)}");
            var write = Assert.Single(WritesSince(jobs, before));
            Assert.Equal((number, Jobs.Jobs.Owner, (string?)null), (write.Number, write.By, write.Purpose));
        }
    }

    [Fact]
    public async Task Pause_resume_and_refresh_take_change()
    {
        await using var routes = await Routes.Start();
        var project = await Staged(routes);
        var bobs = await routes.Project(Routes.Bob, repository: 9002, name: "bobs");

        async Task<JsonObject> Paused(string path) =>
            JsonNode.Parse(await Harness.Body(await routes.App.Get(path, Contract.Token)))!.AsObject();

        // Pausing everything, and continuing it.
        Assert.Equal(StatusCodes.Status403Forbidden, (await routes.App.AsAgent("PUT", "/devflow/api/paused", Contract.Agent(Level.Read), """{"paused": true}""")).Response.StatusCode);
        Assert.False((bool)(await Paused("/devflow/api/paused"))["paused"]!);
        Assert.Equal(StatusCodes.Status204NoContent, (await routes.App.AsAgent("PUT", "/devflow/api/paused", Contract.Agent(Level.Change), """{"paused": true}""")).Response.StatusCode);
        Assert.True((bool)(await Paused("/devflow/api/paused"))["paused"]!);
        Assert.Equal(StatusCodes.Status204NoContent, (await routes.App.AsAgent("PUT", "/devflow/api/paused", Contract.Agent(Level.Change), """{"paused": false}""")).Response.StatusCode);
        Assert.False((bool)(await Paused("/devflow/api/paused"))["paused"]!);

        // Pausing one project, and continuing it; another user's is as missing as to the owner.
        string Of(Guid id) => $"/devflow/api/projects/{id}/paused";
        JsonNode? PausedAt(JsonObject list) => list["projects"]!.AsArray().Single(each => (Guid)each!["id"]! == project)!["paused_at"];
        Assert.Equal(StatusCodes.Status403Forbidden, (await routes.App.AsAgent("PUT", Of(project), Contract.Agent(Level.Read), """{"paused": true}""")).Response.StatusCode);
        Assert.Null(PausedAt(await Paused("/devflow/api/projects")));
        Assert.Equal(StatusCodes.Status204NoContent, (await routes.App.AsAgent("PUT", Of(project), Contract.Agent(Level.Change), """{"paused": true}""")).Response.StatusCode);
        Assert.NotNull(PausedAt(await Paused("/devflow/api/projects")));
        Assert.Equal(StatusCodes.Status204NoContent, (await routes.App.AsAgent("PUT", Of(project), Contract.Agent(Level.Change), """{"paused": false}""")).Response.StatusCode);
        Assert.Null(PausedAt(await Paused("/devflow/api/projects")));
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.AsAgent("PUT", Of(bobs), Contract.Agent(Level.Change), """{"paused": true}""")).Response.StatusCode);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, (await routes.App.AsAgent("PUT", Of(project), Contract.Agent(Level.Change))).Response.StatusCode);

        // Reading a project again.
        var refresh = $"/devflow/api/projects/{project}/refresh";
        Assert.Equal(StatusCodes.Status403Forbidden, (await routes.App.AsAgent("POST", refresh, Contract.Agent(Level.Read))).Response.StatusCode);
        Assert.Contains((await routes.App.AsAgent("POST", refresh, Contract.Agent(Level.Change))).Response.StatusCode, new[] { StatusCodes.Status204NoContent, StatusCodes.Status202Accepted });
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.AsAgent("POST", $"/devflow/api/projects/{bobs}/refresh", Contract.Agent(Level.Change))).Response.StatusCode);
    }

    [Fact]
    public async Task A_label_through_an_agent_is_written_as_the_owners_account()
    {
        await using var jobs = await Jobs.Jobs.Start(Boards.BoardActTests.World(), signIn: true);

        // The owner holds 20 from the page, and releases it; an agent of his does the same.
        var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;
        Assert.Equal(StatusCodes.Status204NoContent, (await Boards.BoardActTests.Act(jobs, 20, "hold")).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await Boards.BoardActTests.Act(jobs, 20, "release")).Response.StatusCode);
        var fromThePage = WritesSince(jobs, before);

        before = jobs.Fake.Writes(Jobs.Jobs.User).Count;
        Assert.Equal(StatusCodes.Status204NoContent, (await AgentActs(jobs, 20, "hold", Level.Change)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await AgentActs(jobs, 20, "release", Level.Change)).Response.StatusCode);
        var throughAnAgent = WritesSince(jobs, before);

        // The same writes, each with the owner's linked account and none as the app.
        Assert.Equal(
            [("label_added", 20, "devflow-hold", Jobs.Jobs.Owner, (string?)null), ("label_removed", 20, "devflow-hold", Jobs.Jobs.Owner, (string?)null)],
            throughAnAgent.Select(write => (write.Kind, write.Number, write.Label, write.By, write.Purpose)));
        Assert.Equal(
            fromThePage.Select(write => (write.Kind, write.Number, write.Label, write.By, write.Purpose)),
            throughAnAgent.Select(write => (write.Kind, write.Number, write.Label, write.By, write.Purpose)));

        // So the hold label an agent put on is a trusted account's: the card is held, and the board
        // offers releasing it rather than holding it again.
        Assert.Equal(StatusCodes.Status204NoContent, (await AgentActs(jobs, 20, "hold", Level.Change)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict, (await AgentActs(jobs, 20, "hold", Level.Change)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await AgentActs(jobs, 20, "release", Level.Change)).Response.StatusCode);
    }
}