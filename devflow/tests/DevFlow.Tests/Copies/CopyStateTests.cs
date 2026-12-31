using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Copies;
using DevFlow.Jobs;
using DevFlow.Tests.Link;
using DevFlow.Tests.Reading;
using DevFlow.Watching;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Copies.Copying;

using MachineSupport = DevFlow.Tests.Machines.Machines;
using SlotSupport = DevFlow.Tests.Machines.Slots;

namespace DevFlow.Tests.Copies;

/// <summary>
/// A copy's states as the fake's machine and worker take it through them, what a machine keeps
/// free for other things, and what the worker that lent its place says on Home and to a card that
/// waits for it. See "Trying a feature" and "Machines" in devflow/README.md.
/// </summary>
public sealed class CopyStateTests
{
    private static string MovePath(Guid copy) => $"/devflow/api/fake/copies/{copy}";

    private static string KeepFreePath(Guid machine) => $"/devflow/api/machines/{machine}/keep-free";

    private static Task<HttpContext> Move(Routes routes, Guid copy, string state, string? address = null, string? problem = null) =>
        routes.App.SendJson("POST", MovePath(copy), Contract.Token, new JsonObject { ["state"] = state, ["address"] = address, ["problem"] = problem }.ToJsonString());

    [Fact]
    public async Task TheFakeTakesACopyThroughEachState()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        await Machine(routes, Routes.User, "mac-mini", 16);
        var copy = (Guid)(await Asked(routes, project))["id"]!;

        // Forward only, and up only with an address, which it then has until two hours later.
        Assert.Equal(StatusCodes.Status409Conflict, (await Move(routes, copy, CopyStates.Up)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await Move(routes, copy, CopyStates.Building)).Response.StatusCode);
        Assert.Equal(CopyStates.Building, (string)(await Read(routes))!["state"]!);
        Assert.Equal(StatusCodes.Status409Conflict, (await Move(routes, copy, CopyStates.Waiting)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await Move(routes, copy, CopyStates.Starting)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await Move(routes, copy, CopyStates.Up, address: "https://try.example.ts.net")).Response.StatusCode);
        var up = (await Read(routes))!;
        Assert.Equal(CopyStates.Up, (string)up["state"]!);
        Assert.Equal("https://try.example.ts.net", (string)up["address"]!);
        Assert.Equal(DateTimeOffset.Parse((string)up["up_at"]!, System.Globalization.CultureInfo.InvariantCulture) + CopyStore.Lasts,
            DateTimeOffset.Parse((string)up["close_at"]!, System.Globalization.CultureInfo.InvariantCulture));

        // Failed, with why, it ends and gives its place back; nothing moves it after.
        Assert.Equal(StatusCodes.Status409Conflict, (await Move(routes, copy, CopyStates.Failed)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await Move(routes, copy, CopyStates.Failed, problem: "The build failed")).Response.StatusCode);
        var failed = (await Read(routes))!;
        Assert.Equal(CopyStates.Failed, (string)failed["state"]!);
        Assert.Equal("The build failed", (string)failed["problem"]!);
        Assert.NotNull(failed["ended_at"]);
        Assert.Empty(await Wanted(routes, project));
        Assert.Equal(StatusCodes.Status409Conflict, (await Move(routes, copy, CopyStates.Building)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await Move(routes, Guid.CreateVersion7(), CopyStates.Building)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, (await Move(routes, copy, "flying")).Response.StatusCode);
    }

