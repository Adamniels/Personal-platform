using System.Text;

using Dapper;

using DevFlow.Copies;
using DevFlow.Tests.Reading;

using Microsoft.Extensions.DependencyInjection;

using static DevFlow.Machine.Tests.Support;

using MachineRoutes = DevFlow.Tests.Machines.Machines;
using Slots = DevFlow.Tests.Machines.Slots;

// The tests below are named as the cards that asked for them name them, #725 and #728, rather
// than in Dev flow's own PascalCase, so each card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Machine.Tests;

/// <summary>
/// A copy of a feature on the machine: the program builds the copy's worker from the recipe at its
/// commit, as a trial's, starts it with the project's build cache for copies, a volume of its own
/// that no worker building cards is given, and once the copy is closed removes the container and its
/// image and keeps the volume for the next copy. See "Trying a feature" in devflow/README.md.
/// </summary>
public sealed class CopyTests
{
    private const string Image = "platform-hosted/devflow-worker:2026.11.29";
    private const string Commit = "1234567890abcdef1234567890abcdef12345678";
    private const string Tag = "devflow/personal-platform:try-1234567890ab";
    private const string Name = "devflow-personal-platform-try";
    private const string Volume = "devflow-personal-platform-try-cache:/home/agent/.cache/devflow";
    private const string MainRecipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN echo main\n";
    private const string CopyRecipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN echo the feature\n";
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task A_copy_keeps_its_build_cache_for_the_next_copy()
    {
        await using var routes = await Routes.Start(settings: MachineRoutes.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var project = await routes.Project(Routes.User);
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User,
            (".devflow/Dockerfile", "main", Encoding.UTF8.GetBytes(MainRecipe)),
            (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(CopyRecipe)),
            (".devflow/project.json", Commit, """{"version": 1, "check": "make check", "start": "make run", "url": "http://localhost:8000"}"""u8.ToArray()));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await routes.Read(project, Routes.User));
        await Slots.Place(routes, Routes.User, project, machine, 1);
        docker.HasImage(Image);
        var copy = await Ask(routes, project, machine);
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Program(["run"], folder.State, docker, line, Writer(out var output), Writer(out var error), stop.Token, clock);

