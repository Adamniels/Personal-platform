using System.Text;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Tests.Reading;
using DevFlow.Trials;

using Microsoft.Extensions.DependencyInjection;

using static DevFlow.Machine.Tests.Support;

using MachineRoutes = DevFlow.Tests.Machines.Machines;
using Slots = DevFlow.Tests.Machines.Slots;
using WorkerRoutes = DevFlow.Tests.Workers.Workers;

namespace DevFlow.Machine.Tests;

/// <summary>
/// A trial on the machine: the program builds the trial's image from the recipe at its commit,
/// starts its worker with a key of its slot's own, and removes the container and the image once
/// the trial's one job has ended. See "Trying a recipe" in devflow/README.md.
/// </summary>
public sealed class TrialTests
{
    private const string Image = "platform-hosted/devflow-worker:2026.11.29";
    private const string Commit = "1234567890abcdef1234567890abcdef12345678";
    private const string Tag = "devflow/personal-platform:trial-1234567890ab";
    private const string Other = "abcdefabcdefabcdefabcdefabcdefabcdefabcd";
    private const string OtherTag = "devflow/personal-platform:trial-abcdefabcdef";
    private const string Name = "devflow-personal-platform-trial";
    private const string MainRecipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN echo main\n";
    private const string TrialRecipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get install -y python3\n";
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(10);
    private static readonly Guid TrialWorker = Guid.Parse("0190a8f0-0000-7000-8000-00000000f7a1");

    [Fact]
    public async Task TheMachineBuildsATrialAndRemovesIt()
    {
        await using var routes = await Routes.Start(settings: MachineRoutes.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var project = await routes.Project(Routes.User);
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User,
            (".devflow/Dockerfile", "main", Encoding.UTF8.GetBytes(MainRecipe)),
            (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(TrialRecipe)),
            (".devflow/project.json", Commit, """{"version": 1, "check": "make check", "start": "", "url": ""}"""u8.ToArray()));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await routes.Read(project, Routes.User));
        await Slots.Place(routes, Routes.User, project, machine, 1);
        docker.HasImage(Image);
        var trial = await routes.App.Services.GetRequiredService<TrialStore>().Ask(Routes.User, project, Commit, Ct)
            ?? throw new InvalidOperationException("the trial was not asked");
        var slot = await Slots.Slot(routes, project, machine, 1, "trial");
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Program(["run"], folder.State, docker, line, Writer(out var output), Writer(out var error), stop.Token, clock);

