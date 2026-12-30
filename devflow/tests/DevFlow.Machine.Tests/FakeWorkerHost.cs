using System.Text.Json;

using DevFlow.Protocol;

namespace DevFlow.Machine.Tests;

/// <summary>
/// A worker host in memory, for the reconciler's tests: the workers it lists, whether it has the
/// base image, and what it was asked to start and remove. A worker it starts is listed from then
/// on, <c>running</c> unless a test says otherwise, as Docker would list it. It records what it
/// was asked in <see cref="Events"/>, in order, so a test reads that a build came first.
/// </summary>
internal sealed class FakeWorkerHost : IWorkerHost
{
    private readonly List<HostedWorker> _workers = [];

    /// <summary>Whether the base image is on the machine.</summary>
    public bool HasBase { get; set; } = true;

    /// <summary>What starting a slot comes to; started, by default.</summary>
    public Func<MachineSlot, StartOutcome> Outcome { get; set; } = _ => new StartOutcome.Started();

    /// <summary>Each start, in order: the slot, the base image and the key it was given.</summary>
    public List<(MachineSlot Slot, string BaseImage, string Key)> Started { get; } = [];

    /// <summary>Each worker removed, in order.</summary>
    public List<HostedWorker> Removed { get; } = [];

    /// <summary>What building a slot's image ahead comes to; built, null, by default.</summary>
    public Func<MachineSlot, StartOutcome.Problem?> BuildOutcome { get; set; } = _ => null;

    /// <summary>Called while a build runs, once it said it is building, as a test reads how the
    /// slot stands meanwhile.</summary>
    public Action WhileBuilding { get; set; } = () => { };

    /// <summary>Each build ahead, in order: the slot, as it stood then, and the base image.</summary>
    public List<(MachineSlot Slot, string BaseImage)> Builds { get; } = [];

    /// <summary>Each base image built, in order, and the context it was built from.</summary>
    public List<(string Image, byte[] Context)> BaseBuilds { get; } = [];

    /// <summary>Each removal of the old base images asked, in order: the current one and those
    /// kept.</summary>
    public List<(string Image, IReadOnlySet<string> Kept)> OldBasesRemoved { get; } = [];

    /// <summary>Each project whose unused images were removed, in order.</summary>
    public List<string> ImagesRemoved { get; } = [];

    /// <summary>Everything it was asked that changes the machine, in order: <c>build</c>,
    /// <c>remove</c> and <c>start</c>, each with the slot's number or the worker's name.</summary>
    public List<string> Events { get; } = [];

    /// <summary>The workers it lists now.</summary>
    public IReadOnlyList<HostedWorker> Listed => [.. _workers];

    /// <summary>Adds a worker for <paramref name="slot"/>, as one left from before, on
    /// <see cref="Reconciling.Recipe"/>, <see cref="Reconciling.Base"/> and 2 GB unless
    /// said.</summary>
    public HostedWorker Add(
        Guid slot,
        string state = HostedWorker.Running,
        string name = "devflow-fodr-1",
        string? recipe = Reconciling.Recipe,
        string baseImage = Reconciling.Base,
        int? memoryGb = 2)
    {
        var worker = new HostedWorker(slot, name, state, recipe, baseImage, memoryGb);
        _workers.Add(worker);
        return worker;
    }

    /// <summary>Sets the state of the worker of <paramref name="slot"/>, as it exiting would.</summary>
    public void SetState(Guid slot, string state)
    {
        var index = _workers.FindIndex(worker => worker.Slot == slot);
        _workers[index] = _workers[index] with { State = state };
    }

    public Task<IReadOnlyList<HostedWorker>> Workers(CancellationToken cancellationToken) => Task.FromResult(Listed);

    public Task<bool> HasBaseImage(string image, CancellationToken cancellationToken) => Task.FromResult(HasBase);

    public Task<StartOutcome> Start(MachineSlot slot, string baseImage, string key, Action building, CancellationToken cancellationToken)
    {
        Started.Add((slot, baseImage, key));
        Events.Add($"start {slot.Kind} {slot.Number}");
        var outcome = Outcome(slot);
        if (outcome is StartOutcome.Started)
        {
            var name = slot.Kind == "setup" ? $"devflow-{slot.ProjectName}-setup" : $"devflow-{slot.ProjectName}-{slot.Number}";
            _workers.Add(new HostedWorker(slot.Id, name, HostedWorker.Running, slot.RecipeVersion, baseImage, slot.MemoryGb));
        }

        return Task.FromResult(outcome);
    }

    public Task<StartOutcome.Problem?> Build(MachineSlot slot, string baseImage, Action building, CancellationToken cancellationToken)
    {
        Builds.Add((slot, baseImage));
        Events.Add($"build {slot.Kind} {slot.Number}");
        building();
        WhileBuilding();
        return Task.FromResult(BuildOutcome(slot));
    }

