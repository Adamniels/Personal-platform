using System.Text.Json;

using DevFlow.Protocol;

namespace DevFlow.Machine.Tests;

/// <summary>
/// A worker host in memory, for the reconciler's tests: the workers it lists, whether it has the
/// base image, and what it was asked to start and remove. A worker it starts is listed from then
/// on, <c>running</c> unless a test says otherwise, as Docker would list it.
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

    /// <summary>The workers it lists now.</summary>
    public IReadOnlyList<HostedWorker> Listed => [.. _workers];

    /// <summary>Adds a worker for <paramref name="slot"/>, as one left from before.</summary>
    public HostedWorker Add(Guid slot, string state = HostedWorker.Running, string name = "devflow-fodr-1")
    {
        var worker = new HostedWorker(slot, name, state, "0123456789abcdef0123456789abcdef01234567", Reconciling.Base);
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
        var outcome = Outcome(slot);
        if (outcome is StartOutcome.Started)
        {
            _workers.Add(new HostedWorker(slot.Id, $"devflow-{slot.ProjectName}-{slot.Number}", HostedWorker.Running, slot.RecipeVersion, baseImage));
        }

        return Task.FromResult(outcome);
    }

    public Task Remove(HostedWorker worker, CancellationToken cancellationToken)
    {
        Removed.Add(worker);
        _workers.Remove(worker);
        return Task.CompletedTask;
    }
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
}

/// <summary>What the reconciler's tests share: slots as <c>sync</c> answers them.</summary>
internal static class Reconciling
{
    public const string Base = "platform-hosted/devflow-worker:2026.11.29";

    public const string Recipe = "0123456789abcdef0123456789abcdef01234567";

    public static readonly Guid Fodr = Guid.CreateVersion7();

    /// <summary>A worker slot of Fodr's, wanted unless said, idle unless said.</summary>
    public static MachineSlot Worker(int number, bool wanted = true, bool busy = false) =>
        new(Guid.CreateVersion7(), Fodr, "fodr", "worker", number, wanted, 2, Recipe, busy);

    /// <summary>Fodr's setup slot, wanted.</summary>
    public static MachineSlot SetupSlot() => new(Guid.CreateVersion7(), Fodr, "fodr", "setup", 1, true, 2, null, false);

    public static MachineSyncAnswer Answer(params MachineSlot[] slots) => new(Base, slots);
}