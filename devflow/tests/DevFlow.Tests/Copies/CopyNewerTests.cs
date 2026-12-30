using System.Text;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Copies;
using DevFlow.Placements;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Copies.Copying;

using SlotSupport = DevFlow.Tests.Machines.Slots;

// The tests below are named as the card that asked for them names them, #728, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Copies;

/// <summary>
/// A copy never changes under the owner: when its feature's branch moves on, the copy stays at its
/// commit and the feature's page says how many commits it is behind; started again, it takes the
/// newest commit on the same machine, in the same place. See "Trying a feature" in
/// devflow/README.md.
/// </summary>
public sealed class CopyNewerTests
{
    /// <summary>The commit the feature's branch moves on to.</summary>
    private const string Newer = "3333333333333333333333333333333333333333";

    [Fact]
    public async Task A_new_commit_changes_nothing_in_the_copy()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (_, key) = await Machine(routes, Routes.User, "mac-mini", 8);
        var copy = (Guid)(await Asked(routes, project))["id"]!;
        await CopyEndTests.Up(routes, copy);
        var before = (await Read(routes))!;
        Assert.True((await Try(routes, project))["behind"] is null);

        // The branch moves on three commits, and the project's minute counts them.
        await MoveBranch(routes, project, Newer);
        routes.Host.AheadAnswer = 3;
        await Minute(routes, project);

        // The copy is as it was: the same commit, state, address and end, and its machine is told
        // nothing new.
        var after = (await Read(routes))!;
        foreach (var field in new[] { "id", "commit", "state", "address", "up_at", "close_at", "machine" })
        {
            Assert.Equal(before[field]?.ToJsonString(), after[field]?.ToJsonString());
        }

        var trySlot = (await Sync(routes, key))["slots"]!.AsArray().Single(each => (string)each!["kind"]! == WorkerSlots.Try)!;
        Assert.Equal(Head, (string)trySlot["recipe_version"]!);

        // The feature's page says how many commits it is behind, counted once for that commit.
        Assert.Equal(3, (int)(await Try(routes, project))["behind"]!);
        routes.Host.AheadAnswer = 5;
        await Minute(routes, project);
        Assert.Equal(3, (int)(await Try(routes, project))["behind"]!);

