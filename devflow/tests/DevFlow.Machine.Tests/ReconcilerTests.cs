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
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));

    private Reconciler New() => new(_host, _keys, _time, new MachineLog(Writer(out _), _time));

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
        var reconciler = new Reconciler(new DockerWorkerHost(docker.Cli, new MachineClient(http), "http://host.docker.internal:9080"), _keys, _time, new MachineLog(Writer(out _), _time));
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
}