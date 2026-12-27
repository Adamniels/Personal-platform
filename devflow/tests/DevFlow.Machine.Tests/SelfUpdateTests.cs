using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

using DevFlow.Machines;
using DevFlow.Tests.Reading;

using Microsoft.Extensions.DependencyInjection;

using static DevFlow.Machine.Tests.Support;

using MachineRoutes = DevFlow.Tests.Machines.Machines;
using Slots = DevFlow.Tests.Machines.Slots;

namespace DevFlow.Machine.Tests;

/// <summary>
/// The program updating itself: at each hello, at start and every hour, it compares Dev flow's
/// release with its own, and when they differ downloads its platform's program, checks its
/// SHA-256, signs it on macOS, renames it over its own file and exits 75, which the service
/// manager starts again. A failure keeps the running program and says why in the next hello. See
/// "Updating itself" under "The machine program" in devflow/README.md.
/// </summary>
public sealed class SelfUpdateTests
{
    private const string Release = "2026.11.30";
    private const string Image = "platform-hosted/devflow-worker:2026.11.30";
    private const string Download = "/devflow/machine/devflow-machine-osx-arm64";
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    /// <summary>The running program's file, as the install command left it.</summary>
    private static readonly byte[] Running = Encoding.UTF8.GetBytes("devflow-machine dev\n");

    /// <summary>The release's program, as Dev flow serves it.</summary>
    private static readonly byte[] Served = Encoding.UTF8.GetBytes("devflow-machine 2026.11.30\n");

    /// <summary>The release's program as the fake <c>codesign</c> leaves it, signed.</summary>
    private static readonly byte[] ServedSigned = [.. Served, .. Encoding.UTF8.GetBytes(FakeCodesign.Signed)];