        // After its first sync it builds the trial's image from the recipe at the commit, never the
        // default branch's, as a worker's is built, and starts its worker with a key of its own.
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => docker.RunKeys.Any(started => started.Name == Name));
        // The project's own worker is built right after it, so only the trial's tag is asked for.
        var built = Assert.Single(docker.Calls, call => call[0] == "build" && call.Contains(Tag));
        Assert.Equal(["build", "--build-arg", $"DEVFLOW_BASE={Image}", "--build-arg", $"DEVFLOW_RECIPE_VERSION={Commit}", "-t", Tag, "-"], built);
        Assert.Equal(TrialRecipe, Encoding.UTF8.GetString(docker.BuildBytes(Tag)));
        var started = Assert.Single(docker.Calls, call => call[0] == "run" && call.Contains(Name));
        Assert.Equal(Tag, started[^1]);
        Assert.Contains($"devflow.slot={slot}", started);
        Assert.Contains($"devflow.recipe_version={Commit}", started);
        Assert.Contains($"devflow.trial_image={Tag}", started);
        Assert.Contains("--memory", started);
        var key = Assert.Single(docker.RunKeys, each => each.Name == Name).Key;
        Assert.Equal("building", await TrialState(routes, trial));

        // Its worker takes its one check and passes it.
        var hello = new JsonObject { ["worker_id"] = TrialWorker, ["name"] = Name, ["recipe_version"] = Commit, ["base_image"] = Image };
        Assert.Equal(204, (await WorkerRoutes.AsWorker(routes.App, WorkerRoutes.HelloPath, hello.ToJsonString(), null, WorkerRoutes.Bearer(key))).Response.StatusCode);
        var asked = await WorkerRoutes.AskForWork(routes, key, TrialWorker);
        Assert.Equal(200, asked.Response.StatusCode);
        var job = await WorkerRoutes.Json(asked);
        Assert.Equal(Commit, (string)job["to_check"]!["commit"]!);
        var result = new JsonObject
        {
            ["worker_id"] = TrialWorker,
            ["outcome"] = "succeeded",
            ["report"] = null,
            ["failure"] = null,
            ["check"] = new JsonObject { ["exit_code"] = 0, ["output"] = "ok" },
            ["branch"] = "main",
            ["head_commit"] = null,
            ["auth_method"] = null,
            ["usage"] = new JsonObject(),
            ["duration_ms"] = 1000,
            ["stderr"] = "",
        };
        var sent = await WorkerRoutes.AsWorker(routes.App, Protocol.WorkerApi.ResultPath((Guid)job["job_id"]!), result.ToJsonString(), null, WorkerRoutes.Bearer(key));
        Assert.Equal(204, sent.Response.StatusCode);
        Assert.Equal("passed", await TrialState(routes, trial));

        // Docker lists it running; the next sync finds its slot not wanted and no run held, so the
        // program removes the container, and then its image.
        docker.Containers(FakeDocker.Container(Name, "running", Tag,
            ("devflow.managed", "true"), ("devflow.slot", slot.ToString()), ("devflow.recipe_version", Commit),
            ("devflow.base_image", Image), ("devflow.memory_gb", "2"), ("devflow.trial_image", Tag)));
        clock.Advance(Every);
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => docker.Calls.Any(call => call is ["image", "rm", ..] && call[^1] == Tag));
        var calls = docker.Calls.ToList();
        var removed = calls.FindIndex(call => call is ["rm", "-f", ..] && call[^1] == Name);
        Assert.True(removed >= 0, "the trial's container was not removed");
        Assert.True(removed < calls.FindIndex(call => call is ["image", "rm", ..] && call[^1] == Tag), "the image went before its container");
        // Never forced, so Docker refuses an image a container still uses.
        Assert.DoesNotContain(calls, call => call is ["image", "rm", ..] && call.Contains("--force"));

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());
        Assert.Contains($"Removed {Name}", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(key[4..12], output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATrialWhoseImageFailsToBuildIsReported()
    {
        await using var routes = await Routes.Start(settings: MachineRoutes.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var project = await routes.Project(Routes.User);
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User, (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(TrialRecipe)));
        await Slots.Place(routes, Routes.User, project, machine, 1);
        docker.HasImage(Image);
        // Far more lines than a slot's problem holds: the trial keeps its last 200.
        docker.Fails("build", string.Join('\n', Enumerable.Range(1, 260).Select(n => $"#{n} step {n}")) + "\nERROR: failed to solve: process did not complete successfully");
        var trial = await routes.App.Services.GetRequiredService<TrialStore>().Ask(Routes.User, project, Commit, Ct)
            ?? throw new InvalidOperationException("the trial was not asked");
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Program(["run"], folder.State, docker, line, Writer(out _), Writer(out var error), stop.Token, clock);

        // The build fails, so no worker starts, and the trial ends failed with the build's lines.
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => line.Calls.Any(call => call.Path == Protocol.MachineApi.TrialBuildFailedPath(trial) && call.Answer == "204"));
        Assert.DoesNotContain(docker.Calls, call => call[0] == "run" && call.Contains(Name));
        Assert.Equal("failed", await TrialState(routes, trial));
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            var kept = await admin.QuerySingleAsync<string>(new CommandDefinition(
                "SELECT output FROM recipe_trials WHERE id = @trial", new { trial }, cancellationToken: Ct));
            var lines = kept.Split('\n');
            Assert.Equal(200, lines.Length);
            Assert.Equal("ERROR: failed to solve: process did not complete successfully", lines[^1]);
            Assert.Equal("#62 step 62", lines[0]);
        }

        // A trial waiting behind it is built at the next sync, not held back for the minute a
        // failed start of the same trial waits before it is tried again.
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User, (".devflow/Dockerfile", Other, Encoding.UTF8.GetBytes(TrialRecipe)));
        var next = await routes.App.Services.GetRequiredService<TrialStore>().Ask(Routes.User, project, Other, Ct)
            ?? throw new InvalidOperationException("the next trial was not asked");
        docker.Succeeds("build");
        clock.Advance(Every);
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => docker.Calls.Any(call => call[0] == "build" && call.Contains(OtherTag)));
        Assert.Equal("building", await TrialState(routes, next));

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task ATrialWhoseWorkerFailsToStartIsTriedAgainNotFailed()
    {
        await using var routes = await Routes.Start(settings: MachineRoutes.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var project = await routes.Project(Routes.User);
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User, (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(TrialRecipe)));
        await Slots.Place(routes, Routes.User, project, machine, 1);
        docker.HasImage(Image);
        // The image builds, and then Docker fails to start its container: the machine's problem,
        // which says nothing of the recipe.
        docker.Fails("run", "docker: Error response from daemon: failed to create task for container: no space left on device");
        var trial = await routes.App.Services.GetRequiredService<TrialStore>().Ask(Routes.User, project, Commit, Ct)
            ?? throw new InvalidOperationException("the trial was not asked");
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Program(["run"], folder.State, docker, line, Writer(out var output), Writer(out var error), stop.Token, clock);

        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => output.ToString().Contains($"The worker of trial {trial} did not start", StringComparison.Ordinal)
            || line.Calls.Any(call => call.Path == Protocol.MachineApi.TrialBuildFailedPath(trial)));
        Assert.DoesNotContain(line.Calls, call => call.Path == Protocol.MachineApi.TrialBuildFailedPath(trial));
        Assert.Equal("building", await TrialState(routes, trial));
        // The image built for it alone goes, so a trial that never starts leaves none behind.
        await Eventually(() => docker.Calls.Any(call => call is ["image", "rm", ..] && call[^1] == Tag));

        // Tried again once the minute a failed start waits has passed, and started. The fake keeps
        // the key of every run, the one that failed included.
        Assert.Single(docker.RunKeys, started => started.Name == Name);
        docker.Succeeds("run");
        clock.Advance(Every);
        Assert.Equal(Every, await clock.NextWait());
        Assert.Single(docker.RunKeys, started => started.Name == Name);
        clock.Advance(Reconciler.RetryFailedAfter);
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => docker.RunKeys.Count(started => started.Name == Name) == 2);
        Assert.Equal(2, docker.Calls.Count(call => call[0] == "build"));
        Assert.DoesNotContain(line.Calls, call => call.Path == Protocol.MachineApi.TrialBuildFailedPath(trial));
        Assert.Equal("building", await TrialState(routes, trial));

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public async Task ATrialBehindAnotherSlotsContainerIsNotFailed()
    {
        await using var routes = await Routes.Start(settings: MachineRoutes.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var project = await routes.Project(Routes.User);
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User, (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(TrialRecipe)));
        await Slots.Place(routes, Routes.User, project, machine, 1);
        docker.HasImage(Image);
        // A project of the same name's trial worker on this machine holds the name.
        docker.Named(Name, ("devflow.managed", "true"), ("devflow.slot", Guid.NewGuid().ToString()));
        var trial = await routes.App.Services.GetRequiredService<TrialStore>().Ask(Routes.User, project, Commit, Ct)
            ?? throw new InvalidOperationException("the trial was not asked");
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Program(["run"], folder.State, docker, line, Writer(out var output), Writer(out var error), stop.Token, clock);

        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => output.ToString().Contains($"The worker of trial {trial} did not start", StringComparison.Ordinal)
            || line.Calls.Any(call => call.Path == Protocol.MachineApi.TrialBuildFailedPath(trial)));
        Assert.DoesNotContain(line.Calls, call => call.Path == Protocol.MachineApi.TrialBuildFailedPath(trial));
        Assert.Equal("building", await TrialState(routes, trial));
        // Nothing is built for a worker that cannot start.
        Assert.DoesNotContain(docker.Calls, call => call[0] == "build");

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());
    }

    private static async Task<string> TrialState(Routes routes, Guid trial)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<string>(new CommandDefinition(
            "SELECT state FROM recipe_trials WHERE id = @trial", new { trial }, cancellationToken: Ct));
    }
}