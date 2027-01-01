using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Protocol;
using DevFlow.Tests.Jobs;
using DevFlow.Tests.Reading;
using DevFlow.Workers;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Machines;

/// <summary>
/// A machine's <c>sync</c>: the machine program reports the containers it runs and is told every
/// slot on its machine, whether each is wanted, and whether a run of its worker is under way; a
/// slot not wanted whose container is gone is deleted. See "Workers" and "Machines" in
/// devflow/README.md.
/// </summary>
public sealed class MachineSyncTests
{
    private const string Image = "platform-hosted/devflow-worker:2026.11.28";

    private const string Recipe = Placements.Placements.Recipe;

    private static CancellationToken Ct => Machines.Ct;

    [Fact]
    public async Task AMachineIsToldItsSlots()
    {
        await using var routes = await Routes.Start(settings: Machines.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
        var user = Machines.User;
        var fodr = await routes.Project(user, repository: 9001, name: "Fodr");
        var platform = await routes.Project(user, repository: 9002, name: "Personal-platform");
        await WorkerStore.RecipeRead(routes.Door, user, fodr, Recipe, Ct);
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE project_settings SET worker_memory_gb = 4 WHERE project_id = @fodr", new { fodr }, cancellationToken: Ct));
        }

        var (mini, miniKey) = await Slots.Machine(routes, user, "mac-mini");
        var (box, _) = await Slots.Machine(routes, user, "build-box");
        // Fodr has a recipe, so it wants worker slots; Personal-platform has none, so its setup slot.
        await Slots.Place(routes, user, fodr, mini, 2);
        await Slots.Place(routes, user, fodr, box, 1);
        await Slots.Place(routes, user, platform, mini, 1);
        // Down to one on the Mac mini: its second slot is kept, not wanted, while its container runs.
        await Slots.Place(routes, user, fodr, mini, 1);
        // Bob's own project on a machine of his.
        var bobs = await routes.Project(Machines.Bob, repository: 9003, name: "bobs");
        var (bobsMachine, _) = await Slots.Machine(routes, Machines.Bob, "bobs-box");
        await Slots.Place(routes, Machines.Bob, bobs, bobsMachine, 1);

        var first = await Slots.Slot(routes, fodr, mini, 1);
        var second = await Slots.Slot(routes, fodr, mini, 2);
        var setup = await Slots.Slot(routes, platform, mini, 1, "setup");
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE machines SET last_seen_at = last_seen_at - interval '10 minutes' WHERE id = @mini", new { mini }, cancellationToken: Ct));
        }

        var answer = await Slots.Synced(routes, miniKey, Slots.Container(second));

        Assert.Equal(["base_image", "slots"], answer.Select(pair => pair.Key));
        Assert.Equal(Image, (string)answer["base_image"]!);
        var slots = answer["slots"]!.AsArray().Select(slot => slot!.AsObject()).ToList();
        foreach (var slot in slots)
        {
            Assert.Equal(["id", "project_id", "project_name", "kind", "number", "wanted", "memory_gb", "recipe_version", "busy", "retry", "trial", "copy"], slot.Select(pair => pair.Key));
        }

        // Every slot on the Mac mini, and none on the build box or Bob's.
        Assert.Equal(new[] { first, second, setup }.Order(), slots.Select(slot => Guid.Parse((string)slot["id"]!)).Order());
        var fodrFirst = Assert.Single(slots, slot => (string)slot["id"]! == first.ToString());
        Assert.Equal(fodr, Guid.Parse((string)fodrFirst["project_id"]!));
        Assert.Equal("fodr", (string)fodrFirst["project_name"]!);
        Assert.Equal("worker", (string)fodrFirst["kind"]!);
        Assert.Equal(1, (int)fodrFirst["number"]!);
        Assert.True((bool)fodrFirst["wanted"]!);
        Assert.Equal(4, (int)fodrFirst["memory_gb"]!);
        Assert.Equal(Recipe, (string)fodrFirst["recipe_version"]!);
        Assert.False((bool)fodrFirst["busy"]!);
        Assert.False((bool)fodrFirst["retry"]!);
        var fodrSecond = Assert.Single(slots, slot => (string)slot["id"]! == second.ToString());
        Assert.Equal(2, (int)fodrSecond["number"]!);
        Assert.False((bool)fodrSecond["wanted"]!);
        var setupSlot = Assert.Single(slots, slot => (string)slot["id"]! == setup.ToString());
        Assert.Equal(platform, Guid.Parse((string)setupSlot["project_id"]!));
        Assert.Equal("personal-platform", (string)setupSlot["project_name"]!);
        Assert.Equal("setup", (string)setupSlot["kind"]!);
        Assert.True((bool)setupSlot["wanted"]!);
        Assert.Equal(2, (int)setupSlot["memory_gb"]!);
        // A setup slot's worker runs the base image itself, built from no recipe.
        Assert.Null(setupSlot["recipe_version"]);

