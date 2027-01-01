using DevFlow.Copies;
using DevFlow.Placements;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Copies.Copying;

using MachineSupport = DevFlow.Tests.Machines.Machines;
using SlotSupport = DevFlow.Tests.Machines.Slots;

// The tests below are named as the card that asked for them names them, #724, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Copies;

/// <summary>
/// Where a copy of a feature runs: beside the workers on the machine with the most room, also one
/// with no worker of the project; in the place of one of the project's own workers only when no
/// machine has room, that worker finishing its card first and getting its place back when the copy
/// ends; never another project's; one copy at a time for each user; and what is missing when there
/// is no place. See "Trying a feature" in devflow/README.md.
/// </summary>
public sealed class CopyPlaceTests
{
    private const string Worker = WorkerSlots.Worker;
    private const string Try = WorkerSlots.Try;

    [Fact]
    public async Task A_copy_runs_beside_the_workers_where_there_is_room()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, _) = await Machine(routes, Routes.User, "mac-mini", 8);
        var (studio, _) = await Machine(routes, Routes.User, "studio", 16);
        await Place(routes, Routes.User, project, mini, 1);

        // The studio has the most room, and no worker or placement of the project: the copy runs
        // there, beside everything, and the Mac mini's worker keeps its place.
        var copy = await Asked(routes, project);
        Assert.Equal("studio", (string)copy["machine"]!);
        Assert.Equal(CopyStates.Waiting, (string)copy["state"]!);
        Assert.Equal(Head, (string)copy["commit"]!);
        Assert.False((bool)copy["borrows"]!);
        Assert.False((bool)copy["waits_for_place"]!);
        Assert.Equal(Sorted((mini, Worker, 1), (studio, Try, 1)), await Wanted(routes, project));

        // Its place is placed on the studio, which the Machines page counts.
        var studioListed = (await MachineSupport.List(routes)).Single(each => (string)each!["name"]! == "studio")!;
        Assert.Equal(2, (int)studioListed["memory_placed_gb"]!);

        // With room only beside the worker, on the Mac mini, it runs there too, borrowing nothing.
        Assert.Equal(StatusCodes.Status204NoContent, (await Close(routes)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await MachineSupport.Remove(routes, studio)).Response.StatusCode);
        copy = await Asked(routes, project);
        Assert.Equal("mac-mini", (string)copy["machine"]!);
        Assert.False((bool)copy["borrows"]!);
        Assert.Equal(Sorted((mini, Try, 1), (mini, Worker, 1)), await Wanted(routes, project));
    }

    [Fact]
    public async Task A_copy_borrows_a_workers_place_only_when_no_machine_has_room()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);

        // 4 GiB, 2 kept free and 2 placed: no room for the 2 a copy needs.
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, project, mini, 1);
        var slot = await SlotSupport.Slot(routes, project, mini);

        var copy = await Asked(routes, project);
        Assert.Equal("mac-mini", (string)copy["machine"]!);
        Assert.True((bool)copy["borrows"]!);
        Assert.True((bool)copy["waits_for_place"]!);

        // The worker's slot is lent, so not wanted, and kept; the copy's is not wanted before the
        // worker is gone.
        Assert.Empty(await Wanted(routes, project));
        Assert.Contains(await Slots(routes, project), each => each.Id == slot && !each.Wanted);

        // Its machine says the worker's container is still there: nothing moves. Once it is gone,
        // the lent slot is kept, and the copy's own is wanted.
        await Sync(routes, key, slot);
        Assert.Empty(await Wanted(routes, project));
        await Sync(routes, key);
        Assert.Equal([(mini, Try, 1)], await Wanted(routes, project));
        Assert.Contains(await Slots(routes, project), each => each.Id == slot && !each.Wanted);
        Assert.False((bool)(await Read(routes))!["waits_for_place"]!);

        // The machine's sync answers the copy's slot, built from the copy's commit and naming the
        // copy, and the lent one not wanted.
        var answer = await Sync(routes, key);
        var trySlot = Assert.Single(answer["slots"]!.AsArray(), each => (string)each!["kind"]! == Try)!;
        Assert.True((bool)trySlot["wanted"]!);
        Assert.Equal((string)(await Read(routes))!["commit"]!, (string)trySlot["recipe_version"]!);
        Assert.Equal((Guid)(await Read(routes))!["id"]!, (Guid)trySlot["copy"]!);
        Assert.Contains(answer["slots"]!.AsArray(), each => (Guid)each!["id"]! == slot && !(bool)each["wanted"]!);

        // More memory, and a copy asked for anew borrows nothing.
        Assert.Equal(StatusCodes.Status204NoContent, (await Close(routes)).Response.StatusCode);
        await MachineSupport.SayHello(routes, $$"""{"name": "mac-mini", "os": "linux", "arch": "x64", "program_version": "2026.11.28", "docker": "running", "docker_memory_bytes": {{8 * GiB}}}""", MachineSupport.Bearer(key));
        copy = await Asked(routes, project);
        Assert.False((bool)copy["borrows"]!);
    }

    [Fact]
    public async Task The_worker_it_borrows_from_finishes_its_card_first()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, project, mini, 1);
        var slot = await SlotSupport.Slot(routes, project, mini);
        var run = (await Worker(routes, Routes.User, project, slot, "worker-1", busy: true))!.Value;

        var copy = await Asked(routes, project);
        Assert.True((bool)copy["borrows"]!);

        // While its worker holds its run, the machine is told the slot is not wanted and busy, so it
        // waits for the run, and the copy waits for the place.
        var answer = await Sync(routes, key, slot);
        var lent = answer["slots"]!.AsArray().Single(each => (Guid)each!["id"]! == slot)!;
        Assert.False((bool)lent["wanted"]!);
        Assert.True((bool)lent["busy"]!);
        Assert.Empty(await Wanted(routes, project));
        Assert.True((bool)(await Read(routes))!["waits_for_place"]!);

        // The run ends; the machine removes the worker, and then the copy's slot is wanted.
        await Finish(routes, run);
        answer = await Sync(routes, key, slot);
        Assert.False((bool)answer["slots"]!.AsArray().Single(each => (Guid)each!["id"]! == slot)!["busy"]!);
        Assert.Empty(await Wanted(routes, project));
        await Sync(routes, key);
        Assert.Equal([(mini, Try, 1)], await Wanted(routes, project));
    }

    [Fact]
    public async Task Another_projects_worker_is_never_borrowed_from()
    {
        await using var routes = await Routes.Start();
        var other = await Project(routes, Routes.User, repository: 9003, name: "other");
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, _) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, other, mini, 1);

        // The Mac mini is full with the other project's worker, and this project has none.
        var why = await Refused(routes, project);
        Assert.Contains("none runs a worker of Personal-platform", why, StringComparison.Ordinal);
        Assert.Equal([(mini, Worker, 1)], await Wanted(routes, other));
        Assert.Empty(await Rows(routes));
    }

    [Fact]
    public async Task The_place_is_given_back_when_the_copy_ends()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, project, mini, 1);
        var slot = await SlotSupport.Slot(routes, project, mini);

        // Lent, then closed: the same slot is wanted again, and the copy's is not.
        await Asked(routes, project);
        await Sync(routes, key);
        Assert.Equal([(mini, Try, 1)], await Wanted(routes, project));
        Assert.Equal(StatusCodes.Status204NoContent, (await Close(routes)).Response.StatusCode);
        Assert.Equal([(mini, Worker, 1)], await Wanted(routes, project));
        Assert.Contains(await Slots(routes, project), each => each.Id == slot && each.Wanted);
        Assert.Equal(CopyStates.Ended, (string)(await Read(routes))!["state"]!);
        Assert.Equal(StatusCodes.Status404NotFound, (await Close(routes)).Response.StatusCode);

        // The copy's slot, no longer wanted, goes once its machine reports nothing in it.
        await Sync(routes, key, slot);
        Assert.DoesNotContain(await Slots(routes, project), each => each.Kind == Try);

        // Lent while the placements change, to none on the Mac mini: closed, it is given back as
        // they say now, not wanted, and goes.
        await Asked(routes, project);
        await Place(routes, Routes.User, project, mini, 0);
        Assert.Equal(StatusCodes.Status204NoContent, (await Close(routes)).Response.StatusCode);
        Assert.Empty(await Wanted(routes, project));
        await Sync(routes, key);
        Assert.Empty(await Slots(routes, project));

        // Lent from the studio, the only machine now, which is removed: the copy ends saying so,
        // and nothing of it is left wanted.
        Assert.Equal(StatusCodes.Status204NoContent, (await MachineSupport.Remove(routes, mini)).Response.StatusCode);
        var (studio, _) = await Machine(routes, Routes.User, "studio", 4);
        await Place(routes, Routes.User, project, studio, 1);
        var copy = await Asked(routes, project);
        Assert.Equal("studio", (string)copy["machine"]!);
        Assert.True((bool)copy["borrows"]!);
        Assert.Equal(StatusCodes.Status204NoContent, (await MachineSupport.Remove(routes, studio)).Response.StatusCode);
        var ended = (await Read(routes))!;
        Assert.Equal(CopyStates.Ended, (string)ended["state"]!);
        Assert.Equal(CopyStore.MachineRemoved, (string)ended["problem"]!);
        Assert.Null(ended["machine"]);
        Assert.Empty(await Wanted(routes, project));
    }

    [Fact]
    public async Task A_project_with_two_workers_builds_on_with_the_other()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);

        // 6 GiB, 2 kept free and two workers placed: full.
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 6);
        await Place(routes, Routes.User, project, mini, 2);
        var first = await SlotSupport.Slot(routes, project, mini, 1);
        var second = await SlotSupport.Slot(routes, project, mini, 2);
        await Worker(routes, Routes.User, project, first, "worker-1", busy: false);
        await Worker(routes, Routes.User, project, second, "worker-2", busy: true);

        // The idle worker's place is lent, not the busy one's, which builds on.
        var copy = await Asked(routes, project);
        Assert.True((bool)copy["borrows"]!);
        Assert.Equal([(mini, Worker, 2)], await Wanted(routes, project));
        Assert.Contains(await Slots(routes, project), each => each.Id == first && !each.Wanted);
        var answer = await Sync(routes, key, first, second);
        Assert.True((bool)answer["slots"]!.AsArray().Single(each => (Guid)each!["id"]! == second)!["wanted"]!);

        // Its Workers tab says the busy one works and the lent one is on hold for the copy.
        var workers = await Copying.Workers(routes, project);
        var doing = workers.ToDictionary(each => (string)each!["name"]!, each => each!["doing"]!);
        Assert.Equal("working", (string)doing["worker-2"]!["state"]!);
        Assert.Equal("on_hold", (string)doing["worker-1"]!["state"]!);
        Assert.Equal("trying", (string)doing["worker-1"]!["reason"]!);
        Assert.Equal("Feature 10", (string)doing["worker-1"]!["title"]!);
    }

    [Fact]
    public async Task With_no_place_anywhere_it_says_what_is_missing()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);

        // No machine at all, then one no longer online.
        Assert.Equal("No machine is online", await Refused(routes, project));
        var (_, miniKey) = await Machine(routes, Routes.User, "mac-mini", 3);
        routes.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("No machine is online", await Refused(routes, project));

        // Online again, with 3 GiB and 2 kept free: too little memory, and no worker to lend.
        await MachineSupport.SayHello(routes, $$"""{"name": "mac-mini", "os": "linux", "arch": "x64", "program_version": "2026.11.28", "docker": "running", "docker_memory_bytes": {{3 * GiB}}}""",
            MachineSupport.Bearer(miniKey));
        Assert.Equal(
            "No machine online has 2 GB free for a copy of Personal-platform, its memory per worker, and none runs a worker of Personal-platform to lend its place",
            await Refused(routes, project));

        // A commit whose project.json has no start, or no url.
        var noStart = await Project(routes, Routes.User, repository: 9004, name: "no-start");
        await Feature(routes, Routes.User, noStart, start: "", repository: 9004, name: "no-start");
        Assert.Equal($".devflow/project.json at {Head[..12]} has no start, so there is nothing to start", await Refused(routes, noStart));
        var noUrl = await Project(routes, Routes.User, repository: 9005, name: "no-url");
        await Feature(routes, Routes.User, noUrl, url: "", repository: 9005, name: "no-url");
        Assert.Equal($".devflow/project.json at {Head[..12]} has no url, so there is nothing to open", await Refused(routes, noUrl));
        Assert.Empty(await Rows(routes));
    }

    [Fact]
    public async Task Asking_for_a_second_copy_ends_the_first()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project, 10);
        await Feature(routes, Routes.User, project, 20);
        await Machine(routes, Routes.User, "mac-mini", 16);

        // Bob has a copy of his own.
        var bobs = await Project(routes, Routes.Bob, repository: 9002, name: "bobs");
        var bobsFeature = await Feature(routes, Routes.Bob, bobs, 10, repository: 9002, name: "bobs");
        await Machine(routes, Routes.Bob, "bobs-mini", 16);
        Assert.IsType<CopyAsked.Asked>(await Store(routes).Ask(Routes.Bob, bobs, bobsFeature, Head, Ct));

        var first = await Asked(routes, project, 10);
        var second = await Asked(routes, project, 20);
        Assert.NotEqual((Guid)first["id"]!, (Guid)second["id"]!);
        var rows = await Rows(routes);
        Assert.Equal(CopyStates.Ended, rows.Single(row => row.Id == (Guid)first["id"]!).State);
        Assert.Equal(CopyStates.Waiting, rows.Single(row => row.Id == (Guid)second["id"]!).State);
        Assert.Equal(20, (int)(await Read(routes))!["feature"]!);

        // Bob's is untouched.
        Assert.Equal(CopyStates.Waiting, rows.Single(row => row.UserId == Routes.Bob).State);

        // Asked again for the one it has, it is the same copy.
        Assert.Equal((Guid)second["id"]!, (Guid)(await Asked(routes, project, 20))["id"]!);
        Assert.Equal(3, (await Rows(routes)).Count);
    }

    [Fact]
    public async Task Two_askings_at_once_make_one_copy()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        await Machine(routes, Routes.User, "mac-mini", 16);

        var answers = await Task.WhenAll(Ask(routes, project), Ask(routes, project), Ask(routes, project));
        Assert.All(answers, answer => Assert.Equal(StatusCodes.Status200OK, answer.Response.StatusCode));
        var ids = new HashSet<Guid>();
        foreach (var answer in answers)
        {
            ids.Add((Guid)(await Json(answer))["id"]!);
        }

        Assert.Single(ids);
        Assert.Single(await Rows(routes));
        Assert.Single(await Wanted(routes, project));
    }

    [Fact]
    public async Task Only_a_feature_with_a_branch_can_be_tried()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Machine(routes, Routes.User, "mac-mini", 16);
        await Feature(routes, Routes.User, project, 10, branch: false);
        await Feature(routes, Routes.User, project, 20, head: Base);
        await Feature(routes, Routes.User, project, 30, state: "merged");
        await Feature(routes, Routes.User, project, 40, state: "closed");

        Assert.Equal("It has no branch yet", await Refused(routes, project, 10));
        Assert.Equal("Its branch has nothing on it yet", await Refused(routes, project, 20));
        Assert.Equal("It is merged already", await Refused(routes, project, 30));
        Assert.Equal("It is closed", await Refused(routes, project, 40));
        Assert.Equal(StatusCodes.Status404NotFound, (await Ask(routes, project, 50)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await Ask(routes, Guid.CreateVersion7(), 10)).Response.StatusCode);
        Assert.Empty(await Rows(routes));
        Assert.Null(await Read(routes));

        // With something on its branch, it can.
        await Feature(routes, Routes.User, project, 60);
        Assert.Equal(60, (int)(await Asked(routes, project, 60))["feature"]!);
    }

    private static List<(Guid, string, int)> Sorted(params (Guid, string, int)[] slots) => [.. slots.Order()];

}