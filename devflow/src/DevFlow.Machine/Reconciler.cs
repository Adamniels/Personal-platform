using System.Text.Json;

using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>
/// Makes the machine run what Dev flow wants, after each <c>sync</c>, as Kubernetes does: for each
/// wanted slot with no live worker of its own it mints a key and starts one; a worker whose slot is
/// not wanted it removes once the slot is not busy, so a run under way always finishes, and one
/// whose slot Dev flow no longer lists at once; a worker that exited or keeps restarting it removes
/// and starts again with a new key. With the base image missing nothing starts, and every slot
/// waiting to says so. A start that failed is tried again only after <see cref="RetryFailedAfter"/>,
/// since each try reads the recipe from GitHub. It keeps how each slot stands, which the next
/// <c>sync</c> reports through <see cref="Report"/>. It knows nothing of Docker: everything goes
/// through <see cref="IWorkerHost"/>.
///
/// One reconcile at a time: <see cref="MachineLoop"/> starts the next only once the last has ended,
/// so a build under way is never started twice. <see cref="Report"/> alone may be called while one
/// runs. See "The machine program" in devflow/README.md, and "Machines" in
/// devflow/docs/devflow-architecture.md for why.
/// </summary>
internal sealed class Reconciler(IWorkerHost host, ISlotKeys keys, TimeProvider time, MachineLog log)
{
    /// <summary>How long a slot whose start failed waits before it is tried again.</summary>
    public static readonly TimeSpan RetryFailedAfter = TimeSpan.FromMinutes(1);

    public const string WaitingForBaseImage = "Waiting for the base image";

    /// <summary>How each slot stands, by slot, as last reconciled. Locked, since the loop reads it
    /// while a reconcile runs.</summary>
    private readonly Dictionary<Guid, MachineSlotReport> _reports = [];

    /// <summary>When each slot's last start failed, until one succeeds.</summary>
    private readonly Dictionary<Guid, DateTimeOffset> _failedAt = [];

    /// <summary>How each slot stands, for the next <c>sync</c>.</summary>
    public IReadOnlyList<MachineSlotReport> Report()
    {
        lock (_reports)
        {
            return [.. _reports.Values];
        }
    }

    /// <summary>Makes the workers in <paramref name="workers"/>, as the host listed them just
    /// before the <c>sync</c> that answered <paramref name="answer"/>, what it says.</summary>
    public async Task Reconcile(MachineSyncAnswer answer, IReadOnlyList<HostedWorker> workers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(workers);
        var slots = answer.Slots.ToDictionary(slot => slot.Id);

        // The workers left as they are, by slot, and the wanted slots whose dead worker could not
        // be removed, which cannot start again until it is.
        var live = new Dictionary<Guid, HostedWorker>();
        var stuck = new HashSet<Guid>();
        foreach (var worker in workers)
        {
            if (!slots.TryGetValue(worker.Slot, out var slot))
            {
                await TryRemove(worker, "its slot is gone from Dev flow", cancellationToken);
            }
            else if (!slot.Wanted)
            {
                if (!slot.Busy)
                {
                    await TryRemove(worker, "its slot is not wanted and it holds no run", cancellationToken);
                }
                else if (!worker.Dead)
                {
                    // Left to finish its run.
                    live.TryAdd(slot.Id, worker);
                }
            }
            else if (worker.Dead || live.ContainsKey(slot.Id))
            {
                var why = worker.Dead ? $"it is {worker.State}" : "its slot has another";
                if (await TryRemove(worker, why, cancellationToken) is { } failure)
                {
                    stuck.Add(slot.Id);
                    Set(slot, SlotStates.Failed, failure);
                }
            }
            else
            {
                live[slot.Id] = worker;
            }
        }

        Forget(slots, live);
        foreach (var (id, worker) in live)
        {
            Set(slots[id], worker.State == HostedWorker.Running ? SlotStates.Running : SlotStates.Starting, null);
        }

        var toStart = answer.Slots.Where(slot => slot.Wanted && !live.ContainsKey(slot.Id) && !stuck.Contains(slot.Id)).ToList();
        if (toStart.Count == 0)
        {
            return;
        }

        bool hasBase;
        try
        {
            hasBase = await host.HasBaseImage(answer.BaseImage, cancellationToken);
        }
        catch (HostFailedException e)
        {
            foreach (var slot in toStart)
            {
                Set(slot, SlotStates.Failed, e.Message);
            }

            return;
        }

        if (!hasBase)
        {
            foreach (var slot in toStart)
            {
                Set(slot, SlotStates.Waiting, WaitingForBaseImage);
            }

            return;
        }

        foreach (var slot in toStart)
        {
            if (_failedAt.TryGetValue(slot.Id, out var failed) && time.GetUtcNow() - failed < RetryFailedAfter)
            {
                continue;
            }

            await Start(slot, answer.BaseImage, cancellationToken);
        }
    }

