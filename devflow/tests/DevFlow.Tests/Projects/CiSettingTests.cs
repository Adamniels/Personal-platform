using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Projects;
using DevFlow.Settings;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

using PlatformData;
using PlatformData.Testing;

using Staging = DevFlow.Tests.Reading.Reading;

namespace DevFlow.Tests.Projects;

/// <summary>
/// A project's setting "Agents may change CI", <c>agents_change_ci</c>: off for a new project and,
/// by its migration, for every project there was; saved through <c>PUT</c> as a boolean and nothing
/// else; outside every preset; and answered with <c>ci_grant</c>, whether the project's installation
/// has granted the app <c>workflows: write</c>, so the page can say what the switch means now.
/// Through <c>GET</c> and <c>PUT /devflow/api/projects/{id}/settings</c> against a real Postgres.
/// See "Settings" in devflow/README.md.
/// </summary>
public sealed class CiSettingTests
{
    /// <summary>The last migration before the setting.</summary>
    private const int Before = 72;

    private static readonly Guid User = Guid.Parse("0190a8f0-0000-7000-8000-0000000a11ce");

    private static readonly Guid Existing = Guid.Parse("0190a8f0-0000-7000-8000-00000000c001");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PathOf(Guid project) => $"/devflow/api/projects/{project}/settings";

    private static async Task<JsonObject> Get(Routes routes, Guid project)
    {
        var answer = await routes.App.Get(PathOf(project), Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, answer.Response.StatusCode);
        return JsonNode.Parse(await Harness.Body(answer))!.AsObject();
    }

    private static Task<HttpContext> Put(Routes routes, Guid project, JsonObject settings) =>
        routes.App.SendJson("PUT", PathOf(project), Contract.Token, settings.ToJsonString());

    /// <summary>What saving takes, from the settings as read: the trusted accounts as plain logins,
    /// and nothing that is only answered.</summary>
    private static JsonObject Request(JsonObject settings)
    {
        var body = settings.DeepClone().AsObject();
        body["trusted_logins"] = new JsonArray([.. settings["trusted_logins"]!.AsArray().Select(entry => (JsonNode)(string)entry!["login"]!)]);
        body.Remove("preset");
        body.Remove("ci_grant");
        body.Remove("worker_memory_gb");
        return body;
    }