        // Moved on again, it is counted again; until then a comparison the code host does not
        // answer leaves the count as it was.
        await MoveBranch(routes, project, "4444444444444444444444444444444444444444");
        Assert.True((await Try(routes, project))["behind"] is null);
        routes.Host.AheadAnswer = null;
        await Minute(routes, project);
        Assert.True((await Try(routes, project))["behind"] is null);
        routes.Host.AheadAnswer = 4;
        await Minute(routes, project);
        Assert.Equal(4, (int)(await Try(routes, project))["behind"]!);
    }

    [Fact]
    public async Task Starting_it_again_takes_the_newest_commit_and_keeps_the_machine()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        await Machine(routes, Routes.User, "mac-mini", 8);
        var first = (Guid)(await Asked(routes, project))["id"]!;
        await CopyEndTests.Up(routes, first);

        // A machine with more room comes online, and the branch moves on.
        await Machine(routes, Routes.User, "studio", 32);
        await MoveBranch(routes, project, Newer);
        Stage(routes, Newer);
        routes.Host.AheadAnswer = 2;
        await Minute(routes, project);
        Assert.Equal(2, (int)(await Try(routes, project))["behind"]!);

        // Started again, it is a new copy of the newest commit on the same machine, its time to
        // start anew once it is up; the one it replaces ended.
        var again = await Asked(routes, project);
        Assert.NotEqual(first, (Guid)again["id"]!);
        Assert.Equal(Newer, (string)again["commit"]!);
        Assert.Equal("mac-mini", (string)again["machine"]!);
        Assert.Equal(CopyStates.Waiting, (string)again["state"]!);
        Assert.True(again["close_at"] is null);
        Assert.Contains(await Rows(routes), row => row.Id == first && row.State == CopyStates.Ended);
        Assert.True((await Try(routes, project))["behind"] is null);
    }

    [Fact]
    public async Task Starting_again_a_copy_in_a_borrowed_place_keeps_that_place()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, project, mini, 1);
        var slot = await SlotSupport.Slot(routes, project, mini);
        var first = await Asked(routes, project);
        Assert.True((bool)first["borrows"]!);
        await Sync(routes, key);
        Assert.False((bool)(await Read(routes))!["waits_for_place"]!);
        await CopyEndTests.Up(routes, (Guid)first["id"]!);

        // Started again: it borrows the same place, already free, so its worker is not wanted back
        // in between and the copy waits for nothing.
        await MoveBranch(routes, project, Newer);
        Stage(routes, Newer);
        var again = await Asked(routes, project);
        Assert.Equal(Newer, (string)again["commit"]!);
        Assert.True((bool)again["borrows"]!);
        Assert.False((bool)again["waits_for_place"]!);
        Assert.Equal([(mini, WorkerSlots.Try, 1)], await Wanted(routes, project));
        Assert.Contains(await Slots(routes, project), each => each.Id == slot && !each.Wanted);
    }

    [Fact]
    public async Task Starting_again_when_its_machine_went_offline_finds_another_place()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        var (mini, _) = await Machine(routes, Routes.User, "mac-mini", 8);
        var first = (Guid)(await Asked(routes, project))["id"]!;
        await CopyEndTests.Up(routes, first);

        // Its machine is no longer seen, another is online, and the branch moves on.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE machines SET last_seen_at = last_seen_at - interval '10 minutes' WHERE id = @mini", new { mini }, cancellationToken: Ct));
        }

        await Machine(routes, Routes.User, "studio", 32);
        await MoveBranch(routes, project, Newer);
        Stage(routes, Newer);

        // Started again, it does not wait on the machine that is gone: it is placed anew.
        var again = await Asked(routes, project);
        Assert.Equal(Newer, (string)again["commit"]!);
        Assert.Equal("studio", (string)again["machine"]!);
        Assert.Contains(await Rows(routes), row => row.Id == first && row.State == CopyStates.Ended);
    }

    /// <summary>The feature's branch, as its watch last recorded it, moved on to
    /// <paramref name="commit"/>, set as the superuser.</summary>
    private static async Task MoveBranch(Routes routes, Guid project, string commit)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        await admin.ExecuteAsync(new CommandDefinition(
            "UPDATE branch_watches SET last_commit = @commit WHERE project_id = @project AND feature_id IS NOT NULL",
            new { project, commit },
            cancellationToken: Ct));
    }

    /// <summary>The repository staged with a <c>.devflow/project.json</c> at <see cref="Head"/> and
    /// at <paramref name="commit"/>, so a copy of either can be asked for.</summary>
    private static void Stage(Routes routes, string commit)
    {
        var file = Encoding.UTF8.GetBytes(Jobs.Jobs.ProjectFile(start: "bash .devflow/start.sh", url: "http://localhost:5173"));
        routes.Fake.Replace(Routes.User, new FakeWorld(
        [
            new FakeInstallation(Reading.Reading.Installation, "Adamniels",
            [
                new FakeRepository(Reading.Reading.RepositoryId, "Adamniels", "Personal-platform", [], [], [],
                    [new FakeFile(".devflow/project.json", Head, file), new FakeFile(".devflow/project.json", commit, file)], []),
            ]),
        ]));
    }

    /// <summary>The project's minute, its read, with the code host not answering but for what a
    /// test staged: its copies are counted all the same, and its features are kept as they are.</summary>
    private static async Task Minute(Routes routes, Guid project)
    {
        routes.Fake.SetUnavailable(Routes.User, true);
        await routes.Reader.Read(project, Routes.User, Ct);
        routes.Fake.SetUnavailable(Routes.User, false);
    }

    /// <summary>What feature 10's page shows of trying it.</summary>
    private static async Task<JsonNode> Try(Routes routes, Guid project)
    {
        var response = await routes.App.Get($"/devflow/api/projects/{project}/features/10", Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (await Json(response))["try"]!;
    }
}