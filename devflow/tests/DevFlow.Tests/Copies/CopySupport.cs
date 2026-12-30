using System.Text;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Copies;
using DevFlow.Tests.Link;
using DevFlow.Tests.Reading;
using DevFlow.Workers;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using MachineSupport = DevFlow.Tests.Machines.Machines;
using SlotSupport = DevFlow.Tests.Machines.Slots;

namespace DevFlow.Tests.Copies;

/// <summary>
/// What the tests of a copy of a feature share: a project with a recipe, a feature of it whose
/// branch has something on it, the commit's <c>.devflow/project.json</c> staged in the fake code
/// host, machines that said hello with Docker's memory, workers placed on them, and the user's
/// routes to ask for a copy, read it and close it, from the platform's origin with the user's
/// token in its cookie. See "Trying a feature" in devflow/README.md.
/// </summary>
internal static class Copying
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public const string Recipe = "0123456789abcdef0123456789abcdef01234567";

    /// <summary>The commit a feature's branch was made at.</summary>
    public const string Base = "1111111111111111111111111111111111111111";

    /// <summary>The commit a feature's branch is at, with something on it.</summary>
    public const string Head = "2222222222222222222222222222222222222222";

    public const string CopyPath = "/devflow/api/copy";

    public const long GiB = 1L << 30;

    public static string AskPath(Guid project, int feature) => $"/devflow/api/projects/{project}/features/{feature}/copy";

    /// <summary>A project of <paramref name="user"/>'s with its recipe read, so its placements want
    /// worker slots; and, unless <paramref name="tailscale"/> is false, the user's Tailscale key given,
    /// without which no copy is made.</summary>
    public static async Task<Guid> Project(Routes routes, Guid user, long repository = Reading.Reading.RepositoryId, string name = "Personal-platform", bool tailscale = true)
    {
        var project = await routes.Project(user, repository, name);
        await WorkerStore.RecipeRead(routes.Door, user, project, Recipe, Ct);
        if (tailscale)
        {
            await TailscaleKeyTests.Give(routes, user);
        }

        return project;
    }

    /// <summary>
    /// Feature <paramref name="number"/> of the project, its branch made at <see cref="Base"/> and
    /// watched at <paramref name="head"/>, or with no branch when <paramref name="branch"/> is
    /// false, inserted as the superuser; and the project's repository staged with a
    /// <c>.devflow/project.json</c> at <paramref name="head"/> with <paramref name="start"/> and
    /// <paramref name="url"/>, or <paramref name="projectFile"/> whole when it is given.
    /// </summary>
    public static async Task<Guid> Feature(Routes routes, Guid user, Guid project, int number = 10, string head = Head, bool branch = true, string state = "building",
        string start = "bash .devflow/start.sh", string url = "http://localhost:5173", long repository = Reading.Reading.RepositoryId, string name = "Personal-platform",
        string? projectFile = null)
    {
        var id = Guid.CreateVersion7();
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO features (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at,
                                      picked_title, picked_body_sha256, picked_body, branch, branch_base_commit)
                VALUES (@id, @project, @user, @number, @title, 'https://github.com/Adamniels/x/issues/' || @number, @state, 'none', now(), now(), now(),
                        @title, sha256(convert_to('body', 'UTF8')), 'body', CASE WHEN @branch THEN 'feature-' || @number END, CASE WHEN @branch THEN @base END)
                """,
                new { id, project, user, number, title = $"Feature {number}", state, branch, @base = Base },
                cancellationToken: Ct));
            if (branch)
            {
                await admin.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO branch_watches (project_id, user_id, feature_id, branch, last_activity_id, last_commit, began_at, last_read_at, last_attempt_at)
                    VALUES (@project, @user, @id, 'feature-' || @number, NULL, @head, now(), now(), now())
                    """,
                    new { id, project, user, number, head },
                    cancellationToken: Ct));
            }
        }

        var file = Encoding.UTF8.GetBytes(projectFile ?? Jobs.Jobs.ProjectFile(start: start, url: url));
        routes.Fake.Replace(user, new FakeWorld(
        [
            new FakeInstallation(Reading.Reading.Installation, "Adamniels",
            [
                new FakeRepository(repository, "Adamniels", name, [], [], [], [new FakeFile(".devflow/project.json", head, file)], []),
            ]),
        ]));
        return id;
    }

    /// <summary>A machine of <paramref name="user"/>'s that said hello with
    /// <paramref name="gigabytes"/> GiB of Docker's memory, so it is online with that.</summary>
    public static async Task<(Guid Machine, string Key)> Machine(Routes routes, Guid user, string name, int gigabytes)
    {
        var (machine, key) = await SlotSupport.Machine(routes, user, name);
        var hello = new JsonObject { ["name"] = name, ["os"] = "linux", ["arch"] = "x64", ["program_version"] = "2026.11.28", ["docker"] = "running", ["docker_memory_bytes"] = gigabytes * GiB };
        var response = await MachineSupport.SayHello(routes, hello.ToJsonString(), MachineSupport.Bearer(key));
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (machine, key);
    }

    /// <summary>Places workers of the project on the machine, keeping its other placements.</summary>
    public static Task Place(Routes routes, Guid user, Guid project, Guid machine, int workers) =>
        SlotSupport.Place(routes, user, project, machine, workers);

    /// <summary>A worker that said hello in the slot, holding a check's run under way when
    /// <paramref name="busy"/>, inserted as the superuser. Its run, or null.</summary>
    public static async Task<Guid?> Worker(Routes routes, Guid user, Guid project, Guid slot, string name, bool busy)
    {
        var worker = Guid.CreateVersion7();
        await using var admin = await routes.Database.OpenAdmin(Ct);
        var now = routes.Time.GetUtcNow();
        await admin.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO workers (project_id, id, user_id, name, recipe_version, base_image, first_seen_at, last_seen_at, slot_id)
            VALUES (@project, @worker, @user, @name, @recipe, 'platform-hosted/devflow-worker:2026.11.28', @now, @now, @slot)
            """,
            new { project, worker, user, name, recipe = Recipe, now, slot },
            cancellationToken: Ct));
        if (!busy)
        {
            return null;
        }

        var run = Guid.CreateVersion7();
        await admin.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO runs (id, project_id, user_id, worker_id, kind, branch, base, started_at, run_minutes, from_commit, recipe_version)
            VALUES (@run, @project, @user, @worker, 'check', 'main', 'main', @now, 30, @recipe, @recipe)
            """,
            new { run, project, user, worker, now, recipe = Recipe },
            cancellationToken: Ct));
        return run;
    }

    /// <summary>The run ends, as its worker's result ends it.</summary>
    public static async Task Finish(Routes routes, Guid run)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        await admin.ExecuteAsync(new CommandDefinition(
            "UPDATE runs SET finished_at = now(), result = 'succeeded' WHERE id = @run",
            new { run },
            cancellationToken: Ct));
    }

    /// <summary>"Try it", as the page sends it.</summary>
    public static Task<HttpContext> Ask(Routes routes, Guid project, int feature = 10) =>
        routes.App.SendJson("POST", AskPath(project, feature), Contract.Token, "{}");

    /// <summary>Asks, after checking a copy was answered.</summary>
    public static async Task<JsonObject> Asked(Routes routes, Guid project, int feature = 10)
    {
        var response = await Ask(routes, project, feature);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (await Json(response)).AsObject();
    }

    /// <summary>Why asking was refused, after checking it was a <c>409</c>.</summary>
    public static async Task<string> Refused(Routes routes, Guid project, int feature = 10)
    {
        var response = await Ask(routes, project, feature);
        Assert.Equal(StatusCodes.Status409Conflict, response.Response.StatusCode);
        return (string)(await Json(response))["detail"]!;
    }

    /// <summary>The user's copy as <c>GET /devflow/api/copy</c> answers it, null for none.</summary>
    public static async Task<JsonObject?> Read(Routes routes)
    {
        var response = await routes.App.Get(CopyPath, Contract.Token);
        if (response.Response.StatusCode == StatusCodes.Status204NoContent)
        {
            return null;
        }

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (await Json(response)).AsObject();
    }

    /// <summary>"Close it", as the page sends it.</summary>
    public static Task<HttpContext> Close(Routes routes) =>
        routes.App.Send("DELETE", CopyPath, Contract.Token, ("Origin", "https://platform.test"));

    /// <summary>The workers of the project's Workers tab, as its route answers them.</summary>
    public static async Task<JsonArray> Workers(Routes routes, Guid project)
    {
        var response = await routes.App.Get($"/devflow/api/projects/{project}/workers", Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (await Json(response))["workers"]!.AsArray();
    }

    public static CopyStore Store(Routes routes) => routes.App.Services.GetRequiredService<CopyStore>();

    public static async Task<JsonNode> Json(HttpContext response) => JsonNode.Parse(await Harness.Body(response))!;

    /// <summary>The project's slots, read as the superuser, by machine, kind and number.</summary>
    public static async Task<List<SlotRow>> Slots(Routes routes, Guid project)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<SlotRow>(new CommandDefinition(
            "SELECT id AS Id, machine_id AS MachineId, kind AS Kind, number AS Number, wanted AS Wanted FROM worker_slots WHERE project_id = @project ORDER BY machine_id, kind, number",
            new { project },
            cancellationToken: Ct))];
    }

    /// <summary>The project's wanted slots, as (machine, kind, number), sorted.</summary>
    public static async Task<List<(Guid Machine, string Kind, int Number)>> Wanted(Routes routes, Guid project) =>
        [.. (await Slots(routes, project)).Where(slot => slot.Wanted).Select(slot => (slot.MachineId, slot.Kind, slot.Number)).Order()];

    /// <summary>The machine's sync, reporting a running container for each of
    /// <paramref name="containers"/>.</summary>
    public static async Task<JsonObject> Sync(Routes routes, string machineKey, params Guid[] containers)
    {
        var response = await SlotSupport.Sync(routes, machineKey, [.. containers.Select(slot => SlotSupport.Container(slot))]);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (await Json(response)).AsObject();
    }

    /// <summary>Every copy stored, read as the superuser.</summary>
    public static async Task<List<CopyRow>> Rows(Routes routes)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<CopyRow>(new CommandDefinition(
            "SELECT id AS Id, user_id AS UserId, project_id AS ProjectId, state AS State, slot_id AS SlotId, machine_id AS MachineId FROM copies ORDER BY asked",
            cancellationToken: Ct))];
    }

    internal sealed record SlotRow(Guid Id, Guid MachineId, string Kind, int Number, bool Wanted);

    internal sealed record CopyRow(Guid Id, Guid UserId, Guid ProjectId, string State, Guid? SlotId, Guid? MachineId);
}