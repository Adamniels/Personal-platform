using DevFlow.Protocol;

using Microsoft.Extensions.Time.Testing;

using static DevFlow.Machine.Tests.Reconciling;
using static DevFlow.Machine.Tests.Support;

namespace DevFlow.Machine.Tests;

/// <summary>
/// The reconciler, which makes the machine run what <c>sync</c> says: a worker for each wanted
/// slot, each with a key minted for it, and none for a slot not wanted once it is idle, or not
/// listed at all; and what it reports of each slot. Against a worker host in memory. See "The
/// machine program" in devflow/README.md.
/// </summary>
public sealed class ReconcilerTests
{
    private readonly FakeWorkerHost _host = new();
    private readonly FakeSlotKeys _keys = new();
    private readonly FakeBaseContexts _contexts = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));

    private Reconciler New() => new(_host, _keys, _contexts, _time, new MachineLog(Writer(out _), _time));

    private Task Reconcile(Reconciler reconciler, params MachineSlot[] slots) =>
        reconciler.Reconcile(Answer(slots), _host.Listed, Ct);

    private static MachineSlotReport Reported(Reconciler reconciler, MachineSlot slot) =>
        Assert.Single(reconciler.Report(), report => report.SlotId == slot.Id);

    [Fact]
    public async Task ItStartsTheWantedWorkers()
    {
        var reconciler = New();
        var first = Worker(1);
        var second = Worker(2);

        await Reconcile(reconciler, first, second);

        // One worker each, on the base image, each with the one key minted for its slot.
        Assert.Equal([first.Id, second.Id], _host.Started.Select(start => start.Slot.Id));
        Assert.All(_host.Started, start => Assert.Equal(Base, start.BaseImage));
        Assert.Equal(Assert.Single(_keys.Made[first.Id]), _host.Started[0].Key);
        Assert.Equal(Assert.Single(_keys.Made[second.Id]), _host.Started[1].Key);
        Assert.NotEqual(_host.Started[0].Key, _host.Started[1].Key);
        Assert.Empty(_host.Removed);
        Assert.Equal(new MachineSlotReport(first.Id, SlotStates.Starting, null), Reported(reconciler, first));
        Assert.Equal(new MachineSlotReport(second.Id, SlotStates.Starting, null), Reported(reconciler, second));

        // Running, they are left as they are, and reported running.
        await Reconcile(reconciler, first, second);

        Assert.Equal(2, _host.Started.Count);
        Assert.Equal(2, _keys.Made.Values.Sum(made => made.Count));
        Assert.Equal(new MachineSlotReport(first.Id, SlotStates.Running, null), Reported(reconciler, first));
    }

    [Fact]
    public async Task ItRemovesAWorkerNotWantedOnlyWhenIdle()
    {
        var reconciler = New();
        var draining = Worker(2, wanted: false, busy: true);
        var kept = _host.Add(draining.Id, name: "devflow-fodr-2");
        var gone = _host.Add(Guid.CreateVersion7(), name: "devflow-fodr-3");

        // Busy, it is left to finish its run; a slot Dev flow no longer lists goes at once.
        await Reconcile(reconciler, draining);

        Assert.Equal([gone], _host.Removed);
        Assert.Equal([kept], _host.Listed);
        Assert.Empty(_host.Started);
        Assert.Empty(_keys.Made);

        // Its run ended, it is removed, and nothing is started in its place.
        await Reconcile(reconciler, draining with { Busy = false });

        Assert.Equal([gone, kept], _host.Removed);
        Assert.Empty(_host.Listed);
        Assert.Empty(_host.Started);
        Assert.Empty(reconciler.Report());
    }

    [Theory]
    [InlineData("exited")]
    [InlineData("restarting")]
    [InlineData("dead")]
    [InlineData("created")]
    public async Task ADeadWorkerIsStartedAgainWithANewKey(string state)
    {
        var reconciler = New();
        var slot = Worker(1);
        await Reconcile(reconciler, slot);
        var first = Assert.Single(_host.Started).Key;

        _host.SetState(slot.Id, state);
        await Reconcile(reconciler, slot);

        var removed = Assert.Single(_host.Removed);
        Assert.Equal((slot.Id, state), (removed.Slot, removed.State));
        Assert.Equal(2, _host.Started.Count);
        var again = _host.Started[1].Key;
        Assert.NotEqual(first, again);
        Assert.Equal([first, again], _keys.Made[slot.Id]);
        Assert.Equal(HostedWorker.Running, Assert.Single(_host.Listed).State);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Starting, null), Reported(reconciler, slot));
    }

    [Fact]
    public async Task AMissingBaseImageWaits()
    {
        var reconciler = New();
        var worker = Worker(1);
        var setup = SetupSlot();
        _host.HasBase = false;

        await Reconcile(reconciler, worker, setup);

        Assert.Empty(_host.Started);
        Assert.Empty(_keys.Made);
        Assert.Equal(
            [new MachineSlotReport(worker.Id, SlotStates.Waiting, "Waiting for the base image"), new MachineSlotReport(setup.Id, SlotStates.Waiting, "Waiting for the base image")],
            reconciler.Report().OrderBy(report => report.SlotId == worker.Id ? 0 : 1));

        // Built, both start.
        _host.HasBase = true;
        await Reconcile(reconciler, worker, setup);

        Assert.Equal(2, _host.Started.Count);
    }

    [Fact]
    public async Task ASetupSlotRunsTheBaseImage()
    {
        // Over Docker, since what a setup worker runs is the host's to say.
        using var docker = new FakeDocker();
        using var recipes = new RecipeServer();
        using var http = MachineClient.CreateHttpClient(new Uri("http://127.0.0.1:9080"), "dfm_the_machines_own_key", recipes);
        docker.HasImage(Base);
        var reconciler = new Reconciler(new DockerWorkerHost(docker.Cli, new MachineClient(http), "http://host.docker.internal:9080"), _keys, _contexts, _time, new MachineLog(Writer(out _), _time));
        var setup = SetupSlot();

        await reconciler.Reconcile(Answer(setup), [], Ct);

        // No recipe fetched and nothing built: the base image itself, named in its environment.
        Assert.Empty(recipes.Keys);
        Assert.DoesNotContain(docker.Calls, call => call[0] == "build");
        var run = Assert.Single(docker.Calls, call => call[0] == "run");
        Assert.Equal("devflow-fodr-setup", run[Array.IndexOf(run, "--name") + 1]);
        Assert.Contains($"devflow.recipe_version=none", run);
        Assert.Contains($"DEVFLOW_BASE_IMAGE={Base}", run);
        Assert.Equal(Base, run[^1]);
        Assert.Equal([("devflow-fodr-setup", Assert.Single(_keys.Made[setup.Id]))], docker.RunKeys);
        Assert.Equal(new MachineSlotReport(setup.Id, SlotStates.Starting, null), Reported(reconciler, setup));
    }

    [Fact]
    public async Task AFailedStartIsReportedAndTriedAgainAfterAMinute()
    {
        var reconciler = New();
        var slot = Worker(1);
        const string Refused = "Line 3 of .devflow/Dockerfile is COPY . /app.";
        _host.Outcome = _ => new StartOutcome.Problem(SlotStates.Failed, Refused);

        await Reconcile(reconciler, slot);

        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Failed, Refused), Reported(reconciler, slot));

        // Not again at each sync: the recipe is read from GitHub each time.
        _time.Advance(TimeSpan.FromSeconds(50));
        await Reconcile(reconciler, slot);
        Assert.Single(_host.Started);
        Assert.Equal(SlotStates.Failed, Reported(reconciler, slot).State);

        // A minute on, tried again with a new key, and started.
        _host.Outcome = _ => new StartOutcome.Started();
        _time.Advance(TimeSpan.FromSeconds(10));
        await Reconcile(reconciler, slot);
        Assert.Equal(2, _host.Started.Count);
        Assert.Equal(2, _keys.Made[slot.Id].Count);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Starting, null), Reported(reconciler, slot));
    }

    [Fact]
    public async Task AWorkerRunningIsNeverTouched()
    {
        var reconciler = New();
        var slot = Worker(1);
        var running = _host.Add(slot.Id);

        await Reconcile(reconciler, slot);

        Assert.Equal([running], _host.Listed);
        Assert.Empty(_host.Started);
        Assert.Empty(_host.Removed);
        Assert.Empty(_keys.Made);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Running, null), Reported(reconciler, slot));
    }

    [Fact]
    public async Task AWorkerOnAnOldRecipeIsReplacedWhenIdle()
    {
        var reconciler = New();
        var slot = Worker(1, busy: true) with { RecipeVersion = NewRecipe };
        var old = _host.Add(slot.Id);

        // Busy, it is left to finish its card: nothing removed, started or minted.
        await Reconcile(reconciler, slot);

        Assert.Equal([old], _host.Listed);
        Assert.Empty(_host.Removed);
        Assert.Empty(_host.Started);
        Assert.Empty(_keys.Made);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Replacing, null), Reported(reconciler, slot));

        // Busy still, it stays.
        await Reconcile(reconciler, slot);
        Assert.Equal([old], _host.Listed);

        // Its run ended: the new image was built first, then the old worker is removed and a new
        // one started with a key minted for it, and the project's images no worker uses removed.
        await Reconcile(reconciler, slot with { Busy = false });

        Assert.Equal(["build worker 1", "remove devflow-fodr-1", "start worker 1"], _host.Events);
        Assert.Equal([old], _host.Removed);
        var started = Assert.Single(_host.Started);
        Assert.Equal(Assert.Single(_keys.Made[slot.Id]), started.Key);
        Assert.Equal(NewRecipe, Assert.Single(_host.Listed).RecipeVersion);
        Assert.Equal(["fodr"], _host.ImagesRemoved);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Starting, null), Reported(reconciler, slot));

        // Current, it is left as it is.
        await Reconcile(reconciler, slot with { Busy = false });
        Assert.Single(_host.Started);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Running, null), Reported(reconciler, slot));
    }

    [Fact]
    public async Task TheNewImageIsBuiltWhileTheOldWorkerFinishes()
    {
        var reconciler = New();
        var slot = Worker(1, busy: true) with { RecipeVersion = NewRecipe };
        var old = _host.Add(slot.Id);
        MachineSlotReport? whileBuilding = null;
        _host.WhileBuilding = () => whileBuilding = Reported(reconciler, slot);

        await Reconcile(reconciler, slot);

        // Built at once, while the slot is busy, on the base the sync named, and said so.
        var build = Assert.Single(_host.Builds);
        Assert.Equal((slot.Id, true, NewRecipe, Base), (build.Slot.Id, build.Slot.Busy, build.Slot.RecipeVersion, build.BaseImage));
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Rebuilding, null), whileBuilding);
        Assert.Equal([old], _host.Listed);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Replacing, null), Reported(reconciler, slot));

        // Built once: the next syncs, still busy, build nothing.
        await Reconcile(reconciler, slot);
        Assert.Single(_host.Builds);

        // So the replacement waits only for the swap: no build once the run ended.
        await Reconcile(reconciler, slot with { Busy = false });
        Assert.Single(_host.Builds);
        Assert.Equal(["build worker 1", "remove devflow-fodr-1", "start worker 1"], _host.Events);
    }

    [Fact]
    public async Task ANewBaseImageReplacesEveryWorker()
    {
        var reconciler = New();
        var first = Worker(1);
        var second = Worker(2, busy: true);
        var setup = SetupSlot();
        _host.Add(first.Id, name: "devflow-fodr-1", baseImage: OldBase);
        var busy = _host.Add(second.Id, name: "devflow-fodr-2", baseImage: OldBase);
        _host.Add(setup.Id, name: "devflow-fodr-setup", recipe: null, baseImage: OldBase);

        // The sync names a new base: the idle ones, the setup worker among them, are replaced at
        // once, each one's image built first, which for the setup worker is the host's to say is
        // nothing; the busy one waits on its new image.
        await Reconcile(reconciler, first, second, setup);

        Assert.Equal(
            ["build worker 1", "remove devflow-fodr-1", "build worker 2", "build setup 1", "remove devflow-fodr-setup", "start worker 1", "start setup 1"],
            _host.Events);
        Assert.All(_host.Builds, build => Assert.Equal(Base, build.BaseImage));
        Assert.Equal(OldBase, _host.Listed.Single(worker => worker.Slot == second.Id).BaseImage);
        Assert.Equal(new MachineSlotReport(second.Id, SlotStates.Replacing, null), Reported(reconciler, second));

        // Once idle, it is replaced too, and every worker runs on the new base.
        await Reconcile(reconciler, first, second with { Busy = false }, setup);

        Assert.Contains(busy, _host.Removed);
        Assert.Equal(3, _host.Started.Count);
        Assert.Equal(3, _host.Listed.Count);
        Assert.All(_host.Listed, worker => Assert.Equal(Base, worker.BaseImage));
        Assert.All([first, second, setup], slot => Assert.Single(_keys.Made[slot.Id]));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(null)]
    public async Task ChangedMemoryReplacesTheWorker(int? labelled)
    {
        var reconciler = New();
        var slot = Worker(1, busy: true) with { MemoryGb = 4 };
        var old = _host.Add(slot.Id, memoryGb: labelled);

        // Busy, it finishes its card; nothing is built, since the image is the same.
        await Reconcile(reconciler, slot);

        Assert.Equal([old], _host.Listed);
        Assert.Empty(_host.Builds);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Replacing, null), Reported(reconciler, slot));

        // Idle, it is replaced with its new memory.
        await Reconcile(reconciler, slot with { Busy = false });

        Assert.Equal([old], _host.Removed);
        Assert.Equal(4, Assert.Single(_host.Listed).MemoryGb);
        Assert.Single(_keys.Made[slot.Id]);
    }

    [Fact]
    public async Task AFailedBuildKeepsTheOldWorker()
    {
        var reconciler = New();
        var slot = Worker(1) with { RecipeVersion = NewRecipe };
        var old = _host.Add(slot.Id);
        const string Lines = "#6 [2/2] RUN apt-get install -y ripgrep\n#6 0.412 E: Unable to locate package ripgrep\nERROR: failed to solve: process \"/bin/sh -c apt-get install -y ripgrep\" did not complete successfully: exit code: 100";
        _host.BuildOutcome = _ => new StartOutcome.Problem(SlotStates.Failed, Lines);

        await Reconcile(reconciler, slot);

        // Idle, but kept: never removed for an image that is not there, and no key minted, so it
        // keeps the one it has while Dev flow gives it no work.
        Assert.Equal([old], _host.Listed);
        Assert.Empty(_host.Removed);
        Assert.Empty(_host.Started);
        Assert.Empty(_keys.Made);
        Assert.Empty(_host.ImagesRemoved);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Failed, Lines), Reported(reconciler, slot));

        // Not built again at each sync, however long, while the version and the base are the same.
        _time.Advance(TimeSpan.FromHours(1));
        await Reconcile(reconciler, slot);
        Assert.Single(_host.Builds);
        Assert.Equal([old], _host.Listed);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Failed, Lines), Reported(reconciler, slot));
    }

    [Fact]
    public async Task AFailedBuildIsTriedAgainOnTryAgainOrANewVersion()
    {
        var reconciler = New();
        var slot = Worker(1) with { RecipeVersion = NewRecipe };
        _host.Add(slot.Id);
        _host.BuildOutcome = _ => new StartOutcome.Problem(SlotStates.Failed, "failed to solve");
        await Reconcile(reconciler, slot);

        // "Try again", which the sync answers once.
        await Reconcile(reconciler, slot with { Retry = true });
        Assert.Equal(2, _host.Builds.Count);
        await Reconcile(reconciler, slot);
        Assert.Equal(2, _host.Builds.Count);

        // A new version of the recipe, which builds.
        const string Fixed = "fedcba9876543210fedcba9876543210fedcba98";
        _host.BuildOutcome = _ => null;
        await Reconcile(reconciler, slot with { RecipeVersion = Fixed });

        Assert.Equal(3, _host.Builds.Count);
        Assert.Equal(Fixed, Assert.Single(_host.Listed).RecipeVersion);
    }

    [Fact]
    public async Task AStartThatFailedIsTriedAgainAtOnceOnTryAgain()
    {
        var reconciler = New();
        var slot = Worker(1);
        _host.Outcome = _ => new StartOutcome.Problem(SlotStates.Failed, "Line 3 of .devflow/Dockerfile is COPY . /app.");
        await Reconcile(reconciler, slot);

        // Within the minute, but asked.
        _host.Outcome = _ => new StartOutcome.Started();
        await Reconcile(reconciler, slot with { Retry = true });

        Assert.Equal(2, _host.Started.Count);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Starting, null), Reported(reconciler, slot));
    }

    [Fact]
    public async Task AWorkerNotWantedIsNotRebuilt()
    {
        var reconciler = New();
        var slot = Worker(1, wanted: false, busy: true) with { RecipeVersion = NewRecipe };
        _host.Add(slot.Id);

        await Reconcile(reconciler, slot);

        Assert.Empty(_host.Builds);
        Assert.Empty(_host.Started);
    }

    [Fact]
    public async Task ANewBaseNotOnTheMachineKeepsTheOldWorkerWaiting()
    {
        var reconciler = New();
        var slot = Worker(1);
        var old = _host.Add(slot.Id, baseImage: OldBase);
        _host.HasBase = false;

        await Reconcile(reconciler, slot);

        Assert.Equal([old], _host.Listed);
        Assert.Empty(_host.Builds);
        Assert.Equal(new MachineSlotReport(slot.Id, SlotStates.Waiting, "Waiting for the base image"), Reported(reconciler, slot));
    }
}