    public Task<string?> BuildBaseImage(string image, ReadOnlyMemory<byte> context, CancellationToken cancellationToken)
    {
        BaseBuilds.Add((image, context.ToArray()));
        Events.Add($"build base {image}");
        HasBase = true;
        return Task.FromResult<string?>(null);
    }

    public Task<OldBaseImages> RemoveOldBaseImages(string image, IReadOnlySet<string> kept, CancellationToken cancellationToken)
    {
        OldBasesRemoved.Add((image, kept));
        return Task.FromResult(new OldBaseImages([], [], Done: true));
    }

    public Task RemoveUnusedImages(string projectName, CancellationToken cancellationToken)
    {
        ImagesRemoved.Add(projectName);
        return Task.CompletedTask;
    }

    public Task RemoveImage(string image, CancellationToken cancellationToken)
    {
        Events.Add($"remove image {image}");
        return Task.CompletedTask;
    }

    public Task Remove(HostedWorker worker, CancellationToken cancellationToken)
    {
        Removed.Add(worker);
        Events.Add($"remove {worker.Name}");
        _workers.Remove(worker);
        return Task.CompletedTask;
    }

    // No copy here has a node: these tests are of the workers alone.
    public Task<IReadOnlyList<HostedNode>> Nodes(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<HostedNode>>([]);

    public Task<StartOutcome> StartNode(MachineSlot slot, TailscaleKeyAnswer key, CancellationToken cancellationToken) =>
        Task.FromResult<StartOutcome>(new StartOutcome.Started());

    public Task<string?> NodeAddress(HostedNode node, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<bool> NodeBehind(HostedNode node, HostedWorker copy, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<string> NodeLines(HostedNode node, CancellationToken cancellationToken) => Task.FromResult("");

    public Task RemoveNode(HostedNode node, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Dev flow's slot keys in memory: each asked for is new, <c>dfw_</c> and a count, and
/// recorded by slot.</summary>
internal sealed class FakeSlotKeys : ISlotKeys
{
    private int _made;

    /// <summary>Every key made, by slot, oldest first.</summary>
    public Dictionary<Guid, List<string>> Made { get; } = [];

    public Task<Answer> NewKey(Guid slotId, CancellationToken cancellationToken)
    {
        var key = $"dfw_{Interlocked.Increment(ref _made):D43}";
        if (!Made.TryGetValue(slotId, out var made))
        {
            Made[slotId] = made = [];
        }

        made.Add(key);
        return Task.FromResult(new Answer(AnswerKind.Answered, "200", JsonSerializer.SerializeToElement(new SlotKeyAnswer(key), WorkerApi.Json)));
    }

    /// <summary>No Tailscale key, as for an owner who gave none.</summary>
    public Task<Answer> TailscaleKey(Guid slotId, CancellationToken cancellationToken) =>
        Task.FromResult(new Answer(AnswerKind.Conflict, "no key"));
}

/// <summary>Dev flow with no packed base context, as on the dev stack, unless a test gives
/// one.</summary>
internal sealed class FakeBaseContexts : IBaseContexts
{
    public BaseContextAnswer Answer { get; set; } = new BaseContextAnswer.NotPacked("Dev flow has no packed base context");

    public int Fetched { get; private set; }

    public Task<BaseContextAnswer> BaseContext(CancellationToken cancellationToken)
    {
        Fetched++;
        return Task.FromResult(Answer);
    }
}

/// <summary>What the reconciler's tests share: slots as <c>sync</c> answers them.</summary>
internal static class Reconciling
{
    public const string Base = "platform-hosted/devflow-worker:2026.11.29";

    public const string Recipe = "0123456789abcdef0123456789abcdef01234567";

    /// <summary>The recipe after a change to <c>.devflow/</c>.</summary>
    public const string NewRecipe = "89abcdef0123456789abcdef0123456789abcdef";

    /// <summary>The base image of the release before.</summary>
    public const string OldBase = "platform-hosted/devflow-worker:2026.11.22";

    public static readonly Guid Fodr = Guid.CreateVersion7();

    /// <summary>A worker slot of Fodr's, wanted unless said, idle unless said.</summary>
    public static MachineSlot Worker(int number, bool wanted = true, bool busy = false) =>
        new(Guid.CreateVersion7(), Fodr, "fodr", "worker", number, wanted, 2, Recipe, busy);

    /// <summary>Fodr's setup slot, wanted.</summary>
    public static MachineSlot SetupSlot() => new(Guid.CreateVersion7(), Fodr, "fodr", "setup", 1, true, 2, null, false);

    public static MachineSyncAnswer Answer(params MachineSlot[] slots) => new(Base, slots);
}