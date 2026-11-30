using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Projects;
using DevFlow.Settings;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

using PlatformData;
using PlatformData.Testing;

namespace DevFlow.Tests.Projects;

/// <summary>
/// A project's setting "Agents may change CI", <c>agents_change_ci</c>: off for a new project and,
/// by its migration, for every project there was; saved through <c>PUT</c> as a boolean and nothing
/// else; and outside every preset. Through <c>GET</c> and <c>PUT /devflow/api/projects/{id}/settings</c> against a real Postgres.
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
}