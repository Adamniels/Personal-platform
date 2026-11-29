using DevFlow.Tests.Reading;
using DevFlow.Workers;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Machines;

/// <summary>
/// "Try again" on a slot, <c>POST /devflow/api/projects/{id}/slots/{slot}/retry</c>: it marks the
/// slot, and the machine's next <c>sync</c> answers it as <c>retry: true</c> once, so the machine
/// program tries again a build or a start that failed. See "Replacing" under "The machine program"
/// in devflow/README.md.
/// </summary>
public sealed class SlotRetryTests
{
    private static CancellationToken Ct => Machines.Ct;

    private static string RetryPath(Guid project, Guid slot) => $"/devflow/api/projects/{project}/slots/{slot}/retry";

    private static Task<HttpContext> Retry(Routes routes, Guid project, Guid slot) =>
        routes.App.SendJson("POST", RetryPath(project, slot), Contract.Token, "");

    private static async Task<bool> Retried(Routes routes, string machineKey, Guid slot)
    {
        var synced = await Slots.Synced(routes, machineKey);
        return (bool)synced["slots"]!.AsArray().Single(each => (string)each!["id"]! == slot.ToString())!["retry"]!;
    }

    [Fact]
    public async Task TryAgainIsAnsweredOnceBySync()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Machines.User);
        await WorkerStore.RecipeRead(routes.Door, Machines.User, project, Placements.Placements.Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, Machines.User, "mac-mini");
        await Slots.Place(routes, Machines.User, project, mini, 2);
        var first = await Slots.Slot(routes, project, mini, 1);
        var second = await Slots.Slot(routes, project, mini, 2);
        Assert.False(await Retried(routes, miniKey, first));

        var response = await Retry(routes, project, first);

        Assert.Equal(StatusCodes.Status204NoContent, response.Response.StatusCode);
        // Once, and only for the slot pressed.
        var synced = await Slots.Synced(routes, miniKey);
        var slots = synced["slots"]!.AsArray();
        Assert.True((bool)slots.Single(each => (string)each!["id"]! == first.ToString())!["retry"]!);
        Assert.False((bool)slots.Single(each => (string)each!["id"]! == second.ToString())!["retry"]!);
        Assert.False(await Retried(routes, miniKey, first));

        // Pressed twice before a sync is still once.
        Assert.Equal(StatusCodes.Status204NoContent, (await Retry(routes, project, first)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await Retry(routes, project, first)).Response.StatusCode);
        Assert.True(await Retried(routes, miniKey, first));
        Assert.False(await Retried(routes, miniKey, first));
    }

    [Fact]
    public async Task OnlyASlotOfTheCallersProject()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Machines.User);
        var other = await routes.Project(Machines.User, repository: 9002, name: "Personal-platform");
        await WorkerStore.RecipeRead(routes.Door, Machines.User, project, Placements.Placements.Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, Machines.User, "mac-mini");
        await Slots.Place(routes, Machines.User, project, mini, 1);
        var slot = await Slots.Slot(routes, project, mini, 1);
        var bobs = await routes.Project(Machines.Bob, repository: 9003, name: "bobs");
        var (bobsMachine, bobsKey) = await Slots.Machine(routes, Machines.Bob, "bobs-box");
        await Slots.Place(routes, Machines.Bob, bobs, bobsMachine, 1);
        var bobsSlot = await Slots.Slot(routes, bobs, bobsMachine, 1, DevFlow.Placements.WorkerSlots.Setup);

        // Another project's slot, another user's, or none: 404, the same for each, marking nothing.
        Assert.Equal(StatusCodes.Status404NotFound, (await Retry(routes, other, slot)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await Retry(routes, bobs, bobsSlot)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await Retry(routes, project, bobsSlot)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await Retry(routes, project, Guid.CreateVersion7())).Response.StatusCode);
        Assert.False(await Retried(routes, miniKey, slot));
        Assert.False(await Retried(routes, bobsKey, bobsSlot));

        // A user's route: without the token, or from another origin, it is refused.
        Assert.Equal(StatusCodes.Status401Unauthorized, (await routes.App.SendJson("POST", RetryPath(project, slot), null, "")).Response.StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, (await routes.App.Send("POST", RetryPath(project, slot), Contract.Token, ("Origin", "https://evil.test"))).Response.StatusCode);
        Assert.False(await Retried(routes, miniKey, slot));
    }
}