    [Fact]
    public async Task AMachineKeepsMemoryFreeForOtherThings()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, _) = await Machine(routes, Routes.User, "mac-mini", 4);

        // 2 GB by default: 4 GiB less 2 leaves the 2 a copy needs.
        Assert.Equal(2, (int)(await MachineSupport.List(routes)).Single()!["keep_free_gb"]!);

        // Kept free 3, it has no room.
        var saved = await routes.App.SendJson("PUT", KeepFreePath(mini), Contract.Token, """{"keep_free_gb": 3}""");
        Assert.Equal(StatusCodes.Status200OK, saved.Response.StatusCode);
        Assert.Equal(3, (int)(await Json(saved))["keep_free_gb"]!);
        Assert.Equal(3, (int)(await MachineSupport.List(routes)).Single()!["keep_free_gb"]!);
        Assert.StartsWith("No machine online has 2 GB free", await Refused(routes, project), StringComparison.Ordinal);

        // Kept free 0, it has.
        await routes.App.SendJson("PUT", KeepFreePath(mini), Contract.Token, """{"keep_free_gb": 0}""");
        Assert.Equal("mac-mini", (string)(await Asked(routes, project))["machine"]!);

        // 0 to 64 whole GB, and only the caller's own machine.
        foreach (var wrong in new[] { "-1", "65", "1.5", "null" })
        {
            var refused = await routes.App.SendJson("PUT", KeepFreePath(mini), Contract.Token, $$"""{"keep_free_gb": {{wrong}}}""");
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Response.StatusCode);
        }

        var bobs = (await MachineSupport.Enrolled(routes, "bobs-mini", await MachineSupport.CodeOf(routes, Routes.Bob))).Machine;
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.SendJson("PUT", KeepFreePath(bobs), Contract.Token, """{"keep_free_gb": 1}""")).Response.StatusCode);
    }

    [Fact]
    public async Task ALentWorkerSaysSoOnHomeAndToTheCardsItHoldsBack()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, project, mini, 1);
        var slot = await SlotSupport.Slot(routes, project, mini);
        await Worker(routes, Routes.User, project, slot, "worker-1", busy: false);
        await Asked(routes, project);

        // On Home, the lent place is a row of its own, on hold for the copy, even once its worker is
        // gone.
        await Sync(routes, key);
        var display = await routes.App.Get("/devflow/api/display", Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, display.Response.StatusCode);
        var rows = (await Json(display))["workers"]!.AsArray().Single()!["rows"]!.AsArray();
        var row = Assert.Single(rows)!;
        Assert.Equal("on_hold", (string)row["state"]!);
        Assert.Equal("trying", (string)row["reason"]!);
        Assert.Equal("Feature 10", (string)row["title"]!);

        // The project's only worker is lent, so a card that would run waits, saying so.
        var situation = new ProjectSituation("Personal-platform", false, ProjectHold.None, null, SetupGate.Checked, null, DevFlow.ClaudeLogin.ClaudeLoginState.Ok, true, Protocol.Job.Build, Recipe,
            routes.Time.GetUtcNow(), Lent: new WaitReason.Trying("Feature 10", null));
        var decision = Assert.IsType<Decision.Wait>(RunDecision.Of(situation));
        Assert.Equal("On hold: you are trying Feature 10", decision.Reason.Sentence);
    }

    [Fact]
    public async Task TheCopysOwnWorkerIsNeverAWorkerOfTheProject()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var started = await CopyRuns.Start(jobs, new string('c', 40));
        await CopyRuns.Hello(jobs, started.Key, started.Commit);

        // The project's own worker was last heard from a day ago: only the copy's worker is seen.
        var now = jobs.Routes.Time.GetUtcNow();
        await using (var admin = await jobs.Routes.Database.OpenAdmin(CopyRuns.Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE workers SET last_seen_at = @old WHERE id = @worker",
                new { old = now.AddDays(-1).UtcDateTime, worker = Jobs.Jobs.FirstWorker },
                cancellationToken: CopyRuns.Ct));
        }

        // Beside the workers, no worker of the project takes its card.
        var beside = await RunDecision.ReadForPage(jobs.Routes.Door, Jobs.Jobs.User, jobs.Project, Jobs.Jobs.Image, now, CopyRuns.Ct);
        Assert.NotNull(beside);
        Assert.False(beside.WorkerSeen);
        Assert.IsType<WaitReason.NoWorker>(Assert.IsType<Decision.Wait>(RunDecision.Of(beside)).Reason);

        // In the place of the project's only worker, its card waits for the copy, saying so.
        await using (var admin = await jobs.Routes.Database.OpenAdmin(CopyRuns.Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                UPDATE copies SET slot_id = (SELECT id FROM worker_slots WHERE project_id = @project AND kind = 'worker'), place_free_at = @now WHERE id = @copy;
                UPDATE worker_slots SET wanted = false WHERE project_id = @project AND kind = 'worker';
                """,
                new { project = jobs.Project, copy = started.Copy, now = now.UtcDateTime },
                cancellationToken: CopyRuns.Ct));
        }

        var lent = await RunDecision.ReadForPage(jobs.Routes.Door, Jobs.Jobs.User, jobs.Project, Jobs.Jobs.Image, now, CopyRuns.Ct);
        Assert.NotNull(lent);
        Assert.Equal("On hold: you are trying Feature 10", Assert.IsType<Decision.Wait>(RunDecision.Of(lent)).Reason.Sentence);
    }

    [Fact]
    public async Task TheCopysWorkerSaysOnTheWorkersTabThatItRunsTheCopy()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var started = await CopyRuns.Start(jobs, new string('c', 40));
        await CopyRuns.Hello(jobs, started.Key, started.Commit);
        Assert.Equal(StatusCodes.Status200OK, (await CopyRuns.Next(jobs, started.Key)).Response.StatusCode);

        var workers = await Copying.Workers(jobs.Routes, jobs.Project);
        var doing = workers.Single(each => (Guid)each!["id"]! == CopyRuns.TryWorker)!["doing"]!;
        Assert.Equal("working", (string)doing["state"]!);
        Assert.Equal(WorkerDoings.Trying, (string)doing["doing"]!);
        Assert.Equal("Feature 10", (string)doing["title"]!);
    }
}