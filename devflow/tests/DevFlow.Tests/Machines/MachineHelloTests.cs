using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Machines;

/// <summary>
/// A machine's <c>hello</c>: what the machine program reports of itself, recorded with when it was
/// seen, answered with Dev flow's release, which a later slice's program updates itself to. See
/// "Machines" in devflow/README.md.
/// </summary>
public sealed class MachineHelloTests
{
    [Fact]
    public async Task HelloRecordsTheMachine()
    {
        await using var routes = await Routes.Start(settings: Machines.Settings(("DEVFLOW_RELEASE", "4f2a9c1b7e30")));
        var (machine, key) = await Machines.Enrolled(routes, "mac-mini");
        var enrolled = Assert.Single(await Machines.Rows(routes));
        routes.Time.Advance(TimeSpan.FromSeconds(30));

        var response = await Machines.SayHello(routes, Machines.Hello("build-box", "linux", "x64", "4f2a9c1b7e30", "Cannot connect to the Docker daemon"), Machines.Bearer(key));

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal("""{"release":"4f2a9c1b7e30"}""", (await Machines.Json(response)).ToJsonString());
        // Everything it reported, and now as when it was seen, keeping when it first was.
        var row = Assert.Single(await Machines.Rows(routes));
        Assert.Equal(
            new Machines.MachineRow(machine, Machines.User, "build-box", "linux", "x64", "4f2a9c1b7e30", "Cannot connect to the Docker daemon", enrolled.FirstSeenAt, row.LastSeenAt),
            row);
        Assert.Equal(routes.Time.GetUtcNow().UtcDateTime, row.LastSeenAt, TimeSpan.FromMilliseconds(1));

        // Docker running, on the other OS and architecture.
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, Machines.Hello("mac-mini", "macos", "arm64", "4f2a9c1b7e30", "running"), Machines.Bearer(key))).Response.StatusCode);
        var mac = Assert.Single(await Machines.Rows(routes));
        Assert.Equal(("macos", "arm64", "running"), (mac.Os, mac.Arch, mac.Docker));
    }

    [Fact]
    public async Task MemoryIsReportedAndShown()
    {
        const long eightGb = 8L * 1024 * 1024 * 1024;
        await using var routes = await Routes.Start();
        var user = Machines.User;
        var fodr = await routes.Project(user, repository: 9001, name: "Fodr");
        var platform = await routes.Project(user, repository: 9002, name: "Personal-platform");
        await DevFlow.Workers.WorkerStore.RecipeRead(routes.Door, user, fodr, Placements.Placements.Recipe, Ct);
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE project_settings SET worker_memory_gb = 3 WHERE project_id = @fodr", new { fodr }, cancellationToken: Ct));
        }

        var (mini, miniKey) = await Slots.Machine(routes, user, "mac-mini");
        routes.Time.Advance(TimeSpan.FromSeconds(1));
        var (box, boxKey) = await Slots.Machine(routes, user, "build-box");
        // Fodr has a recipe: two workers of 3 GB on the Mac mini, then down to one, so its second
        // slot is kept but not wanted and counts for nothing. Personal-platform has none, so its
        // setup slot, of the default 2 GB, is wanted on its first placed machine, the Mac mini.
        await Slots.Place(routes, user, fodr, mini, 2);
        await Slots.Place(routes, user, platform, mini, 1);
        await Slots.Place(routes, user, fodr, mini, 1);
        await Slots.Place(routes, user, fodr, box, 3);
        await Slots.Place(routes, user, platform, box, 1);

        var hello = JsonNode.Parse(Machines.Hello())!.AsObject();
        hello["docker_memory_bytes"] = eightGb;
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, hello.ToJsonString(), Machines.Bearer(miniKey))).Response.StatusCode);
        // Docker not running: no memory, which hello may leave out.
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, Machines.Hello(docker: "Cannot connect to the Docker daemon"), Machines.Bearer(boxKey))).Response.StatusCode);

        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            Assert.Equal(
                [(mini, (long?)eightGb), (box, null)],
                (await admin.QueryAsync<(Guid, long?)>(new CommandDefinition(
                    "SELECT id, docker_memory_bytes FROM machines ORDER BY first_seen_at, id", cancellationToken: Ct))).ToList());
        }

        var listed = await Machines.List(routes);
        Assert.Equal([mini.ToString(), box.ToString()], listed.Select(machine => (string)machine!["id"]!));
        Assert.Equal(eightGb, (long)listed[0]!["docker_memory_bytes"]!);
        Assert.Equal(3 + 2, (int)listed[0]!["memory_placed_gb"]!);
        Assert.Null(listed[1]!["docker_memory_bytes"]);
        Assert.Equal(3 * 3, (int)listed[1]!["memory_placed_gb"]!);

        // Said again without it, the memory is forgotten, as Docker stopped.
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, Machines.Hello(docker: "Cannot connect to the Docker daemon"), Machines.Bearer(miniKey))).Response.StatusCode);
        Assert.Null((await Machines.List(routes))[0]!["docker_memory_bytes"]);

        // Memory that is not more than zero is refused, naming it.
        foreach (var bad in new long[] { 0, -1 })
        {
            hello["docker_memory_bytes"] = bad;
            var refused = await Machines.SayHello(routes, hello.ToJsonString(), Machines.Bearer(miniKey));
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Response.StatusCode);
            Assert.Equal(["docker_memory_bytes"], (await Machines.Json(refused))["errors"]!.AsObject().Select(pair => pair.Key));
        }
    }

    private static CancellationToken Ct => Machines.Ct;

    [Fact]
    public async Task AnUpdateProblemIsShown()
    {
        const string Problem = "Signing the program for 2026.11.30 failed: codesign exited 1 (the codesign_allocate helper tool cannot be found or used).";
        await using var routes = await Routes.Start(settings: Machines.Settings(("DEVFLOW_RELEASE", "2026.11.30")));
        var (old, oldKey) = await Machines.Enrolled(routes, "mac-mini");
        routes.Time.Advance(TimeSpan.FromSeconds(1));
        var (current, currentKey) = await Machines.Enrolled(routes, "build-box");

        // One on an older version that could not update, one on Dev flow's release.
        var failed = JsonNode.Parse(Machines.Hello("mac-mini", programVersion: "2026.11.29"))!.AsObject();
        failed["update_problem"] = Problem;
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, failed.ToJsonString(), Machines.Bearer(oldKey))).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, Machines.Hello("build-box", "linux", "x64", "2026.11.30"), Machines.Bearer(currentKey))).Response.StatusCode);

        // Stored, and answered with whether each runs Dev flow's release.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            Assert.Equal(
                [(old, Problem), (current, null)],
                (await admin.QueryAsync<(Guid, string?)>(new CommandDefinition(
                    "SELECT id, update_problem FROM machines ORDER BY first_seen_at, id", cancellationToken: Ct))).ToList());
        }

        var listed = await Machines.List(routes);
        Assert.Equal(("2026.11.29", false, Problem), ((string)listed[0]!["program_version"]!, (bool)listed[0]!["program_current"]!, (string)listed[0]!["update_problem"]!));
        Assert.Equal(("2026.11.30", true), ((string)listed[1]!["program_version"]!, (bool)listed[1]!["program_current"]!));
        Assert.Null(listed[1]!["update_problem"]);

        // A machine before its first hello runs no version, so it is neither. Enrolled a second
        // later, so it lists last rather than by its id.
        routes.Time.Advance(TimeSpan.FromSeconds(1));
        await Machines.Enrolled(routes, "new-box");
        Assert.Null((await Machines.List(routes))[2]!["program_current"]);

        // A hello without it clears it.
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, Machines.Hello("mac-mini", programVersion: "2026.11.29"), Machines.Bearer(oldKey))).Response.StatusCode);
        Assert.Null((await Machines.List(routes))[0]!["update_problem"]);

        // One that is empty, only spaces or longer than 500 characters is refused, naming it.
        foreach (var bad in new[] { "", "  ", new string('p', 501) })
        {
            failed["update_problem"] = bad;
            var refused = await Machines.SayHello(routes, failed.ToJsonString(), Machines.Bearer(oldKey));
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Response.StatusCode);
            Assert.Equal(["update_problem"], (await Machines.Json(refused))["errors"]!.AsObject().Select(pair => pair.Key));
        }

        // At the limit it is taken.
        failed["update_problem"] = new string('p', 500);
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, failed.ToJsonString(), Machines.Bearer(oldKey))).Response.StatusCode);
    }

    [Fact]
    public async Task TheReleaseIsDevUnlessSet()
    {
        await using var routes = await Routes.Start();
        var (_, key) = await Machines.Enrolled(routes);

        var response = await Machines.SayHello(routes, key);

        Assert.Equal("""{"release":"dev"}""", (await Machines.Json(response)).ToJsonString());
    }

    [Fact]
    public async Task AMissingOrTooLongFieldIs422NamingIt()
    {
        await using var routes = await Routes.Start();
        var (_, key) = await Machines.Enrolled(routes);
        var before = Assert.Single(await Machines.Rows(routes));

        static string Without(string field)
        {
            var hello = JsonNode.Parse(Machines.Hello())!.AsObject();
            hello.Remove(field);
            return hello.ToJsonString();
        }

        foreach (var (json, field) in new[]
        {
            (Without("name"), "name"),
            (Without("os"), "os"),
            (Without("arch"), "arch"),
            (Without("program_version"), "program_version"),
            (Without("docker"), "docker"),
            (Machines.Hello(name: new string('n', 256)), "name"),
            (Machines.Hello(name: " "), "name"),
            (Machines.Hello(os: "windows"), "os"),
            (Machines.Hello(arch: "amd64"), "arch"),
            (Machines.Hello(programVersion: ""), "program_version"),
            (Machines.Hello(programVersion: new string('1', 256)), "program_version"),
            (Machines.Hello(docker: ""), "docker"),
            (Machines.Hello(docker: new string('d', 256)), "docker"),
        })
        {
            var refused = await Machines.SayHello(routes, json, Machines.Bearer(key));
            Assert.True(refused.Response.StatusCode == StatusCodes.Status422UnprocessableEntity, json);
            var problem = await Machines.Json(refused);
            Assert.Equal([field], problem["errors"]!.AsObject().Select(pair => pair.Key));
        }

        // At the limit it is taken, and nothing refused changed the machine.
        Assert.Equal(before, Assert.Single(await Machines.Rows(routes)));
        var limit = Machines.Hello(name: new string('n', 255), programVersion: new string('1', 255), docker: new string('d', 255));
        Assert.Equal(StatusCodes.Status200OK, (await Machines.SayHello(routes, limit, Machines.Bearer(key))).Response.StatusCode);
    }
}