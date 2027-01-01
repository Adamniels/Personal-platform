using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Copies;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Copies.Copying;

using SlotSupport = DevFlow.Tests.Machines.Slots;

namespace DevFlow.Tests.Copies;

/// <summary>
/// What a feature's page and Running now show of a copy of a feature, the card "Try it" and its
/// row: whether it can be tried and whether a worker will be held before it is asked for, the
/// copy with its login once asked, what it waits for, the copy of another feature that asking
/// closes, and the copy on Running now counted in no busy worker. See "A feature's page" and
/// "Running now" in devflow/README.md.
/// </summary>
public sealed class CopyPageTests
{
    [Fact]
    public async Task The_page_says_before_starting_whether_a_worker_will_be_held()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);

        // No machine at all: it can be tried, asking says why not, and nothing is held.
        var tried = await Try(routes, project);
        Assert.True((bool)tried["offered"]!);
        Assert.False((bool)tried["borrows"]!);
        Assert.True((bool)tried["first"]!);
        Assert.Null(tried["copy"]);
        Assert.Null(tried["other"]);

        // A machine with room beside the worker holds none.
        var (mini, key) = await Machine(routes, Routes.User, "mac-mini", 8);
        await Place(routes, Routes.User, project, mini, 1);
        Assert.False((bool)(await Try(routes, project))["borrows"]!);

        // With 4 GiB, 2 kept free and 2 placed, there is no room beside it: its place is borrowed.
        await Machines.Machines.SayHello(routes, $$"""{"name": "mac-mini", "os": "linux", "arch": "x64", "program_version": "2026.11.28", "docker": "running", "docker_memory_bytes": {{4 * GiB}}}""", Machines.Machines.Bearer(key));
        Assert.True((bool)(await Try(routes, project))["borrows"]!);
    }

    [Fact]
    public async Task A_feature_without_something_on_its_branch_or_merged_is_not_offered()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project, number: 10, head: Base);
        await Feature(routes, Routes.User, project, number: 11, state: "merged");
        await Feature(routes, Routes.User, project, number: 12, branch: false);

        Assert.False((bool)(await Try(routes, project, 10))["offered"]!);
        Assert.False((bool)(await Try(routes, project, 11))["offered"]!);
        Assert.False((bool)(await Try(routes, project, 12))["offered"]!);
    }

    [Fact]
    public async Task The_copy_shows_its_login_what_it_waits_for_and_the_other_copy()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        var file = new JsonObject
        {
            ["version"] = 1,
            ["check"] = "bash check.sh",
            ["start"] = "bash start.sh",
            ["url"] = "http://localhost:5173/",
            ["login"] = new JsonObject { ["user"] = "maja@example.com", ["password"] = "try-it-1" },
        }.ToJsonString();
        await Feature(routes, Routes.User, project, projectFile: file);
        await Feature(routes, Routes.User, project, number: 11, projectFile: file);
        var (mini, _) = await Machine(routes, Routes.User, "mac-mini", 4);
        await Place(routes, Routes.User, project, mini, 1);
        var slot = await SlotSupport.Slot(routes, project, mini);
        var run = (await Worker(routes, Routes.User, project, slot, "worker-1", busy: true))!.Value;
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            // The worker is busy with a fix of feature 11, which the copy waits for.
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE runs SET kind = 'feature_fix', feature_number = 11, recipe_version = NULL WHERE id = @run",
                new { run },
                cancellationToken: Ct));
        }

        await Asked(routes, project);
        var tried = await Try(routes, project);
        var copy = tried["copy"]!;
        Assert.Equal(CopyStates.Waiting, (string)copy["state"]!);
        Assert.True((bool)copy["waits_for_place"]!);
        Assert.Equal("maja@example.com", (string)copy["login"]!["user"]!);
        Assert.Equal("try-it-1", (string)copy["login"]!["password"]!);
        // The fake's world holds no such commit in git, so it has no title, and is asked for all
        // the same.
        Assert.Null(copy["commit_title"]);
        Assert.Equal("Feature 11", (string?)tried["waits_for"]);
        Assert.Null(tried["run"]);
        Assert.Empty(tried["log_tail"]!.AsArray());
        Assert.Null(tried["other"]);

        // From feature 11's page, the copy of feature 10 is the other one, which asking closes.
        var other = (await Try(routes, project, 11))["other"]!;
        Assert.Equal(10, (int)other["feature"]!);
        Assert.Equal("Feature 10", (string)other["feature_title"]!);
        Assert.Equal(CopyStates.Waiting, (string)other["state"]!);
        Assert.Null((await Try(routes, project, 11))["copy"]);

        // Closed, it is the page's closed copy, and no longer the other.
        Assert.Equal(StatusCodes.Status204NoContent, (await Close(routes)).Response.StatusCode);
        Assert.Equal(CopyStates.Ended, (string)(await Try(routes, project))["copy"]!["state"]!);
        Assert.Null((await Try(routes, project, 11))["other"]);
    }

    [Fact]
    public async Task Running_now_shows_the_copy_and_counts_it_in_no_busy_worker()
    {
        await using var routes = await Routes.Start();
        var project = await Project(routes, Routes.User);
        await Feature(routes, Routes.User, project);
        await Machine(routes, Routes.User, "studio", 16);
        Assert.Null((await Running(routes))["copy"]);

        var copy = await Asked(routes, project);
        var listed = await Running(routes);
        Assert.Equal(0, (int)listed["busy_workers"]!);
        Assert.Equal(10, (int)listed["copy"]!["feature"]!);
        Assert.Equal("Feature 10", (string)listed["copy"]!["feature_title"]!);
        Assert.Equal(CopyStates.Waiting, (string)listed["copy"]!["state"]!);
        Assert.Null(listed["copy"]!["address"]);

        Assert.Equal(CopyMoved.Moved, await Store(routes).Move(Routes.User, (Guid)copy["id"]!, CopyStates.Building, null, null, Ct));
        Assert.Equal(CopyMoved.Moved, await Store(routes).Move(Routes.User, (Guid)copy["id"]!, CopyStates.Starting, null, null, Ct));
        Assert.Equal(CopyMoved.Moved, await Store(routes).Move(Routes.User, (Guid)copy["id"]!, CopyStates.Up, "https://try.example.ts.net/app", null, Ct));
        listed = await Running(routes);
        Assert.Equal("https://try.example.ts.net/app", (string)listed["copy"]!["address"]!);
        Assert.Equal(0, (int)listed["busy_workers"]!);
        Assert.False((bool)(await Try(routes, project))["first"]!);

        // Closed, the row is gone.
        Assert.Equal(StatusCodes.Status204NoContent, (await Close(routes)).Response.StatusCode);
        Assert.Null((await Running(routes))["copy"]);
    }

    [Fact]
    public void A_failed_copys_log_is_cut_to_its_last_twenty_lines()
    {
        var entries = Enumerable.Range(1, 15).Select(at => $"line {(at * 2) - 1}\nline {at * 2}").Append("\n");
        var tail = CopyStore.Tail(entries);
        Assert.Equal(CopyStore.TailLines, tail.Count);
        Assert.Equal("line 11", tail[0]);
        Assert.Equal("line 30", tail[^1]);
        Assert.Equal(["only"], CopyStore.Tail(["only"]));
    }

    /// <summary>What feature <paramref name="number"/>'s page shows of trying it.</summary>
    private static async Task<JsonNode> Try(Routes routes, Guid project, int number = 10)
    {
        var response = await routes.App.Get($"/devflow/api/projects/{project}/features/{number}", Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (await Json(response))["try"]!;
    }

    /// <summary>Running now's list.</summary>
    private static async Task<JsonNode> Running(Routes routes)
    {
        var response = await routes.App.Get("/devflow/api/running", Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return await Json(response);
    }
}