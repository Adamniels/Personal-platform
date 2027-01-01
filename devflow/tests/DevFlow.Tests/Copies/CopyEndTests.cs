using Dapper;

using DevFlow.Copies;
using DevFlow.Placements;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Copies.Copying;

using MachineSupport = DevFlow.Tests.Machines.Machines;
using SlotSupport = DevFlow.Tests.Machines.Slots;

// The tests below are named as the card that asked for them names them, #728, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Copies;

/// <summary>
/// A copy closes by itself, on its project's minute: two hours after it was up, unless more time
/// was given, never past eight; when it waited more than two hours for its place; when its feature
/// is merged or closed; and with its project or its machine. Each end gives its place back. See
/// "Trying a feature" in devflow/README.md.
/// </summary>
public sealed class CopyEndTests
{
    private const string Worker = WorkerSlots.Worker;

    [Fact]
    public async Task A_copy_closes_two_hours_after_it_was_up()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, _) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, project, mini, 1);
        var slot = await SlotSupport.Slot(routes, project, mini);
        var copy = (Guid)(await Asked(routes, project))["id"]!;
        Assert.True((bool)(await Read(routes))!["borrows"]!);

        // Up an hour after it was asked for: its two hours run from then.
        routes.Time.Advance(TimeSpan.FromHours(1));
        await Up(routes, copy);

        routes.Time.Advance(CopyStore.Lasts - TimeSpan.FromSeconds(1));
        await Minute(routes, project);
        Assert.Equal(CopyStates.Up, (await Stored(routes)).State);

        routes.Time.Advance(TimeSpan.FromSeconds(1));
        await Minute(routes, project);
        var ended = await Stored(routes);
        Assert.Equal(CopyStates.Ended, ended.State);
        Assert.Equal(CopyStore.TimeUp, ended.Problem);
        Assert.Equal(ended.UpAt + CopyStore.Lasts, ended.EndedAt);

        // Its place is given back: the worker it borrowed from is wanted again.
        Assert.Equal([(mini, Worker, 1)], await Wanted(routes, project));
        Assert.Contains(await Slots(routes, project), each => each.Id == slot && each.Wanted);
    }

    [Fact]
    public async Task More_time_adds_two_hours_and_never_past_eight()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        await Machine(routes, Routes.User, "mac-mini", 8);
        var copy = (Guid)(await Asked(routes, project))["id"]!;

        // Not up, it has no end to move; with none open, there is nothing to give it to.
        var notUp = await MoreTime(routes);
        Assert.Equal(StatusCodes.Status409Conflict, notUp.Response.StatusCode);
        Assert.Equal("It is not up yet, so it has no end to move", (string)(await Json(notUp))["detail"]!);

        await Up(routes, copy);
        var up = (await Read(routes))!;
        var upAt = At(up["up_at"]);
        Assert.Equal(upAt + CopyStore.Lasts, At(up["close_at"]));
        Assert.Equal(upAt + CopyStore.LastsAtMost, At(up["latest_close_at"]));

        // Each two hours later, answered as the copy is read, until eight hours after it was up.
        foreach (var hours in new[] { 4, 6, 8 })
        {
            var given = await MoreTime(routes);
            Assert.Equal(StatusCodes.Status200OK, given.Response.StatusCode);
            Assert.Equal(upAt + TimeSpan.FromHours(hours), At((await Json(given))["close_at"]));
            Assert.Equal(upAt + TimeSpan.FromHours(hours), At((await Read(routes))!["close_at"]));
        }

        var most = await MoreTime(routes);
        Assert.Equal(StatusCodes.Status409Conflict, most.Response.StatusCode);
        Assert.Equal("It already closes eight hours after it was up, the longest a copy stays open", (string)(await Json(most))["detail"]!);
        Assert.Equal(upAt + CopyStore.LastsAtMost, At((await Read(routes))!["close_at"]));

        // One given more time when its end was not a whole two hours from the most stops there.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition("UPDATE copies SET close_at = up_at + interval '7 hours' WHERE id = @copy", new { copy }, cancellationToken: Ct));
        }

        Assert.Equal(upAt + CopyStore.LastsAtMost, At((await Json(await MoreTime(routes)))["close_at"]));

        // It closes at its new end, and not before; a change from another origin changes nothing.
        Assert.Equal(StatusCodes.Status403Forbidden, (await routes.App.Send("POST", MoreTimePath, Contract.Token, ("Origin", "https://elsewhere.example"))).Response.StatusCode);
        routes.Time.Advance(CopyStore.LastsAtMost - TimeSpan.FromSeconds(1));
        await Minute(routes, project);
        Assert.Equal(CopyStates.Up, (await Stored(routes)).State);
        routes.Time.Advance(TimeSpan.FromSeconds(1));
        await Minute(routes, project);
        Assert.Equal(CopyStates.Ended, (await Stored(routes)).State);
        Assert.IsType<MoreTimeGiven.NoCopy>(await Store(routes).GiveMoreTime(Routes.User, Ct));
    }

    [Fact]
    public async Task a_copy_that_never_came_up_does_not_wait_for_it()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        var feature = await Feature(routes, Routes.User, project);
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, project, mini, 1);
        var slot = await SlotSupport.Slot(routes, project, mini);
        await Worker(routes, Routes.User, project, slot, "worker-1", busy: true);
        await Asked(routes, project);

        // Its worker holds its card for longer than two hours: the copy waits, then is ended,
        // saying so, and the worker keeps its place.
        routes.Time.Advance(CopyStore.WaitsAtMost - TimeSpan.FromSeconds(1));
        await MachineSupport.SayHello(routes, $$"""{"name": "mac-mini", "os": "linux", "arch": "x64", "program_version": "2026.11.28", "docker": "running", "docker_memory_bytes": {{4 * GiB}}}""", MachineSupport.Bearer(key));
        await Minute(routes, project);
        var waiting = await Stored(routes);
        Assert.Equal(CopyStates.Waiting, waiting.State);
        Assert.True(waiting.WaitsForPlace);
        Assert.Null(waiting.CloseAt);

        routes.Time.Advance(TimeSpan.FromSeconds(1));
        await Minute(routes, project);
        var ended = await Stored(routes);
        Assert.Equal(CopyStates.Ended, ended.State);
        Assert.Equal(CopyStore.WaitedTooLong, ended.Problem);
        Assert.False(ended.WaitsForPlace);
        Assert.Contains(await Slots(routes, project), each => each.Id == slot && each.Wanted);

        // One that is building or starting is not ended by this: it is no longer waiting.
        Assert.IsType<CopyAsked.Asked>(await Store(routes).Ask(Routes.User, project, feature, Head, Ct));
        var second = (await Stored(routes)).Id;
        await Sync(routes, key);
        Assert.Equal(CopyMoved.Moved, await Store(routes).Move(Routes.User, second, CopyStates.Building, null, null, Ct));
        routes.Time.Advance(CopyStore.WaitsAtMost + TimeSpan.FromMinutes(1));
        await Minute(routes, project);
        Assert.Equal(CopyStates.Building, (await Stored(routes)).State);
    }

    [Fact]
    public async Task A_merge_or_a_close_of_the_feature_ends_its_copy()
    {
        foreach (var (state, why) in new[] { ("merged", CopyStore.FeatureMerged), ("closed", CopyStore.FeatureClosed) })
        {
            await using var routes = await Routes.Start();
            var project = await Project(routes, Routes.User);
            var feature = await Feature(routes, Routes.User, project);
            var (mini, _) = await Machine(routes, Routes.User, "mac-mini", 4);
            await Place(routes, Routes.User, project, mini, 1);
            var copy = (Guid)(await Asked(routes, project))["id"]!;
            await Up(routes, copy);

            // Sent back, or anything else short of merged or closed, it stays as it is.
            await SetState(routes, feature, "waiting_for_owner");
            await Minute(routes, project);
            Assert.Equal(CopyStates.Up, (await Stored(routes)).State);

            // Merged or closed, it ends on the read that found it so, and gives its place back.
            await SetState(routes, feature, state);
            await Minute(routes, project);
            var ended = (await Read(routes))!;
            Assert.Equal(CopyStates.Ended, (string)ended["state"]!);
            Assert.Equal(why, (string)ended["problem"]!);
            Assert.Equal([(mini, Worker, 1)], await Wanted(routes, project));
        }
    }

    [Fact]
    public async Task Disconnecting_the_project_or_removing_the_machine_ends_it()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 8);
        var copy = (Guid)(await Asked(routes, project))["id"]!;
        await Up(routes, copy);
        Assert.Contains((await Sync(routes, key))["slots"]!.AsArray(), each => (string)each!["kind"]! == WorkerSlots.Try);

        // Disconnected, the project takes its copy with it: there is none to read, and its machine
        // is answered no slot for it, so it removes the copy's container.
        var disconnected = await routes.App.Send("DELETE", $"/devflow/api/projects/{project}", Contract.Token, ("Origin", "https://platform.test"));
        Assert.Equal(StatusCodes.Status204NoContent, disconnected.Response.StatusCode);
        Assert.Null(await Read(routes));
        Assert.Empty(await Rows(routes));
        Assert.Empty((await Sync(routes, key))["slots"]!.AsArray());

        // Connected again, a copy on a machine that is removed ends with it, saying so.
        project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        copy = (Guid)(await Asked(routes, project))["id"]!;
        await Up(routes, copy);
        Assert.Equal(StatusCodes.Status204NoContent, (await MachineSupport.Remove(routes, mini)).Response.StatusCode);
        var ended = (await Read(routes))!;
        Assert.Equal(CopyStates.Ended, (string)ended["state"]!);
        Assert.Equal(CopyStore.MachineRemoved, (string)ended["problem"]!);
        Assert.True(ended["machine"] is null);
        Assert.Empty(await Wanted(routes, project));
    }

    /// <summary>Takes the copy up, as its machine and its worker do, at the harness's now.</summary>
    internal static async Task Up(Routes routes, Guid copy)
    {
        foreach (var state in new[] { CopyStates.Building, CopyStates.Starting })
        {
            Assert.Equal(CopyMoved.Moved, await Store(routes).Move(Routes.User, copy, state, null, null, Ct));
        }

        Assert.Equal(CopyMoved.Moved, await Store(routes).Move(Routes.User, copy, CopyStates.Up, "https://try.example.ts.net", null, Ct));
    }

    private const string MoreTimePath = "/devflow/api/copy/more-time";

    /// <summary>"Keep it two more hours", as the page sends it.</summary>
    private static Task<HttpContext> MoreTime(Routes routes) =>
        routes.App.Send("POST", MoreTimePath, Contract.Token, ("Origin", "https://platform.test"));

    private static DateTimeOffset At(System.Text.Json.Nodes.JsonNode? node) =>
        DateTimeOffset.Parse((string)node!, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The user's copy, read from the store, since the clock moved past their token.</summary>
    private static async Task<Copy> Stored(Routes routes) => (await Store(routes).Read(Routes.User, Ct))!;

    /// <summary>The project's minute, its read, with the code host not answering: a copy ends all the
    /// same, since ending one asks it nothing.</summary>
    private static async Task Minute(Routes routes, Guid project)
    {
        routes.Fake.SetUnavailable(Routes.User, true);
        await routes.Reader.Read(project, Routes.User, Ct);
        routes.Fake.SetUnavailable(Routes.User, false);
    }

    /// <summary>The feature's state, as a read of its pull request leaves it, set as the
    /// superuser.</summary>
    private static async Task SetState(Routes routes, Guid feature, string state)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        await admin.ExecuteAsync(new CommandDefinition("UPDATE features SET state = @state WHERE id = @feature", new { state, feature }, cancellationToken: Ct));
    }
}