    /// <summary>The setting as stored, read as the superuser past row level security.</summary>
    private static async Task<bool> Stored(Routes routes, Guid project)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return await admin.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT agents_change_ci FROM project_settings WHERE project_id = @project", new { project }, cancellationToken: Ct));
    }

    /// <summary>A world in which the project's installation, <see cref="Staging.Installation"/>,
    /// has granted the app <paramref name="workflows"/>, or nothing for it when null.</summary>
    private static FakeWorld Granting(string? workflows) =>
        new([new FakeInstallation(Staging.Installation, "Adamniels",
            [new FakeRepository(Staging.RepositoryId, "Adamniels", "Personal-platform", [], [], [], [], [])], workflows)]);

    [Fact]
    public async Task ItIsOffByDefault()
    {
        // A new project has it off.
        await using (var routes = await Routes.Start())
        {
            var project = await routes.Project(Routes.User);
            Assert.False((bool)(await Get(routes, project))["agents_change_ci"]!);
            Assert.False(await Stored(routes, project));
        }

        // And the migration sets every project there was off.
        await using var database = await Databases.DevFlow.Empty(Ct);
        var all = Migrator.Embedded(typeof(Commands).Assembly);
        await using (var owner = await database.OpenOwner(Ct))
        {
            await Migrator.Run(owner, DevFlowSettings.Service, [.. all.Where(migration => migration.Version <= Before)], Ct);
        }

        await using (var admin = await database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO projects (id, user_id, code_host, installation_id, repository_id, owner, name, created_at)
                VALUES (@existing, @user, 'github', 1, 101, 'Adamniels', 'fodr', now())
                """,
                new { existing = Existing, user = User },
                cancellationToken: Ct));
        }

        await using (var owner = await database.OpenOwner(Ct))
        {
            Assert.NotEmpty(await Migrator.Run(owner, DevFlowSettings.Service, all, Ct));
        }

        await using var check = await database.OpenAdmin(Ct);
        Assert.False(await check.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT agents_change_ci FROM project_settings WHERE project_id = @existing", new { existing = Existing }, cancellationToken: Ct)));
    }

    [Fact]
    public async Task TheRouteTakesOnlyABoolean()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        var settings = Request(await Get(routes, project));

        // True and false are saved, answered as saved and read back.
        foreach (var value in new[] { true, false, true })
        {
            settings["agents_change_ci"] = value;
            var saved = await Put(routes, project, settings);
            Assert.Equal(StatusCodes.Status200OK, saved.Response.StatusCode);
            Assert.Equal(value, (bool)JsonNode.Parse(await Harness.Body(saved))!["agents_change_ci"]!);
            Assert.Equal(value, (bool)(await Get(routes, project))["agents_change_ci"]!);
            Assert.Equal(value, await Stored(routes, project));

            // And handing out work reads it with the rest of a run's settings.
            var run = await routes.Door.InUserTransaction(Routes.User, transaction => RunSettings.Read(transaction, project, Ct), Ct);
            Assert.Equal(value, run!.AgentsChangeCi);
        }

        // Anything else is refused with 422 naming the field alone, and it stays on.
        foreach (var wrong in new JsonNode?[] { null, "true", "yes", 1, 0, new JsonArray(), new JsonObject() })
        {
            var body = settings.DeepClone().AsObject();
            body["agents_change_ci"] = wrong;
            var answer = await Put(routes, project, body);
            Assert.True(answer.Response.StatusCode == StatusCodes.Status422UnprocessableEntity, $"{wrong?.ToJsonString() ?? "null"} is refused with 422");
            var problem = JsonNode.Parse(await Harness.Body(answer))!.AsObject();
            Assert.Equal(["agents_change_ci"], problem["errors"]!.AsObject().Select(error => error.Key));
            Assert.True(await Stored(routes, project));
        }

        // Left out, the request is refused as its shape, 400, rather than read as off, so a client
        // that does not know the switch never turns it off by saving.
        var missing = settings.DeepClone().AsObject();
        missing.Remove("agents_change_ci");
        Assert.Equal(StatusCodes.Status400BadRequest, (await Put(routes, project, missing)).Response.StatusCode);
        Assert.True(await Stored(routes, project));
    }

    [Fact]
    public async Task ItIsOutsideEveryPreset()
    {
        // Turning it on or off never changes which preset matches, for each preset and custom.
        var presets = new (string Preset, Action<JsonObject> Fill)[]
        {
            (Presets.FullyAutomatic, body => { body["questions"] = false; body["waits_for_owner"] = "never"; }),
            (Presets.Guided, body => { body["questions"] = false; body["waits_for_owner"] = "sometimes"; body["wait_when_marked"] = true; body["wait_when_paths"] = true; body["wait_when_decision"] = true; }),
            (Presets.OnlyIMerge, body => { body["questions"] = true; body["waits_for_owner"] = "always"; }),
            (Presets.Custom, body => { body["questions"] = true; body["waits_for_owner"] = "never"; }),
        };

        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        var settings = Request(await Get(routes, project));
        foreach (var (preset, fill) in presets)
        {
            foreach (var on in new[] { false, true, false })
            {
                fill(settings);
                settings["agents_change_ci"] = on;
                var saved = await Put(routes, project, settings);
                Assert.Equal(StatusCodes.Status200OK, saved.Response.StatusCode);
                Assert.Equal(preset, (string?)JsonNode.Parse(await Harness.Body(saved))!["preset"]);
                Assert.Equal(preset, (string?)(await Get(routes, project))["preset"]);
            }
        }

        // And the rule itself never reads it.
        foreach (var on in new[] { false, true })
        {
            Assert.Equal(Presets.OnlyIMerge, Presets.Of(ProjectSettings.Defaults with { AgentsChangeCi = on }));
        }
    }

    [Fact]
    public async Task TheProjectSaysWhatTheSwitchMeansNow()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);

        // Each of the installation's answers, as the settings say it, on both routes.
        var answers = new (FakeWorld World, bool Unavailable, string Grant)[]
        {
            (Granting(null), false, CiGrant.NotGranted),
            (Granting("read"), false, CiGrant.NotGranted),
            (Granting("write"), false, CiGrant.Granted),
            (FakeWorld.Empty, false, CiGrant.NotGranted),
            (Granting("write"), true, CiGrant.Unread),
        };
        foreach (var (world, unavailable, grant) in answers)
        {
            routes.Fake.Replace(Routes.User, world);
            routes.Fake.SetUnavailable(Routes.User, unavailable);
            var settings = await Get(routes, project);
            Assert.Equal(grant, (string?)settings["ci_grant"]);
            Assert.False((bool)settings["agents_change_ci"]!);

            var body = Request(settings);
            body["agents_change_ci"] = true;
            var saved = await Put(routes, project, body);
            Assert.Equal(StatusCodes.Status200OK, saved.Response.StatusCode);
            var answer = JsonNode.Parse(await Harness.Body(saved))!.AsObject();
            Assert.Equal(grant, (string?)answer["ci_grant"]);
            Assert.True((bool)answer["agents_change_ci"]!);

            body["agents_change_ci"] = false;
            Assert.Equal(StatusCodes.Status200OK, (await Put(routes, project, body)).Response.StatusCode);
        }

        // Read as the app for the project's installation, never as the owner.
        Assert.All(
            routes.Host.Calls.Where(call => call.Operation == "WorkflowsGranted"),
            call => Assert.Equal((Routes.User, Staging.RepositoryId, Staging.Installation.ToString(System.Globalization.CultureInfo.InvariantCulture)), (call.User, call.Repository, call.Argument)));
        Assert.Contains(routes.Host.Calls, call => call.Operation == "WorkflowsGranted");
    }
}