        // The machine was seen now.
        var row = Assert.Single(await Machines.Rows(routes), machine => machine.Id == mini);
        Assert.Equal(routes.Time.GetUtcNow().UtcDateTime, row.LastSeenAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task ASlotIsBusyWhileItsRunIsUnderWay()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var (key, slot, machineKey, _) = await Slots.WorkerKey(jobs.Routes, Jobs.Jobs.User, jobs.Project);
        var hello = new JsonObject { ["worker_id"] = Jobs.Jobs.SecondWorker, ["name"] = "fodr-worker-2", ["recipe_version"] = "1", ["base_image"] = Jobs.Jobs.Image };
        Assert.Equal(StatusCodes.Status204NoContent, (await Workers.Workers.AsWorker(jobs.Routes.App, Workers.Workers.HelloPath, hello.ToJsonString(), null, Workers.Workers.Bearer(key))).Response.StatusCode);
        await Setup.SetupFixture.AllChecked(jobs.Routes.Database, jobs.Project, Ct);
        Assert.False(await Busy(jobs.Routes, machineKey, slot));

        var taken = await jobs.Next(Jobs.Jobs.SecondWorker, key);
        Assert.Equal(StatusCodes.Status200OK, taken.Response.StatusCode);
        var job = await Workers.Workers.Json(taken);
        Assert.True(await Busy(jobs.Routes, machineKey, slot));

        var result = Jobs.Jobs.Result(Jobs.Jobs.SecondWorker, (string)job["branch"]!);
        var sent = await Workers.Workers.AsWorker(jobs.Routes.App, WorkerApi.ResultPath(Guid.Parse((string)job["job_id"]!)), result.ToJsonString(), null, Workers.Workers.Bearer(key));
        Assert.Equal(StatusCodes.Status204NoContent, sent.Response.StatusCode);
        Assert.False(await Busy(jobs.Routes, machineKey, slot));
    }

    [Fact]
    public async Task ASlotNotWantedAndGoneIsDeleted()
    {
        await using var routes = await Routes.Start();
        var user = Machines.User;
        var project = await routes.Project(user);
        await WorkerStore.RecipeRead(routes.Door, user, project, Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, user, "mac-mini");
        var (box, _) = await Slots.Machine(routes, user, "build-box");
        await Slots.Place(routes, user, project, mini, 2);
        await Slots.Place(routes, user, project, box, 1);
        var first = await Slots.Slot(routes, project, mini, 1);
        var second = await Slots.Slot(routes, project, mini, 2);
        var boxes = await Slots.Slot(routes, project, box, 1);
        var secondKey = await Slots.NewKey(routes, miniKey, second);
        // None wanted on the build box, one on the Mac mini.
        await Slots.Place(routes, user, project, box, 0);
        await Slots.Place(routes, user, project, mini, 1);

        // Its container still runs: kept.
        await Slots.Synced(routes, miniKey, Slots.Container(second));
        Assert.Equal(new[] { boxes, first, second }.Order(), (await Slots.All(routes)).Order());

        // Gone: deleted, with its key. The wanted slot stays without a container, and the build
        // box's, not wanted, is the build box's to report.
        var answer = await Slots.Synced(routes, miniKey);
        Assert.Equal([first], answer["slots"]!.AsArray().Select(slot => Guid.Parse((string)slot!["id"]!)));
        Assert.Equal(new[] { boxes, first }.Order(), (await Slots.All(routes)).Order());
        var hello = await Workers.Workers.SayHello(routes, secondKey, Guid.NewGuid());
        Assert.Equal(StatusCodes.Status401Unauthorized, hello.Response.StatusCode);
    }