        // After its first sync it builds the copy's image from the recipe at its commit and starts
        // its worker with the project's cache for copies; the copy is building.
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => docker.RunKeys.Any(started => started.Name == Name));
        var built = Assert.Single(docker.Calls, call => call[0] == "build" && call.Contains(Tag));
        Assert.Equal(["build", "--build-arg", $"DEVFLOW_BASE={Image}", "--build-arg", $"DEVFLOW_RECIPE_VERSION={Commit}", "-t", Tag, "-"], built);
        Assert.Equal(CopyRecipe, Encoding.UTF8.GetString(docker.BuildBytes(Tag)));
        var started = Assert.Single(docker.Calls, call => call[0] == "run" && call.Contains(Name));
        Assert.Equal(Tag, started[^1]);
        Assert.Equal(Volume, started[started.IndexOf("--volume") + 1]);
        Assert.Contains($"devflow.trial_image={Tag}", started);
        Assert.DoesNotContain(started, argument => argument.StartsWith("-p", StringComparison.Ordinal) || argument == "--publish");
        Assert.Equal(CopyStates.Building, (await routes.App.Services.GetRequiredService<CopyStore>().Read(Routes.User, Ct))!.State);

        // A worker that builds cards is never given it: code nobody has approved writes to it.
        await Eventually(() => docker.Calls.Any(call => call[0] == "run" && call.Contains("devflow-personal-platform-1")));
        Assert.DoesNotContain(docker.Calls.Where(call => call[0] == "run" && !call.Contains(Name)), call => call.Contains("--volume"));

        // Closed, its slot is not wanted: the container goes, then its image, and the cache stays.
        Assert.True(await routes.App.Services.GetRequiredService<CopyStore>().Close(Routes.User, Ct));
        docker.Containers(FakeDocker.Container(Name, "running", Tag,
            ("devflow.managed", "true"), ("devflow.slot", copy.Slot.ToString()), ("devflow.recipe_version", Commit),
            ("devflow.base_image", Image), ("devflow.memory_gb", "2"), ("devflow.trial_image", Tag)));
        clock.Advance(Every);
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => docker.Calls.Any(call => call is ["image", "rm", ..] && call[^1] == Tag));
        Assert.Contains(docker.Calls, call => call is ["rm", "-f", ..] && call[^1] == Name);
        Assert.DoesNotContain(docker.Calls, call => call.Contains("volume"));

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());
        Assert.Contains($"Removed {Name}", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_machine_that_was_offline_removes_a_copy_that_ended_meanwhile()
    {
        await using var routes = await Routes.Start(settings: MachineRoutes.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var project = await routes.Project(Routes.User);
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User, (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(CopyRecipe)));
        docker.HasImage(Image);
        var copy = await Ask(routes, project, machine);
        var store = routes.App.Services.GetRequiredService<CopyStore>();

        // The machine starts the copy's worker, and then goes offline: its program stops.
        var clock = new WatchedClock();
        using (var first = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            var run = Program(["run"], folder.State, docker, line, Writer(out _), Writer(out var error), first.Token, clock);
            Assert.Equal(Every, await clock.NextWait());
            await Eventually(() => docker.RunKeys.Any(started => started.Name == Name));
            await first.CancelAsync();
            Assert.Equal(0, await run);
            Assert.Empty(error.ToString());
        }

        // Meanwhile the copy is up, and its time runs out on its project's minute, with nothing said
        // to its machine.
        Assert.Equal(CopyMoved.Moved, await store.Move(Routes.User, copy.Copy, CopyStates.Starting, null, null, Ct));
        Assert.Equal(CopyMoved.Moved, await store.Move(Routes.User, copy.Copy, CopyStates.Up, "https://try.example.ts.net", null, Ct));
        routes.Time.Advance(CopyStore.Lasts);
        Assert.Equal(1, await CopyStore.EndDue(routes.Door, Routes.User, project, routes.Time.GetUtcNow(), Ct));
        Assert.Equal(CopyStates.Ended, (await store.Read(Routes.User, Ct))!.State);

        // Back online, its first sync says the copy's slot is not wanted: the container it left
        // running goes, and its image.
        docker.Containers(FakeDocker.Container(Name, "running", Tag,
            ("devflow.managed", "true"), ("devflow.slot", copy.Slot.ToString()), ("devflow.recipe_version", Commit),
            ("devflow.base_image", Image), ("devflow.memory_gb", "2"), ("devflow.trial_image", Tag)));
        var again = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var back = Program(["run"], folder.State, docker, line, Writer(out var output), Writer(out var failed), stop.Token, again);
        Assert.Equal(Every, await again.NextWait());
        await Eventually(() => docker.Calls.Any(call => call is ["rm", "-f", ..] && call[^1] == Name));
        await Eventually(() => docker.Calls.Any(call => call is ["image", "rm", ..] && call[^1] == Tag));
        await stop.CancelAsync();
        Assert.Equal(0, await back);
        Assert.Empty(failed.ToString());
        Assert.Contains($"Removed {Name}", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACopyWhoseImageFailsToBuildEndsFailedSayingSo()
    {
        await using var routes = await Routes.Start(settings: MachineRoutes.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var machine = await Enroll(routes, folder.State, docker, line);
        var project = await routes.Project(Routes.User);
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User, (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(CopyRecipe)));
        await Slots.Place(routes, Routes.User, project, machine, 1);
        docker.HasImage(Image);
        docker.Fails("build", string.Join('\n', Enumerable.Range(1, 260).Select(n => $"#{n} step {n}")) + "\nERROR: failed to solve: process did not complete successfully");
        var copy = await Ask(routes, project, machine);
        var clock = new WatchedClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = Program(["run"], folder.State, docker, line, Writer(out _), Writer(out var error), stop.Token, clock);

        // The build fails, so no worker starts, and the copy ends failed with the build's end, its
        // place given back.
        Assert.Equal(Every, await clock.NextWait());
        await Eventually(() => line.Calls.Any(call => call.Path == Protocol.MachineApi.CopyBuildFailedPath(copy.Copy) && call.Answer == "204"));
        Assert.DoesNotContain(docker.Calls, call => call[0] == "run" && call.Contains(Name));
        var ended = (await routes.App.Services.GetRequiredService<CopyStore>().Read(Routes.User, Ct))!;
        Assert.Equal(CopyStates.Failed, ended.State);
        Assert.StartsWith("Its image did not build: ", ended.Problem, StringComparison.Ordinal);
        Assert.EndsWith("ERROR: failed to solve: process did not complete successfully", ended.Problem, StringComparison.Ordinal);
        Assert.True(ended.Problem!.Length <= 500);

        await stop.CancelAsync();
        Assert.Equal(0, await run);
        Assert.Empty(error.ToString());
    }

    /// <summary>A copy of a feature at <see cref="Commit"/>, asked for once the machine is online with
    /// room, so it runs beside the project's worker; and its try slot.</summary>
    private static async Task<(Guid Copy, Guid Slot)> Ask(Routes routes, Guid project, Guid machine)
    {
        var feature = Guid.CreateVersion7();
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO features (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at,
                                      picked_title, picked_body_sha256, picked_body, branch, branch_base_commit)
                VALUES (@feature, @project, @user, 10, 'Feature 10', 'https://github.com/Adamniels/x/issues/10', 'building', 'none', now(), now(), now(),
                        'Feature 10', sha256(convert_to('body', 'UTF8')), 'body', 'feature-10', @base);
                UPDATE machines SET docker_memory_bytes = @memory, last_seen_at = @now WHERE id = @machine;
                """,
                new { feature, project, user = Routes.User, machine, @base = new string('1', 40), memory = 8L << 30, now = routes.Time.GetUtcNow() },
                cancellationToken: Ct));
        }

        var asked = Assert.IsType<CopyAsked.Asked>(await routes.App.Services.GetRequiredService<CopyStore>().Ask(Routes.User, project, feature, Commit, Ct));
        Assert.False(asked.Copy.Borrows);
        return (asked.Copy.Id, await Slots.Slot(routes, project, machine, 1, "try"));
    }
}