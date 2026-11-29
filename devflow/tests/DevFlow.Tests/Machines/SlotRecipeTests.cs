using System.Text;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Protocol;
using DevFlow.Recipes;
using DevFlow.Tests.Reading;
using DevFlow.Workers;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Machines;

/// <summary>
/// The recipe of a machine's slot, <c>GET /devflow/api/machine/slots/{id}/recipe</c>: what the
/// worker's recipe route answers, fetched with the machine's own key, so the machine program
/// builds a worker's new image while the slot's old worker still holds a run and the key it was
/// given. See "Replacing" under "The machine program" in devflow/README.md.
/// </summary>
public sealed class SlotRecipeTests
{
    private const string Recipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get install -y ripgrep\n";

    private static CancellationToken Ct => Machines.Ct;

    private static Task<HttpContext> Get(Routes routes, Guid slot, string? key) =>
        key is null
            ? routes.App.Send("GET", MachineApi.SlotRecipePath(slot))
            : routes.App.Send("GET", MachineApi.SlotRecipePath(slot), null, ("Authorization", Machines.Bearer(key)));

    [Fact]
    public async Task AMachineFetchesItsWorkerSlotsRecipeWithItsKey()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Machines.User);
        await WorkerStore.RecipeRead(routes.Door, Machines.User, project, Placements.Placements.Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, Machines.User, "mac-mini");
        await Slots.Place(routes, Machines.User, project, mini, 1);
        var slot = await Slots.Slot(routes, project, mini, 1);
        var bytes = Encoding.UTF8.GetBytes(Recipe);
        Workers.RecipeTests.Stage(routes, Machines.User, (".devflow/Dockerfile", "main", bytes));

        var response = await Get(routes, slot, miniKey);

        // As the worker's route answers it, read as the slot's user, and the version recorded.
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal("text/plain; charset=utf-8", response.Response.ContentType);
        Assert.Equal(Recipe, await Harness.Body(response));
        var version = FakeCodeHost.FolderVersion([(".devflow/Dockerfile", bytes)]);
        Assert.Equal(version, (string?)response.Response.Headers[RecipeEndpoints.VersionHeader]);
        Assert.Equal("no-store", (string?)response.Response.Headers.CacheControl);
        Assert.Equal("nosniff", (string?)response.Response.Headers.XContentTypeOptions);
        Assert.Contains(routes.Host.Calls, call => call.Operation == "FolderFile" && call.User == Machines.User);
        var synced = await Slots.Synced(routes, miniKey);
        Assert.Equal(version, (string)synced["slots"]![0]!["recipe_version"]!);

        // No slot key was made for it, so a worker of the slot keeps the one it has.
        await using var admin = await routes.Database.OpenAdmin(Ct);
        Assert.Equal(0, await admin.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT count(*) FROM worker_keys WHERE slot_id = @slot", new { slot }, cancellationToken: Ct)));
    }

    [Fact]
    public async Task OnlyTheMachinesOwnWorkerSlotsRecipe()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Machines.User);
        await WorkerStore.RecipeRead(routes.Door, Machines.User, project, Placements.Placements.Recipe, Ct);
        var platform = await routes.Project(Machines.User, repository: 9002, name: "Personal-platform");
        var (mini, miniKey) = await Slots.Machine(routes, Machines.User, "mac-mini");
        var (_, boxKey) = await Slots.Machine(routes, Machines.User, "build-box");
        await Slots.Place(routes, Machines.User, project, mini, 1);
        await Slots.Place(routes, Machines.User, platform, mini, 1);
        var slot = await Slots.Slot(routes, project, mini, 1);
        var setup = await Slots.Slot(routes, platform, mini, 1, DevFlow.Placements.WorkerSlots.Setup);
        Workers.RecipeTests.Stage(routes, Machines.User, (".devflow/Dockerfile", "main", Encoding.UTF8.GetBytes(Recipe)));
        var (_, bobsKey) = await Slots.Machine(routes, Machines.Bob, "bobs-box");

        // Another machine's slot, the same user's or another's, is none; a setup slot has no
        // recipe, since its worker runs the base image itself.
        Assert.Equal(StatusCodes.Status404NotFound, (await Get(routes, slot, boxKey)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await Get(routes, slot, bobsKey)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await Get(routes, setup, miniKey)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await Get(routes, Guid.CreateVersion7(), miniKey)).Response.StatusCode);
        Assert.DoesNotContain(routes.Host.Calls, call => call.Operation == "FolderFile");

        // Without a key, with a worker's or with a user's token, nothing is read.
        Assert.Equal(StatusCodes.Status401Unauthorized, (await Get(routes, slot, null)).Response.StatusCode);
        var workerKey = await Slots.NewKey(routes, miniKey, slot);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await Get(routes, slot, workerKey)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await routes.App.Get(MachineApi.SlotRecipePath(slot), Contract.Token)).Response.StatusCode);
        Assert.DoesNotContain(routes.Host.Calls, call => call.Operation == "FolderFile");
    }

    [Fact]
    public async Task ARecipeThatCopiesIsRefusedAsForTheWorker()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Machines.User);
        await WorkerStore.RecipeRead(routes.Door, Machines.User, project, Placements.Placements.Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, Machines.User, "mac-mini");
        await Slots.Place(routes, Machines.User, project, mini, 1);
        var slot = await Slots.Slot(routes, project, mini, 1);
        Workers.RecipeTests.Stage(routes, Machines.User, (".devflow/Dockerfile", "main", "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nCOPY . /app\n"u8.ToArray()));

        var response = await Get(routes, slot, miniKey);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, response.Response.StatusCode);
        Assert.Equal(3, (int)(await Machines.Json(response))["line"]!);

        // And one that is not there is said.
        Workers.RecipeTests.Stage(routes, Machines.User);
        var missing = await Get(routes, slot, miniKey);
        Assert.Equal(StatusCodes.Status404NotFound, missing.Response.StatusCode);
        Assert.Equal(RecipeEndpoints.Missing, (string)(await Machines.Json(missing))["detail"]!);
    }
}