    /// <summary>Mints the slot's key and starts its worker with it.</summary>
    private async Task Start(MachineSlot slot, string baseImage, CancellationToken cancellationToken)
    {
        Set(slot, SlotStates.Starting, null);
        var answer = await keys.NewKey(slot.Id, cancellationToken);
        string? key = null;
        if (answer.Kind == AnswerKind.Answered)
        {
            try
            {
                key = answer.Read<SlotKeyAnswer>().Key;
            }
            catch (JsonException)
            {
                // Said below as no key.
            }
        }

        if (string.IsNullOrEmpty(key))
        {
            // A slot no longer wanted is told so by the next sync; Dev flow away comes back.
            Set(slot, SlotStates.Waiting, $"Dev flow gave no key for the slot ({answer.Detail}).");
            return;
        }

        switch (await host.Start(slot, baseImage, key, () => Set(slot, SlotStates.Building, null), cancellationToken))
        {
            case StartOutcome.Problem { State: var state, Text: var text }:
                Set(slot, state, text);
                if (state == SlotStates.Failed)
                {
                    _failedAt[slot.Id] = time.GetUtcNow();
                }
                else
                {
                    _failedAt.Remove(slot.Id);
                }

                break;
            default:
                _failedAt.Remove(slot.Id);
                Set(slot, SlotStates.Starting, null);
                break;
        }
    }

    /// <summary>Removes the worker, logging why; null when it did, else why it could not.</summary>
    private async Task<string?> TryRemove(HostedWorker worker, string why, CancellationToken cancellationToken)
    {
        try
        {
            await host.Remove(worker, cancellationToken);
            log.Write($"Removed {worker.Name}: {why}.");
            return null;
        }
        catch (HostFailedException e)
        {
            log.Write($"Could not remove {worker.Name} ({e.Message}); trying again at the next sync.");
            return $"Could not remove its stopped worker {worker.Name}: {e.Message}";
        }
    }

    /// <summary>Forgets the slots Dev flow no longer lists, and those not wanted with no worker
    /// left, whose state means nothing now, and their failures.</summary>
    private void Forget(Dictionary<Guid, MachineSlot> slots, Dictionary<Guid, HostedWorker> live)
    {
        bool Gone(Guid id) => !slots.TryGetValue(id, out var slot) || (!slot.Wanted && !live.ContainsKey(id));
        lock (_reports)
        {
            foreach (var id in _reports.Keys.Where(Gone).ToList())
            {
                _reports.Remove(id);
            }
        }

        foreach (var id in _failedAt.Keys.Where(Gone).ToList())
        {
            _failedAt.Remove(id);
        }
    }

    /// <summary>Records how the slot stands, logging it when it changed.</summary>
    private void Set(MachineSlot slot, string state, string? problem)
    {
        if (problem is { Length: > SlotStates.MostProblem })
        {
            problem = problem[..SlotStates.MostProblem];
        }

        var report = new MachineSlotReport(slot.Id, state, problem);
        lock (_reports)
        {
            if (_reports.TryGetValue(slot.Id, out var last) && last == report)
            {
                return;
            }

            _reports[slot.Id] = report;
        }

        var name = slot.Kind == "setup" ? $"{slot.ProjectName}'s setup slot" : $"{slot.ProjectName}'s worker slot {slot.Number}";
        log.Write(problem is null ? $"{name}: {state}." : $"{name}: {state}, {problem}");
    }
}