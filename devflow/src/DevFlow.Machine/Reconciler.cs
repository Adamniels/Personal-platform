using System.Text.Json;

using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>
/// Makes the machine run what Dev flow wants, after each <c>sync</c>, as Kubernetes does: for each
/// wanted slot with no live worker of its own it mints a key and starts one; a worker whose slot is
/// not wanted it removes once the slot is not busy, so a run under way always finishes, and one
/// whose slot Dev flow no longer lists at once; a worker that exited or keeps restarting it removes
/// and starts again with a new key. A worker that is not current, on another recipe, base image or
/// memory than its slot's, it replaces: the new image built at once, busy or not, then, once the
/// slot is not busy, the old worker removed and a new one started with a new key, and the
/// project's images no container uses removed. A build that failed keeps the old worker, and is
/// tried again only for another version or base, or when the owner presses "Try again". With the
/// base image missing nothing starts, and every slot waiting to says so. A start that failed is
/// tried again only after <see cref="RetryFailedAfter"/>, or on "Try again", since each try reads
/// the recipe from GitHub. It keeps how each slot stands, which the next <c>sync</c> reports
/// through <see cref="Report"/>. It knows nothing of Docker: everything goes through
/// <see cref="IWorkerHost"/>.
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

    /// <summary>What each slot's new image was built for, ahead of replacing its worker, until it
    /// is replaced.</summary>
    private readonly Dictionary<Guid, Target> _built = [];

    /// <summary>What each slot's new image failed to build for, so it is not built again for the
    /// same until the owner presses "Try again".</summary>
    private readonly Dictionary<Guid, Target> _buildFailed = [];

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
        foreach (var slot in answer.Slots.Where(slot => slot.Retry))
        {
            // "Try again": what failed is tried again now, whatever it was.
            _failedAt.Remove(slot.Id);
            _buildFailed.Remove(slot.Id);
        }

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
        var baseImage = new BaseImage(host, answer.BaseImage);

        // Each live worker of a wanted slot that is not current is replaced, which may remove it;
        // the slots whose worker was, to start again on the new.
        var replaced = new HashSet<Guid>();
        foreach (var (id, worker) in live.ToList())
        {
            var slot = slots[id];
            if (slot.Wanted && Stale(worker, slot, answer.BaseImage) is { } stale)
            {
                if (await Replace(slot, worker, stale, baseImage, cancellationToken))
                {
                    live.Remove(id);
                    replaced.Add(id);
                }

                continue;
            }

            Set(slot, worker.State == HostedWorker.Running ? SlotStates.Running : SlotStates.Starting, null);
        }

        var toStart = answer.Slots.Where(slot => slot.Wanted && !live.ContainsKey(slot.Id) && !stuck.Contains(slot.Id)).ToList();
        if (toStart.Count == 0)
        {
            return;
        }

        switch (await baseImage.There(cancellationToken))
        {
            case { Failure: { } failure }:
                foreach (var slot in toStart)
                {
                    Set(slot, SlotStates.Failed, failure);
                }

                return;
            case { Found: false }:
                foreach (var slot in toStart)
                {
                    Set(slot, SlotStates.Waiting, WaitingForBaseImage);
                }

                return;
        }

        // The projects one of whose workers was replaced and started, whose old images go.
        var clean = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var slot in toStart)
        {
            if (_failedAt.TryGetValue(slot.Id, out var failed) && time.GetUtcNow() - failed < RetryFailedAfter)
            {
                continue;
            }

            if (await Start(slot, answer.BaseImage, cancellationToken) && replaced.Contains(slot.Id))
            {
                clean.Add(slot.ProjectName);
            }
        }

        foreach (var project in clean)
        {
            try
            {
                await host.RemoveUnusedImages(project, cancellationToken);
            }
            catch (HostFailedException e)
            {
                log.Write($"Could not remove {project}'s images no worker uses ({e.Message}); trying again after its next replacement.");
            }
        }
    }

    /// <summary>Why <paramref name="worker"/> is not current for <paramref name="slot"/>, or
    /// null when it is: its recipe, for a worker slot whose recipe Dev flow has read, its base
    /// image, or its memory, a worker started before the program labelled its memory
    /// included.</summary>
    private static Staleness? Stale(HostedWorker worker, MachineSlot slot, string baseImage) =>
        slot.Kind == "worker" && slot.RecipeVersion is { } recipe && worker.RecipeVersion != recipe ? new Staleness("its recipe is not the slot's", NeedsImage: true)
        : worker.BaseImage != baseImage ? new Staleness("its base image is not the one released", NeedsImage: true)
        : worker.MemoryGb != slot.MemoryGb ? new Staleness("its memory is not the slot's", NeedsImage: false)
        : null;

    /// <summary>
    /// Takes the slot's worker, not current, a step towards its replacement: builds the new image
    /// first, at once, busy or not, unless it was built for the same already, so the swap waits
    /// only for the run; keeps it while the slot is busy; then removes it. True once it is removed,
    /// and the slot starts again; false while it is kept, with how the slot stands said. A build
    /// that failed keeps it, and is not tried again for the same version and base.
    /// </summary>
    private async Task<bool> Replace(MachineSlot slot, HostedWorker worker, Staleness stale, BaseImage baseImage, CancellationToken cancellationToken)
    {
        var target = new Target(slot.RecipeVersion, baseImage.Name);
        if (_buildFailed.TryGetValue(slot.Id, out var failed) && failed == target)
        {
            // Its problem stays as it was said, until another version or base, or "Try again".
            return false;
        }

        if (stale.NeedsImage && _built.GetValueOrDefault(slot.Id) != target)
        {
            switch (await baseImage.There(cancellationToken))
            {
                case { Failure: { } failure }:
                    Set(slot, SlotStates.Failed, failure);
                    return false;
                case { Found: false }:
                    Set(slot, SlotStates.Waiting, WaitingForBaseImage);
                    return false;
            }

            if (await host.Build(slot, baseImage.Name, () => Set(slot, SlotStates.Rebuilding, null), cancellationToken) is { } problem)
            {
                if (problem.State == SlotStates.Failed)
                {
                    _buildFailed[slot.Id] = target;
                    log.Write($"Kept {worker.Name}, since the image to replace it with failed to build.");
                }

                Set(slot, problem.State, problem.Text);
                return false;
            }

            _built[slot.Id] = target;
        }

        if (slot.Busy)
        {
            Set(slot, SlotStates.Replacing, null);
            return false;
        }

        if (await TryRemove(worker, $"{stale.Why} and it holds no run", cancellationToken) is { } failure2)
        {
            Set(slot, SlotStates.Failed, failure2);
            return false;
        }

        _built.Remove(slot.Id);
        return true;
    }

    /// <summary>Mints the slot's key and starts its worker with it; true when it started.</summary>
    private async Task<bool> Start(MachineSlot slot, string baseImage, CancellationToken cancellationToken)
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
            return false;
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

                return false;
            default:
                _failedAt.Remove(slot.Id);
                Set(slot, SlotStates.Starting, null);
                return true;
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
            return $"Could not remove its worker {worker.Name}: {e.Message}";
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

        foreach (var id in _built.Keys.Concat(_buildFailed.Keys).Where(Gone).ToList())
        {
            _built.Remove(id);
            _buildFailed.Remove(id);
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

    /// <summary>Why a worker is not current, and whether a new image is needed for it: not for
    /// memory alone.</summary>
    private sealed record Staleness(string Why, bool NeedsImage);

    /// <summary>What a slot's new image is built for: its recipe's version and the base.</summary>
    private sealed record Target(string? RecipeVersion, string BaseImage);

    /// <summary>Whether the base image is there, asked of the host once a reconcile, when
    /// something needs it.</summary>
    private sealed class BaseImage(IWorkerHost host, string name)
    {
        private Presence? _known;

        public string Name => name;

        public async Task<Presence> There(CancellationToken cancellationToken)
        {
            if (_known is null)
            {
                try
                {
                    _known = new Presence(await host.HasBaseImage(name, cancellationToken), null);
                }
                catch (HostFailedException e)
                {
                    _known = new Presence(false, e.Message);
                }
            }

            return _known;
        }
    }

    /// <summary>Whether the base image is there, or why the host could not say.</summary>
    private sealed record Presence(bool Found, string? Failure);
}