    [Fact]
    public async Task ASyncThatCouldNotListDeletesNothing()
    {
        await using var routes = await Routes.Start();
        var user = Machines.User;
        var project = await routes.Project(user);
        var (mini, miniKey) = await Slots.Machine(routes, user);
        var gone = await Slots.NotWanted(routes, user, project, mini);
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition("UPDATE machines SET last_seen_at = last_seen_at - interval '10 minutes'", cancellationToken: Ct));
        }

        // Docker could not list: the machine is seen, told its slots, and nothing is deleted, since
        // its container may still be there.
        var response = await Slots.SyncNotListed(routes, miniKey);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal([gone], (await Machines.Json(response))["slots"]!.AsArray().Select(slot => Guid.Parse((string)slot!["id"]!)));
        Assert.Equal([gone], await Slots.All(routes));
        Assert.True((bool)Assert.Single(await Machines.List(routes))!["online"]!);

        // Listed, and its container not there: deleted.
        await Slots.Synced(routes, miniKey);
        Assert.Empty(await Slots.All(routes));
    }

    [Fact]
    public async Task ASyncBreakingARuleIs422AndDeletesNothing()
    {
        await using var routes = await Routes.Start();
        var user = Machines.User;
        var project = await routes.Project(user);
        await WorkerStore.RecipeRead(routes.Door, user, project, Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, user);
        await Slots.Place(routes, user, project, mini, 2);
        await Slots.Place(routes, user, project, mini, 1);
        var before = await Slots.All(routes);

        foreach (var (json, field) in new[]
        {
            ("""{"listed": true}""", "containers"),
            ("""{"containers": []}""", "listed"),
            ($$"""{"listed": false, "containers": [{"slot_id": "{{Guid.NewGuid()}}", "state": "running", "recipe_version": null, "base_image": "b"}]}""", "containers"),
            ("""{"listed": true, "containers": [{"state": "running", "recipe_version": null, "base_image": "b"}]}""", "containers[0].slot_id"),
            ($$"""{"listed": true, "containers": [{"slot_id": "{{Guid.Empty}}", "state": "running", "recipe_version": null, "base_image": "b"}]}""", "containers[0].slot_id"),
            ($$"""{"listed": true, "containers": [{"slot_id": "{{Guid.NewGuid()}}", "state": " ", "recipe_version": null, "base_image": "b"}]}""", "containers[0].state"),
            ($$"""{"listed": true, "containers": [{"slot_id": "{{Guid.NewGuid()}}", "state": "running", "recipe_version": "", "base_image": "b"}]}""", "containers[0].recipe_version"),
            ($$"""{"listed": true, "containers": [{"slot_id": "{{Guid.NewGuid()}}", "state": "running", "recipe_version": null}]}""", "containers[0].base_image"),
        })
        {
            var response = await Workers.Workers.AsWorker(routes.App, Slots.SyncPath, json, null, Machines.Bearer(miniKey));
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, response.Response.StatusCode);
            Assert.Equal([field], (await Machines.Json(response))["errors"]!.AsObject().Select(pair => pair.Key));
        }

        // No key, or a worker's, is refused; and nothing was deleted.
        Assert.Equal(StatusCodes.Status401Unauthorized, (await Workers.Workers.AsWorker(routes.App, Slots.SyncPath, """{"listed": true, "containers": []}""")).Response.StatusCode);
        var workerKey = await Workers.Workers.NewKey(routes, project);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await Workers.Workers.AsWorker(routes.App, Slots.SyncPath, """{"listed": true, "containers": []}""", null, Workers.Workers.Bearer(workerKey))).Response.StatusCode);
        Assert.Subset((await Slots.All(routes)).ToHashSet(), before.ToHashSet());
    }

    [Fact]
    public async Task ASlotsStateIsStoredAndShown()
    {
        await using var routes = await Routes.Start();
        var user = Machines.User;
        var project = await routes.Project(user, repository: 9001, name: "Fodr");
        await WorkerStore.RecipeRead(routes.Door, user, project, Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, user, "mac-mini");
        // Enrolled a second later, so the Machines page's order, by when each enrolled, puts it
        // second; on the frozen clock the two would tie and fall to their ids.
        routes.Time.Advance(TimeSpan.FromSeconds(1));
        var (box, boxKey) = await Slots.Machine(routes, user, "build-box");
        await Slots.Place(routes, user, project, mini, 3);
        await Slots.Place(routes, user, project, box, 1);
        var first = await Slots.Slot(routes, project, mini, 1);
        var second = await Slots.Slot(routes, project, mini, 2);
        var third = await Slots.Slot(routes, project, mini, 3);
        var onBox = await Slots.Slot(routes, project, box, 1);
        const string Refused = "Line 3 of .devflow/Dockerfile is COPY . /app. A worker's image is built with no files of the project.";

        // Before any report, each slot is listed with no state.
        var before = Assert.IsType<JsonArray>((await Workers.Workers.List(routes, project))["slots"]);
        Assert.Equal(4, before.Count);
        Assert.All(before, slot => Assert.Null(slot!["state"]));

        Assert.Equal(StatusCodes.Status200OK, (await Report(routes, miniKey,
            Slots.Container(first),
            new JsonObject { ["slot_id"] = first, ["state"] = "running", ["problem"] = null },
            new JsonObject { ["slot_id"] = second, ["state"] = "building", ["problem"] = null },
            new JsonObject { ["slot_id"] = third, ["state"] = "failed", ["problem"] = Refused },
            // Another machine's slot, which this machine cannot report.
            new JsonObject { ["slot_id"] = onBox, ["state"] = "failed", ["problem"] = "not this machine's" })).Response.StatusCode);

        var slots = Assert.IsType<JsonArray>((await Workers.Workers.List(routes, project))["slots"]).Select(slot => slot!.AsObject()).ToList();
        foreach (var slot in slots)
        {
            Assert.Equal(["id", "machine_name", "kind", "number", "wanted", "state", "problem"], slot.Select(pair => pair.Key));
        }

        // By machine as the Machines page orders them, then kind and number.
        Assert.Equal(
            [
                (first.ToString(), "mac-mini", 1, "running", null),
                (second.ToString(), "mac-mini", 2, "building", null),
                (third.ToString(), "mac-mini", 3, "failed", Refused),
                (onBox.ToString(), "build-box", 1, null, null),
            ],
            slots.Select(slot => ((string)slot["id"]!, (string)slot["machine_name"]!, (int)slot["number"]!, (string?)slot["state"], (string?)slot["problem"])));
        Assert.All(slots, slot => Assert.Equal(("worker", true), ((string)slot["kind"]!, (bool)slot["wanted"]!)));

        // A sync that says nothing of a slot keeps what it last said; one that does replaces it.
        Assert.Equal(StatusCodes.Status200OK, (await Report(routes, miniKey, Slots.Container(first),
            new JsonObject { ["slot_id"] = second, ["state"] = "starting", ["problem"] = null })).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await Slots.Sync(routes, boxKey)).Response.StatusCode);
        slots = [.. Assert.IsType<JsonArray>((await Workers.Workers.List(routes, project))["slots"]).Select(slot => slot!.AsObject())];
        Assert.Equal(["running", "starting", "failed", null], slots.Select(slot => (string?)slot["state"]));
        Assert.Equal(Refused, (string?)slots[2]["problem"]);

        // Every state the program reports is stored, as the table's check allows it, and a problem
        // of several lines, such as a build's last, is kept as it is.
        foreach (var state in SlotStates.All)
        {
            Assert.Equal(StatusCodes.Status200OK, (await Report(routes, miniKey, Slots.Container(first),
                new JsonObject { ["slot_id"] = second, ["state"] = state, ["problem"] = null })).Response.StatusCode);
            Assert.Equal(state, (string?)Assert.IsType<JsonArray>((await Workers.Workers.List(routes, project))["slots"])[1]!["state"]);
        }

        const string Lines = "#6 0.412 E: Unable to locate package ripgrep\nERROR: failed to solve: exit code: 100";
        await Report(routes, miniKey, Slots.Container(first), new JsonObject { ["slot_id"] = second, ["state"] = "failed", ["problem"] = Lines });
        Assert.Equal(Lines, (string?)Assert.IsType<JsonArray>((await Workers.Workers.List(routes, project))["slots"])[1]!["problem"]);

        // What breaks a rule is 422 naming it, and stores nothing.
        foreach (var (report, field) in new[]
        {
            (new JsonObject { ["state"] = "running", ["problem"] = null }, "slots[0].slot_id"),
            (new JsonObject { ["slot_id"] = first, ["state"] = "sleeping", ["problem"] = null }, "slots[0].state"),
            (new JsonObject { ["slot_id"] = first, ["problem"] = null }, "slots[0].state"),
            (new JsonObject { ["slot_id"] = first, ["state"] = "failed", ["problem"] = new string('x', 501) }, "slots[0].problem"),
            (new JsonObject { ["slot_id"] = first, ["state"] = "failed", ["problem"] = " " }, "slots[0].problem"),
        })
        {
            var response = await Report(routes, miniKey, Slots.Container(first), report);
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, response.Response.StatusCode);
            Assert.Equal([field], (await Machines.Json(response))["errors"]!.AsObject().Select(pair => pair.Key));
        }

        Assert.Equal("running", (string?)Assert.IsType<JsonArray>((await Workers.Workers.List(routes, project))["slots"])[0]!["state"]);

        // 500 characters, the most, is kept whole.
        var longest = new string('y', 500);
        await Report(routes, miniKey, Slots.Container(first), new JsonObject { ["slot_id"] = third, ["state"] = "failed", ["problem"] = longest });
        Assert.Equal(longest, (string?)Assert.IsType<JsonArray>((await Workers.Workers.List(routes, project))["slots"])[2]!["problem"]);
    }

    /// <summary>The machine's sync, reporting the container it runs and how its slots stand.</summary>
    private static Task<HttpContext> Report(Routes routes, string machineKey, JsonObject container, params JsonObject[] slots) =>
        Workers.Workers.AsWorker(
            routes.App,
            Slots.SyncPath,
            new JsonObject { ["listed"] = true, ["containers"] = new JsonArray(container), ["slots"] = new JsonArray([.. slots]) }.ToJsonString(),
            null,
            Machines.Bearer(machineKey));

    private static async Task<bool> Busy(Routes routes, string machineKey, Guid slot) =>
        (bool)Assert.Single((await Slots.Synced(routes, machineKey, Slots.Container(slot)))["slots"]!.AsArray(), each => (string)each!["id"]! == slot.ToString())!["busy"]!;
}