    [Fact]
    public async Task ADifferentReleaseIsInstalledAndTheProgramExits()
    {
        await using var machine = await Installed.Start(Release);

        var exit = await machine.Run(Writer(out var output), Writer(out var error), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        // 75, EX_TEMPFAIL, which launchd's KeepAlive and systemd's Restart=on-failure start again.
        Assert.Equal(75, exit);
        Assert.Empty(error.ToString());
        // Hello, then the program for its platform, and nothing else: no sync, so nothing reconciled.
        Assert.Equal(
            [(Protocol.MachineApi.HelloPath, "200"), (Download, "200")],
            machine.Line.Calls.Skip(1).Select(call => (call.Path, call.Answer)));
        // Its file is now the release's, signed ad hoc after the check, and runnable by all.
        Assert.Equal(ServedSigned, await File.ReadAllBytesAsync(machine.Program, Ct));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute,
            File.GetUnixFileMode(machine.Program));
        var signed = Assert.Single(machine.Codesign.Calls);
        Assert.Equal(["--force", "--sign", "-"], signed[..^1]);
        // Signed under a temporary name in the state folder, which the rename took away.
        Assert.Equal(machine.Folder.State, Path.GetDirectoryName(signed[^1]));
        Assert.NotEqual(machine.Program, signed[^1]);
        Assert.Equal(["devflow-machine", "machine.json"], Directory.GetFiles(machine.Folder.State).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Contains($"Updated this program from dev to {Release}", output.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("dev")]
    [InlineData(Release)]
    public async Task TheSameReleaseDoesNothing(string release)
    {
        await using var machine = await Installed.Start(release);
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = machine.Run(Writer(out _), Writer(out var error), stop.Token, clock, Mini with { Version = release });

        await clock.Pass(Every);
        Assert.Equal(Every, await clock.NextWait());
        Assert.Equal(
            [Protocol.MachineApi.HelloPath, Protocol.MachineApi.SyncPath, Protocol.MachineApi.SyncPath],
            machine.Line.Calls.Skip(1).Select(call => call.Path));
        Assert.Null(JsonNode.Parse(machine.Line.Calls[1].Body)!["update_problem"]);
        Assert.Empty(machine.Codesign.Calls);
        Assert.Equal(Running, await File.ReadAllBytesAsync(machine.Program, Ct));

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData("sha256")]
    [InlineData("codesign")]
    [InlineData("away")]
    public async Task ABadDownloadKeepsTheRunningProgram(string failure)
    {
        await using var machine = await Installed.Start(Release);
        var expected = failure switch
        {
            // The file changed after Dev flow hashed it, as a download changed on the way would be.
            "sha256" => machine.Corrupt(),
            "codesign" => Fails(machine.Codesign, "the codesign_allocate helper tool cannot be found or used"),
            _ => Away(machine.Line),
        };
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = machine.Run(Writer(out var output), Writer(out var error), stop.Token, clock);

        // It keeps running, syncing as before, its file and folder as they were.
        Assert.Equal(Every, await clock.NextWait());
        Assert.False(run.IsCompleted);
        Assert.Equal(Running, await File.ReadAllBytesAsync(machine.Program, Ct));
        Assert.Equal(["devflow-machine", "machine.json"], Directory.GetFiles(machine.Folder.State).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(1, Downloads(machine));
        Assert.Equal(Protocol.MachineApi.SyncPath, machine.Line.Calls[^1].Path);

        // Its next turn says why in hello, which the Machines page shows, and does not try again.
        clock.Advance(Every);
        Assert.Equal(Every, await clock.NextWait());
        var hello = machine.Line.Calls.Last(call => call.Path == Protocol.MachineApi.HelloPath);
        var problem = (string)JsonNode.Parse(hello.Body)!["update_problem"]!;
        Assert.Contains(expected, problem, StringComparison.Ordinal);
        Assert.InRange(problem.Length, 1, 500);
        var listed = Assert.Single(await MachineRoutes.List(machine.Routes))!;
        Assert.Equal(problem, (string)listed["update_problem"]!);
        Assert.False((bool)listed["program_current"]!);
        Assert.Contains(expected, output.ToString(), StringComparison.Ordinal);
        Assert.Equal(1, Downloads(machine));

        // Turns within the hour try nothing.
        clock.Advance(Every);
        Assert.Equal(Every, await clock.NextWait());
        Assert.Equal(1, Downloads(machine));

        // An hour later, hello is said again, and it tries again.
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(Every, await clock.NextWait());
        Assert.Equal(2, Downloads(machine));
        Assert.Equal(Running, await File.ReadAllBytesAsync(machine.Program, Ct));

        // A new release, seen at the hello after Dev flow was away for it, is tried at once.
        machine.Line.Away = true;
        clock.Advance(Every);
        Assert.Equal(TimeSpan.FromSeconds(5), await clock.NextWait());
        machine.Line.Away = false;
        machine.Line.Release = "2026.12.01";
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(Every, await clock.NextWait());
        Assert.Equal(3, Downloads(machine));
        Assert.Equal(Running, await File.ReadAllBytesAsync(machine.Program, Ct));

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());

        static string Fails(FakeCodesign codesign, string why)
        {
            codesign.Fails(why);
            return why;
        }

        static string Away(DevFlowLine line)
        {
            line.AwayFor = Download;
            return "could not be reached";
        }
    }

    [Fact]
    public async Task ItChecksAtEveryHelloAndEveryHour()
    {
        await using var machine = await Installed.Start("dev");
        var clock = new WatchedClock();

        var run = machine.Run(Writer(out _), Writer(out var error), Ct, clock);

        // Hello at start, compared: the same.
        await clock.Pass(Every);
        Assert.Equal(Every, await clock.NextWait());
        Assert.Equal(1, Hellos(machine));

        // Dev flow released meanwhile: a turn says no hello, so it is not seen yet.
        machine.Line.Release = Release;
        for (var turn = 0; turn < 3; turn++)
        {
            clock.Advance(Every);
            Assert.Equal(Every, await clock.NextWait());
        }

        Assert.Equal(1, Hellos(machine));
        Assert.Equal(0, Downloads(machine));

        // An hour after its hello, hello is said again, and the new release installed.
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(75, await run.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(2, Hellos(machine));
        Assert.Equal(1, Downloads(machine));
        Assert.Equal(ServedSigned, await File.ReadAllBytesAsync(machine.Program, Ct));
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task WorkersAreLeftRunning()
    {
        await using var machine = await Installed.Start("dev", image: Image);
        // A setup worker running as its slot wants it.
        var project = await machine.Routes.Project(Routes.User, repository: 9001, name: "Fodr");
        await Slots.Place(machine.Routes, Routes.User, project, machine.Id, 1);
        var setup = await Slots.Slot(machine.Routes, project, machine.Id, 1, "setup");
        machine.Docker.HasImage(Image).Containers(FakeDocker.Container("devflow-fodr-setup", "running", Image,
            ("devflow.managed", "true"), ("devflow.slot", setup.ToString()), ("devflow.recipe_version", "none"), ("devflow.base_image", Image), ("devflow.memory_gb", "2")));
        var clock = new WatchedClock();

        var run = machine.Run(Writer(out var output), Writer(out var error), Ct, clock);
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => output.ToString().Contains("fodr's setup slot: running.", StringComparison.Ordinal));

        // Released, it updates at its next hello, and exits.
        machine.Line.Release = Release;
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(75, await run.WaitAsync(TimeSpan.FromSeconds(10), Ct));

        // Docker was never asked to start, stop or remove anything.
        Assert.DoesNotContain(machine.Docker.Calls, call => call[0] is "run" or "rm" or "stop" or "kill" or "build" || call is ["container", "rm" or "stop" or "kill", ..]);
        Assert.Empty(error.ToString());
    }

    private static int Downloads(Installed machine) => machine.Line.Calls.Count(call => call.Path == Download);

    private static int Hellos(Installed machine) => machine.Line.Calls.Count(call => call.Path == Protocol.MachineApi.HelloPath);

    /// <summary>
    /// A machine with the program installed as the install command leaves it, at
    /// <c>devflow-machine</c> in its state folder, enrolled with a Dev flow of
    /// <paramref name="release"/> that serves <see cref="Served"/> as the macOS program.
    /// </summary>
    private sealed class Installed : IAsyncDisposable
    {
        private readonly DirectoryInfo _app;

        private Installed(DirectoryInfo app, Routes routes, TempFolder folder, FakeDocker docker, DevFlowLine line, FakeCodesign codesign)
        {
            _app = app;
            Routes = routes;
            Folder = folder;
            Docker = docker;
            Line = line;
            Codesign = codesign;
        }

        public Routes Routes { get; }

        public TempFolder Folder { get; }

        public FakeDocker Docker { get; }

        public DevFlowLine Line { get; }

        public FakeCodesign Codesign { get; }

        public Guid Id { get; private set; }

        public string Program => Path.Combine(Folder.State, "devflow-machine");

        public static async Task<Installed> Start(string release, string image = "platform-hosted/devflow-worker:dev")
        {
            var app = Directory.CreateTempSubdirectory("devflow-downloads-");
            var served = Path.Combine(app.FullName, MachineDownloads.FolderName);
            Directory.CreateDirectory(served);
            await File.WriteAllBytesAsync(Path.Combine(served, "devflow-machine-osx-arm64"), Served, Ct);
            var routes = await Routes.Start(
                builder => builder.Services.AddSingleton(MachineDownloads.Load(app.FullName)),
                MachineRoutes.Settings(("DEVFLOW_RELEASE", release), ("DEVFLOW_WORKER_IMAGE", image)));
            var machine = new Installed(app, routes, Support.Folder(), new FakeDocker(), new DevFlowLine(routes.App.Server.CreateHandler()), new FakeCodesign());
            machine.Id = await Enroll(routes, machine.Folder.State, machine.Docker, machine.Line);
            await File.WriteAllBytesAsync(machine.Program, Running, Ct);
            File.SetUnixFileMode(machine.Program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return machine;
        }

        /// <summary><c>devflow-machine run</c>, from its installed file.</summary>
        public Task<int> Run(TextWriter output, TextWriter error, CancellationToken stopping, TimeProvider? time = null, ThisMachine? on = null) =>
            Program(["run"], Folder.State, Docker, Line, output, error, stopping, time, on, Program, Codesign);

        /// <summary>Changes the served file after Dev flow hashed it. Answers what the program says
        /// of it.</summary>
        public string Corrupt()
        {
            File.WriteAllBytes(Path.Combine(_app.FullName, MachineDownloads.FolderName, "devflow-machine-osx-arm64"), RandomNumberGenerator.GetBytes(Served.Length));
            return $"not the {Convert.ToHexStringLower(SHA256.HashData(Served))}";
        }

        public async ValueTask DisposeAsync()
        {
            Line.Dispose();
            Codesign.Dispose();
            Docker.Dispose();
            Folder.Dispose();
            await Routes.DisposeAsync();
            _app.Delete(recursive: true);
        }
    }
}