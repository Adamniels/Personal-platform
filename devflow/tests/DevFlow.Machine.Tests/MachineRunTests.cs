using System.Text.Json.Nodes;

using DevFlow.Tests.Reading;

using static DevFlow.Machine.Tests.Support;

using MachineRoutes = DevFlow.Tests.Machines.Machines;

namespace DevFlow.Machine.Tests;

/// <summary>
/// <c>devflow-machine run</c>: hello with what the machine is and what Docker does, then a sync
/// every 10 seconds reporting the containers of its own; Dev flow away is a wait that grows from 5
/// seconds to a minute, never an exit, and only the machine's removal ends it. See "The machine
/// program" in devflow/README.md.
/// </summary>
public sealed class MachineRunTests
{
    private const string Image = "platform-hosted/devflow-worker:2026.11.29";
    private const string NoDaemon = "Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?";
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan[] Waits = [.. new[] { 5, 10, 20, 40, 60, 60 }.Select(s => TimeSpan.FromSeconds(s))];
    private static readonly string[] Info = ["info", "--format", "{{json .}}"];
    private static readonly string[] Ps = ["ps", "--all", "--filter", "label=devflow.managed=true", "--format", "{{json .}}"];

    [Theory]
    [InlineData(UnixFileMode.OtherRead)]
    [InlineData(UnixFileMode.GroupRead)]
    [InlineData(UnixFileMode.GroupRead | UnixFileMode.OtherRead)]
    public async Task ItRefusesAKeyFileOthersCanRead(UnixFileMode more)
    {
        await using var routes = await Routes.Start();
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        await Enroll(routes, folder.State, docker, line);
        File.SetUnixFileMode(folder.MachineJson, UnixFileMode.UserRead | UnixFileMode.UserWrite | more);
        var mode = Convert.ToString((int)File.GetUnixFileMode(folder.MachineJson), 8);

        var exit = await Program(["run"], folder.State, docker, line, Writer(out _), Writer(out var error), Ct);

        Assert.Equal(2, exit);
        Assert.Contains(folder.MachineJson, error.ToString(), StringComparison.Ordinal);
        Assert.Contains($"mode {mode}", error.ToString(), StringComparison.Ordinal);
        // Nothing was sent with it.
        Assert.Single(line.Calls);
    }

    [Fact]
    public async Task ANotEnrolledMachineIsExit2()
    {
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(new HttpClientHandler());

        var exit = await Program(["run"], folder.State, docker, line, Writer(out _), Writer(out var error), Ct);

        Assert.Equal(2, exit);
        Assert.Contains("not enrolled", error.ToString(), StringComparison.Ordinal);
        Assert.Empty(line.Calls);
    }

    [Fact]
    public async Task ItSaysHelloThenSyncs()
    {
        await using var routes = await Routes.Start();
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var worker = Guid.CreateVersion7();
        var setup = Guid.CreateVersion7();
        docker.Running(EightGb).Containers(
            FakeDocker.Container("fodr-worker-1", "running", $"devflow/fodr:3",
                ("devflow.managed", "true"), ("devflow.slot", worker.ToString()), ("devflow.recipe_version", "3"), ("devflow.base_image", Image)),
            FakeDocker.Container("fodr-setup-1", "exited", Image,
                ("devflow.managed", "true"), ("devflow.slot", setup.ToString()), ("devflow.base_image", Image)),
            // The owner's own, which docker's filter would not list, and the program never reports.
            FakeDocker.Container("postgres", "running", "postgres:18", ("com.docker.compose.project", "infra")));
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Program(["run"], folder.State, docker, line, Writer(out var output), Writer(out var error), stop.Token, clock);

        // Hello and a sync at once, then a sync every 10 seconds.
        await clock.Pass(Every);
        Assert.Equal(Every, await clock.NextWait());
        var calls = line.Calls.Skip(1).ToList();
        Assert.Equal(["/devflow/api/machine/hello", "/devflow/api/machine/sync", "/devflow/api/machine/sync"], calls.Select(call => call.Path));
        Assert.All(calls, call => Assert.Equal("200", call.Answer));
        Assert.Equal(
            JsonNode.Parse($$"""{"name":"mac-mini","os":"macos","arch":"arm64","program_version":"2026.11.29","docker":"running","docker_memory_bytes":{{EightGb}}}"""),
            JsonNode.Parse(calls[0].Body),
            JsonNode.DeepEquals);
        var reported = JsonNode.Parse($$"""
            {"containers":[
              {"slot_id":"{{worker}}","state":"running","recipe_version":"3","base_image":"{{Image}}"},
              {"slot_id":"{{setup}}","state":"exited","recipe_version":null,"base_image":"{{Image}}"}
            ]}
            """);
        Assert.Equal(reported, JsonNode.Parse(calls[1].Body), JsonNode.DeepEquals);
        Assert.Equal(reported, JsonNode.Parse(calls[2].Body), JsonNode.DeepEquals);
        // Docker asked only these, and only for its own containers.
        Assert.Equal([Info, Ps, Info, Ps], docker.Calls);

        // The Machines tab shows it online, with what it said.
        var listed = Assert.Single(await MachineRoutes.List(routes))!;
        Assert.Equal(machine.ToString(), (string)listed["id"]!);
        Assert.True((bool)listed["online"]!);
        Assert.Equal(("2026.11.29", "running"), ((string)listed["program_version"]!, (string)listed["docker"]!));

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());
        Assert.Contains(machine.ToString(), output.ToString(), StringComparison.Ordinal);
        var key = (string)JsonNode.Parse(await File.ReadAllTextAsync(folder.MachineJson, Ct))!["key"]!;
        Assert.DoesNotContain(key[4..12], output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DevFlowAwayIsAWait()
    {
        await using var routes = await Routes.Start();
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var clock = new WatchedClock();
        line.Away = true;

        var run = Program(["run"], folder.State, docker, line, Writer(out var output), Writer(out var error), Ct, clock);

        // 5 seconds, doubling, to at most a minute, and on.
        foreach (var wait in Waits)
        {
            await clock.Pass(wait);
            Assert.False(run.IsCompleted);
        }

        // Back, it says hello and syncs, and waits its 10 seconds again.
        Assert.Equal(TimeSpan.FromSeconds(60), await clock.NextWait());
        line.Away = false;
        clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(Every, await clock.NextWait());
        Assert.Equal(
            ["/devflow/api/machine/hello", "/devflow/api/machine/sync"],
            line.Calls.Where(call => call.Answer == "200").Skip(1).Select(call => call.Path));
        Assert.Equal(Waits.Length + 1, line.Calls.Count(call => call.Answer == "refused"));
        Assert.Contains("could not be reached", output.ToString(), StringComparison.Ordinal);

        // Away in the middle, the wait starts again from 5 seconds, and it says hello again after.
        line.Away = true;
        clock.Advance(Every);
        Assert.Equal(TimeSpan.FromSeconds(5), await clock.NextWait());
        line.Away = false;
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(Every, await clock.NextWait());
        Assert.Equal(
            ["/devflow/api/machine/sync", "/devflow/api/machine/hello", "/devflow/api/machine/sync"],
            line.Calls.TakeLast(3).Select(call => call.Path));

        // Removed on the page, its key is refused, and it ends with 0 so it is not started again.
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status204NoContent, (await MachineRoutes.Remove(routes, machine)).Response.StatusCode);
        clock.Advance(Every);
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal("401", line.Calls[^1].Answer);
        Assert.Contains("This machine was removed from Dev flow", output.ToString() + error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DockerNotRunningIsReported()
    {
        await using var routes = await Routes.Start();
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        await Enroll(routes, folder.State, docker, line);
        docker.NotRunning(NoDaemon);
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Program(["run"], folder.State, docker, line, Writer(out var output), Writer(out _), stop.Token, clock);

        // Hello says why, with no memory, and it keeps syncing, reporting no container.
        await clock.Pass(Every);
        Assert.Equal(Every, await clock.NextWait());
        var calls = line.Calls.Skip(1).ToList();
        Assert.Equal(["/devflow/api/machine/hello", "/devflow/api/machine/sync", "/devflow/api/machine/sync"], calls.Select(call => call.Path));
        Assert.All(calls, call => Assert.Equal("200", call.Answer));
        var hello = JsonNode.Parse(calls[0].Body)!;
        Assert.Equal(NoDaemon, (string)hello["docker"]!);
        Assert.Null(hello["docker_memory_bytes"]);
        Assert.Equal("""{"containers":[]}""", JsonNode.Parse(calls[1].Body)!.ToJsonString());
        Assert.Equal(NoDaemon, (string)Assert.Single(await MachineRoutes.List(routes))!["docker"]!);
        Assert.Contains(NoDaemon, output.ToString(), StringComparison.Ordinal);

        // Docker started, the next sync says hello again first, so the tab shows it running.
        docker.Running(EightGb);
        clock.Advance(Every);
        Assert.Equal(Every, await clock.NextWait());
        Assert.Equal(["/devflow/api/machine/hello", "/devflow/api/machine/sync"], line.Calls.TakeLast(2).Select(call => call.Path));
        Assert.Equal(EightGb, (long)JsonNode.Parse(line.Calls[^2].Body)!["docker_memory_bytes"]!);
        Assert.Equal("running", (string)Assert.Single(await MachineRoutes.List(routes))!["docker"]!);

        await stop.CancelAsync();
        Assert.Equal(0, await run);
    }
}