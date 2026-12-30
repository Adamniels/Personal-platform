using System.Security.Cryptography;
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
/// base image missing nothing starts, and every slot waiting to says so, while the program builds
/// it from the build context Dev flow serves, checked against its SHA-256, one build at a time,
/// since one reconcile runs at a time; a build that failed is said on every slot waiting for it and
/// tried again after <see cref="RetryBaseAfter"/>, at once for another base image, or on "Try
/// again". Once the base image is there, every other tag of its repository that no container uses
/// is removed, a base image of a release before. A start that failed is
/// tried again only after <see cref="RetryFailedAfter"/>, or on "Try again", since each try reads
/// the recipe from GitHub. It keeps how each slot stands, which the next <c>sync</c> reports
/// through <see cref="Report"/>. It knows nothing of Docker: everything goes through
/// <see cref="IWorkerHost"/>.
///
/// A trial slot is a worker slot whose recipe version is its trial's commit: its worker is built
/// from that commit's recipe and replaced when the slot moves to the next trial; once its trial
/// ended the slot is not wanted, and its worker is removed, and then the image built for it alone.
/// A trial's image that failed to build, or its recipe refused, is reported to Dev flow, which ends
/// the trial failed with the build's last lines. Any other failure to start a trial's worker, such
/// as a container in the way or Docker failing to run it, says nothing of the recipe: it is tried
/// again like any slot's, and a trial whose worker never takes its check ends lost in Dev flow.
///
/// One reconcile at a time: <see cref="MachineLoop"/> starts the next only once the last has ended,
/// so a build under way is never started twice. <see cref="Report"/> alone may be called while one
/// runs. See "The machine program" in devflow/README.md, and "Machines" in
/// devflow/docs/devflow-architecture.md for why.
/// </summary>
/// <param name="contexts">Where the base image's build context is fetched, Dev flow's
/// <see cref="MachineApi.BaseContextPath"/>.</param>
/// <param name="trials">Where a trial's image that failed to build is reported, Dev flow's
/// <see cref="MachineApi.TrialBuildFailedPath"/>.</param>
internal sealed class Reconciler(IWorkerHost host, ISlotKeys keys, IBaseContexts contexts, TimeProvider time, MachineLog log, ITrialReports? trials = null)
{
    /// <summary>How long a slot whose start failed waits before it is tried again.</summary>
    public static readonly TimeSpan RetryFailedAfter = TimeSpan.FromMinutes(1);

    /// <summary>How long a base image that failed to build waits before it is built again, unless
    /// Dev flow's base image changes first; and how long removing the old ones waits, while one is
    /// kept, before it is tried again with nothing changed.</summary>
    public static readonly TimeSpan RetryBaseAfter = TimeSpan.FromMinutes(10);

    public const string WaitingForBaseImage = "Waiting for the base image";

    /// <summary>What every slot waiting for the base image says when it failed to build, followed by
    /// the build's last lines.</summary>
    public const string BaseFailedToBuild = "The base image failed to build";

    /// <summary>How each slot stands, by slot, as last reconciled. Locked, since the loop reads it
    /// while a reconcile runs.</summary>
    private readonly Dictionary<Guid, MachineSlotReport> _reports = [];

    /// <summary>When each slot's last start failed, and for which trial when it is a trial slot,
    /// until one succeeds. A trial slot that moved on to another trial is not held back by the
    /// last one's failure.</summary>
    private readonly Dictionary<Guid, (DateTimeOffset At, Guid? Trial)> _failedAt = [];

    /// <summary>What each slot's new image was built for, ahead of replacing its worker, until it
    /// is replaced.</summary>
    private readonly Dictionary<Guid, Target> _built = [];

    /// <summary>What each slot's new image failed to build for, so it is not built again for the
    /// same until the owner presses "Try again".</summary>
    private readonly Dictionary<Guid, Target> _buildFailed = [];

    /// <summary>The base image that last failed to build, when and why, until one builds or is
    /// found there.</summary>
    private BaseFailure? _baseFailed;

    /// <summary>The base image Dev flow had no packed context for when last asked, so the log says
    /// it once.</summary>
    private string? _notPackedFor;

    /// <summary>The base image every other tag of whose repository is gone, so they are not asked
    /// for again.</summary>
    private string? _cleanedFor;

    /// <summary>The last try at removing the old base images, while one was kept.</summary>
    private CleanTry? _cleanTried;

    /// <summary>The Tailscale nodes beside copies, by slot, as listed at the start of this reconcile;
    /// null when the host could not list them, and then none is started or removed.</summary>
    private Dictionary<Guid, HostedNode>? _nodes;

    /// <summary>The slots whose worker this reconcile removed.</summary>
    private readonly HashSet<Guid> _removed = [];

    /// <summary>When each try slot's node was started, or first seen, and for which copy.</summary>
    private readonly Dictionary<Guid, (Guid Copy, DateTimeOffset At)> _nodeSince = [];

    /// <summary>The address each try slot's node answered, for which copy, which the next <c>sync</c>
    /// reports. Locked with <see cref="_reports"/>.</summary>
    private readonly Dictionary<Guid, (Guid Copy, string Address)> _addresses = [];

    /// <summary>The copies whose node's failure Dev flow took, which end, so their node is not
    /// started again.</summary>
    private readonly HashSet<Guid> _nodeFailed = [];

    /// <summary>How each slot stands, for the next <c>sync</c>.</summary>
    public IReadOnlyList<MachineSlotReport> Report()
    {
        lock (_reports)
        {
            // A try slot's address, once its node has a name, goes with how it stands.
            return [.. _reports.Values.Select(report => _addresses.TryGetValue(report.SlotId!.Value, out var address) ? report with { Address = address.Address } : report)];
        }
    }

    /// <summary>Makes the workers in <paramref name="workers"/>, as the host listed them just
    /// before the <c>sync</c> that answered <paramref name="answer"/>, what it says.</summary>
    public async Task Reconcile(MachineSyncAnswer answer, IReadOnlyList<HostedWorker> workers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(workers);
        // First, so starting a worker is the last a reconcile does.
        await RemoveOldBaseImages(answer.BaseImage, workers, cancellationToken);
        // Only while a copy is about, its slot, its container or a node this program started.
        _nodes = answer.Slots.Any(slot => slot.Kind == "try") || workers.Any(worker => worker.Name.EndsWith("-try", StringComparison.Ordinal)) || _nodeSince.Count > 0
            ? await ListNodes(cancellationToken)
            : [];
        _removed.Clear();
        await ReconcileSlots(answer, workers, cancellationToken);
        await ReconcileNodes(answer, workers, cancellationToken);
    }

    /// <summary>Starts, replaces and removes the workers as <paramref name="answer"/> says.</summary>
    private async Task ReconcileSlots(MachineSyncAnswer answer, IReadOnlyList<HostedWorker> workers, CancellationToken cancellationToken)
    {
        var slots = answer.Slots.ToDictionary(slot => slot.Id);
        foreach (var slot in answer.Slots.Where(slot => slot.Retry))
        {
            // "Try again": what failed is tried again now, whatever it was, the base image too.
            _failedAt.Remove(slot.Id);
            _buildFailed.Remove(slot.Id);
            _baseFailed = null;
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

        // The slots that wait for the base image while it is built: those to start, and those whose
        // worker is replaced on a new image.
        var needBase = answer.Slots
            .Where(slot => slot.Wanted && !stuck.Contains(slot.Id)
                && (!live.TryGetValue(slot.Id, out var worker) || Stale(worker, slot, answer.BaseImage) is { NeedsImage: true }))
            .ToList();
        var baseImage = new BaseImage(answer.BaseImage, token => EnsureBase(answer.BaseImage, needBase, token));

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
            if (_failedAt.TryGetValue(slot.Id, out var failed) && failed.Trial == (slot.Trial ?? slot.Copy) && time.GetUtcNow() - failed.At < RetryFailedAfter)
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

    /// <summary>
    /// Whether the base image <paramref name="image"/> is there, building it when it is not: its
    /// build context fetched from Dev flow, checked against the SHA-256 it was answered with, and
    /// built, while <paramref name="waiting"/> say they wait for it. Not built again for the same
    /// image within <see cref="RetryBaseAfter"/> of a failure, which is answered instead. With no
    /// context to fetch, as from the dev stack's Dev flow, or none now, it is not there.
    /// </summary>
    private async Task<Presence> EnsureBase(string image, IReadOnlyList<MachineSlot> waiting, CancellationToken cancellationToken)
    {
        try
        {
            if (await host.HasBaseImage(image, cancellationToken))
            {
                _baseFailed = null;
                return new Presence(true, null);
            }
        }
        catch (HostFailedException e)
        {
            return new Presence(false, e.Message);
        }

        if (_baseFailed is { } failed && failed.Image == image && time.GetUtcNow() - failed.At < RetryBaseAfter)
        {
            return new Presence(false, failed.Problem);
        }

        foreach (var slot in waiting)
        {
            Set(slot, SlotStates.Waiting, WaitingForBaseImage);
        }

        switch (await contexts.BaseContext(cancellationToken))
        {
            case BaseContextAnswer.Found { Image: var named } when named != image:
                // Released again since the sync: the next one names the new image.
                log.Write($"Dev flow's base image build context is for {named}, not {image}; waiting for the next sync.");
                return new Presence(false, null);
            case BaseContextAnswer.Found { Context: var context, Sha256: var said }:
                var read = Convert.ToHexStringLower(SHA256.HashData(context.Span));
                if (read != said)
                {
                    return BaseFailed(image, $"The base image's build context did not match its SHA-256: Dev flow said {said}, this machine read {read}.");
                }

                log.Write($"Building the base image {image} from Dev flow's build context, {context.Length} bytes.");
                if (await host.BuildBaseImage(image, context, cancellationToken) is { } problem)
                {
                    return BaseFailed(image, FailedToBuild(problem));
                }

                _baseFailed = null;
                log.Write($"Built the base image {image}.");
                return new Presence(true, null);
            case BaseContextAnswer.NotPacked { Detail: var detail }:
                if (_notPackedFor != image)
                {
                    _notPackedFor = image;
                    log.Write($"Dev flow has no build context for the base image {image} ({detail}); waiting for it to be built on this machine.");
                }

                return new Presence(false, null);
            case BaseContextAnswer.NotNow { Detail: var detail }:
                log.Write($"Could not fetch the base image's build context ({detail}); trying again at the next sync.");
                return new Presence(false, null);
            default:
                throw new InvalidOperationException("a base context answer that is not one of the three");
        }
    }

    /// <summary>Records that <paramref name="image"/> failed to build, for
    /// <see cref="RetryBaseAfter"/>, and answers it as the slots say it.</summary>
    private Presence BaseFailed(string image, string problem)
    {
        _baseFailed = new BaseFailure(image, time.GetUtcNow(), problem);
        log.Write($"{problem.Split('\n')[0]} Trying again in {RetryBaseAfter.TotalMinutes:0} minutes, or at once on another base image or \"Try again\".");
        return new Presence(false, problem);
    }

    /// <summary><see cref="BaseFailedToBuild"/> and the build's last lines, its end kept when
    /// they are longer than a problem leaves room for.</summary>
    private static string FailedToBuild(string lines)
    {
        var prefix = BaseFailedToBuild + ":\n";
        var room = SlotStates.MostProblem - prefix.Length;
        return prefix + (lines.Length > room ? lines[^room..] : lines);
    }

    /// <summary>
    /// Removes every tag of the base image's repository but the current one that no container uses,
    /// the program's own by their base image's label, as <paramref name="workers"/> lists them: a
    /// base image of a release before. Only once the current one is there, and only while one is left: tried again when the base image, or
    /// those its workers run on, changed, or after <see cref="RetryBaseAfter"/>. Never fails the
    /// reconcile.
    /// </summary>
    private async Task RemoveOldBaseImages(string baseImage, IReadOnlyList<HostedWorker> workers, CancellationToken cancellationToken)
    {
        if (_cleanedFor == baseImage)
        {
            return;
        }

        var kept = new SortedSet<string>(workers.Select(worker => worker.BaseImage), StringComparer.Ordinal);
        var key = string.Join('\n', kept);
        if (_cleanTried is { } tried && tried.Image == baseImage && tried.Kept == key && time.GetUtcNow() - tried.At < RetryBaseAfter)
        {
            return;
        }

        try
        {
            // Never built here, only asked.
            if (!await host.HasBaseImage(baseImage, cancellationToken))
            {
                return;
            }

            _cleanTried = new CleanTry(baseImage, key, time.GetUtcNow());
            var outcome = await host.RemoveOldBaseImages(baseImage, kept, cancellationToken);
            foreach (var removed in outcome.Removed)
            {
                log.Write($"Removed the old base image {removed}: no container uses it.");
            }

            foreach (var (image, why) in outcome.Failed)
            {
                log.Write($"Could not remove the old base image {image} ({why}); trying again in {RetryBaseAfter.TotalMinutes:0} minutes.");
            }

            if (outcome.Done)
            {
                _cleanedFor = baseImage;
                _cleanTried = null;
            }
        }
        catch (HostFailedException e)
        {
            log.Write($"Could not list the old base images ({e.Message}); trying again in {RetryBaseAfter.TotalMinutes:0} minutes.");
        }
    }

    /// <summary>Why <paramref name="worker"/> is not current for <paramref name="slot"/>, or
    /// null when it is: its recipe, for a worker slot whose recipe Dev flow has read, its base
    /// image, or its memory, a worker started before the program labelled its memory
    /// included.</summary>
    private static Staleness? Stale(HostedWorker worker, MachineSlot slot, string baseImage) =>
        slot.Kind is "worker" or "trial" or "try" && slot.RecipeVersion is { } recipe && worker.RecipeVersion != recipe ? new Staleness("its recipe is not the slot's", NeedsImage: true)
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
            case StartOutcome.Problem { State: var state, Text: var text, RecipeFailure: var recipeFailure }:
                Set(slot, state, text);
                if (state == SlotStates.Failed)
                {
                    _failedAt[slot.Id] = (time.GetUtcNow(), slot.Trial ?? slot.Copy);
                    if (slot is { Kind: "try", Copy: { } copy } && trials is not null && recipeFailure is not null)
                    {
                        // Its copy ends failed with the build's end, and Dev flow wants the slot no
                        // more. Dev flow away, it is reported again at the next try, a minute on.
                        var reported = await trials.CopyBuildFailed(copy, recipeFailure, cancellationToken);
                        log.Write(reported.Kind == AnswerKind.Answered
                            ? $"Reported that the image of copy {copy} failed to build."
                            : $"Could not report that the image of copy {copy} failed to build ({reported.Detail}); trying again with its slot.");
                    }

                    if (slot is { Kind: "trial", Trial: { } trial } && trials is not null)
                    {
                        if (recipeFailure is not null)
                        {
                            // Its trial ends failed with the build's end; Dev flow then wants the
                            // slot no more, or for the next trial. Dev flow away, it is reported
                            // again at the next try, a minute on.
                            var reported = await trials.TrialBuildFailed(trial, recipeFailure, cancellationToken);
                            log.Write(reported.Kind == AnswerKind.Answered
                                ? $"Reported that the image of trial {trial} failed to build."
                                : $"Could not report that the image of trial {trial} failed to build ({reported.Detail}); trying again with its slot.");
                        }
                        else
                        {
                            // The machine's problem, not the recipe's: no verdict on it. Tried again
                            // like any slot; one that never starts ends lost in Dev flow.
                            log.Write($"The worker of trial {trial} did not start, which says nothing of its recipe; trying again in a minute.");
                        }
                    }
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
        // A copy's node goes first, as it lives in the copy's network, and is started again with
        // the copy's next container.
        if (_nodes?.GetValueOrDefault(worker.Slot) is { } node)
        {
            await TryRemoveNode(node, "its copy's container goes", cancellationToken);
        }

        _removed.Add(worker.Slot);
        try
        {
            await host.Remove(worker, cancellationToken);
            log.Write($"Removed {worker.Name}: {why}.");
        }
        catch (HostFailedException e)
        {
            log.Write($"Could not remove {worker.Name} ({e.Message}); trying again at the next sync.");
            return $"Could not remove its worker {worker.Name}: {e.Message}";
        }

        if (worker.TrialImage is { } image)
        {
            // A trial's image is of that trial alone, so it goes with its worker; never forced, so
            // one a container still uses stays.
            try
            {
                await host.RemoveImage(image, cancellationToken);
                log.Write($"Removed the image {image} of {worker.Name}'s trial.");
            }
            catch (HostFailedException e)
            {
                log.Write($"Could not remove the image {image} of {worker.Name}'s trial ({e.Message}); it is left on the machine.");
            }
        }

        return null;
    }

    /// <summary>The Tailscale nodes beside copies, by slot; null when the host could not say.</summary>
    private async Task<Dictionary<Guid, HostedNode>?> ListNodes(CancellationToken cancellationToken)
    {
        try
        {
            var nodes = new Dictionary<Guid, HostedNode>();
            foreach (var node in await host.Nodes(cancellationToken))
            {
                // Two of one slot cannot be, being named after its copy; the first is kept.
                nodes.TryAdd(node.Slot, node);
            }

            return nodes;
        }
        catch (HostFailedException e)
        {
            log.Write($"Could not list the Tailscale nodes beside copies ({e.Message}); trying again at the next sync.");
            return null;
        }
    }

    /// <summary>
    /// The Tailscale node beside each copy, once its container runs: started with the key Dev flow
    /// gives for its try slot alone, its name then read from it at every reconcile until it has
    /// one, which the next <c>sync</c> reports as the copy's address, and the copy failed, with the
    /// node's last lines scrubbed of the key, when the node stops, Tailscale refusing the key among
    /// the reasons, or has no name within <see cref="TailscaleNode.NameWithin"/>. A node whose copy
    /// is not wanted, or whose copy's container does not run, is removed, its state's volume left;
    /// and one whose copy's container started again after it did, as Docker does within a reconcile
    /// for a copy whose process exits, or after the machine or Docker starts again, is started
    /// again too, as it is not in the copy's new network.
    /// </summary>
    private async Task ReconcileNodes(MachineSyncAnswer answer, IReadOnlyList<HostedWorker> workers, CancellationToken cancellationToken)
    {
        if (_nodes is not { } nodes)
        {
            return;
        }

        var slots = answer.Slots.ToDictionary(slot => slot.Id);
        var running = workers.Where(worker => worker.State == HostedWorker.Running && !_removed.Contains(worker.Slot)).Select(worker => worker.Slot).ToHashSet();
        bool Wanted(Guid id) => slots.TryGetValue(id, out var slot) && slot is { Kind: "try", Wanted: true, Copy: not null } && running.Contains(id);
        foreach (var node in nodes.Values.Where(node => !Wanted(node.Slot)).ToList())
        {
            await TryRemoveNode(node, "its copy is not wanted or its container does not run", cancellationToken);
        }

        foreach (var slot in answer.Slots.Where(slot => Wanted(slot.Id)))
        {
            var copy = slot.Copy!.Value;
            if (_nodeFailed.Contains(copy))
            {
                continue;
            }

            if (!nodes.TryGetValue(slot.Id, out var node))
            {
                await StartNode(slot, copy, cancellationToken);
                continue;
            }

            if (!_nodeSince.TryGetValue(slot.Id, out var since) || since.Copy != copy)
            {
                // Started before this program was, or for the copy before: timed from now.
                since = (copy, time.GetUtcNow());
                _nodeSince[slot.Id] = since;
            }

            // Before its state is read: a node that joined the copy's network before a start of the
            // Docker it runs in may keep failing until it is started again.
            if (await host.NodeBehind(node, workers.First(worker => worker.Slot == slot.Id), cancellationToken))
            {
                await TryRemoveNode(node, "its copy's container started again, in a network the node is not in", cancellationToken);
                if (!nodes.ContainsKey(slot.Id))
                {
                    await StartNode(slot, copy, cancellationToken);
                }

                continue;
            }

            if (node.Dead)
            {
                await NodeFailed(slot, copy, node, timedOut: false, cancellationToken);
                continue;
            }

            lock (_reports)
            {
                if (_addresses.TryGetValue(slot.Id, out var known) && known.Copy == copy)
                {
                    continue;
                }
            }

            if (await host.NodeAddress(node, cancellationToken) is { } address)
            {
                lock (_reports)
                {
                    _addresses[slot.Id] = (copy, address);
                }

                log.Write($"{slot.ProjectName}'s copy of a feature has its address, {address}.");
            }
            else if (time.GetUtcNow() - since.At >= TailscaleNode.NameWithin)
            {
                await NodeFailed(slot, copy, node, timedOut: true, cancellationToken);
            }
        }
    }

    /// <summary>Starts the node beside the copy of <paramref name="slot"/>, with the key Dev flow
    /// gives for it. Without a key given, or a node that did not start, the copy fails saying so; Dev
    /// flow away, it is tried again at the next sync.</summary>
    private async Task StartNode(MachineSlot slot, Guid copy, CancellationToken cancellationToken)
    {
        var answer = await keys.TailscaleKey(slot.Id, cancellationToken);
        TailscaleKeyAnswer? key = null;
        if (answer.Kind == AnswerKind.Answered)
        {
            try
            {
                key = answer.Read<TailscaleKeyAnswer>();
            }
            catch (JsonException)
            {
                // Said below as no key.
            }
        }

        if (answer.Kind == AnswerKind.Conflict)
        {
            await ReportNodeFailed(slot, copy, $"The copy has no address: {answer.Detail}.", cancellationToken);
            return;
        }

        if (key is not { Key.Length: > 0, Url.Length: > 0 })
        {
            log.Write($"Dev flow gave no Tailscale key for {slot.ProjectName}'s copy of a feature ({answer.Detail}); trying again at the next sync.");
            return;
        }

        switch (await host.StartNode(slot, key, cancellationToken))
        {
            case StartOutcome.Problem { Text: var text }:
                await ReportNodeFailed(slot, copy, $"The Tailscale node beside the copy did not start, so the copy has no address: {TailscaleNode.Scrub(text, key.Key)}", cancellationToken);
                return;
            default:
                _nodeSince[slot.Id] = (copy, time.GetUtcNow());
                log.Write($"Started the Tailscale node beside {slot.ProjectName}'s copy of a feature.");
                return;
        }
    }

    /// <summary>The node beside the copy failed: the copy fails with what it came to and its last
    /// lines, and the node goes.</summary>
    private async Task NodeFailed(MachineSlot slot, Guid copy, HostedNode node, bool timedOut, CancellationToken cancellationToken)
    {
        var reason = TailscaleNode.Failure(await host.NodeLines(node, cancellationToken), timedOut);
        if (await ReportNodeFailed(slot, copy, reason, cancellationToken))
        {
            await TryRemoveNode(node, "its copy failed", cancellationToken);
        }
    }

    /// <summary>Reports to Dev flow that the copy fails for <paramref name="reason"/>, scrubbed of any
    /// key; true once Dev flow took it, when the copy ends and its node is not started again.</summary>
    private async Task<bool> ReportNodeFailed(MachineSlot slot, Guid copy, string reason, CancellationToken cancellationToken)
    {
        reason = TailscaleNode.Scrub(reason);
        if (reason.Length > CopyNodeFailedRequest.MostReason)
        {
            reason = reason[..CopyNodeFailedRequest.MostReason];
        }

        log.Write($"{slot.ProjectName}'s copy of a feature fails: {reason}");
        if (trials is null)
        {
            return false;
        }

        var reported = await trials.CopyNodeFailed(copy, reason, cancellationToken);
        if (reported.Kind != AnswerKind.Answered)
        {
            log.Write($"Could not report that copy {copy} failed ({reported.Detail}); trying again at the next sync.");
            return false;
        }

        _nodeFailed.Add(copy);
        return true;
    }

    /// <summary>Removes the node, logging why, never its state's volume, and forgets it.</summary>
    private async Task TryRemoveNode(HostedNode node, string why, CancellationToken cancellationToken)
    {
        try
        {
            await host.RemoveNode(node, cancellationToken);
            log.Write($"Removed {node.Name}: {why}.");
            _nodes?.Remove(node.Slot);
            _nodeSince.Remove(node.Slot);
            lock (_reports)
            {
                _addresses.Remove(node.Slot);
            }
        }
        catch (HostFailedException e)
        {
            log.Write($"Could not remove {node.Name} ({e.Message}); trying again at the next sync.");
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

        lock (_reports)
        {
            foreach (var id in _addresses.Keys.Where(Gone).ToList())
            {
                _addresses.Remove(id);
            }
        }

        foreach (var id in _nodeSince.Keys.Where(Gone).ToList())
        {
            _nodeSince.Remove(id);
        }

        var copies = slots.Values.Select(slot => slot.Copy).OfType<Guid>().ToHashSet();
        _nodeFailed.RemoveWhere(copy => !copies.Contains(copy));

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

        var name = slot.Kind switch
        {
            "setup" => $"{slot.ProjectName}'s setup slot",
            "trial" => $"{slot.ProjectName}'s trial slot",
            "try" => $"{slot.ProjectName}'s copy of a feature",
            _ => $"{slot.ProjectName}'s worker slot {slot.Number}",
        };
        log.Write(problem is null ? $"{name}: {state}." : $"{name}: {state}, {problem}");
    }

    /// <summary>Why a worker is not current, and whether a new image is needed for it: not for
    /// memory alone.</summary>
    private sealed record Staleness(string Why, bool NeedsImage);

    /// <summary>What a slot's new image is built for: its recipe's version and the base.</summary>
    private sealed record Target(string? RecipeVersion, string BaseImage);

    /// <summary>Whether the base image is there, made sure of once a reconcile, when something
    /// needs it, which builds it when it is not: <see cref="EnsureBase"/>.</summary>
    private sealed class BaseImage(string name, Func<CancellationToken, Task<Presence>> ensure)
    {
        private Presence? _known;

        public string Name => name;


        public async Task<Presence> There(CancellationToken cancellationToken) => _known ??= await ensure(cancellationToken);
    }

    /// <summary>Whether the base image is there, or why it is not when that is a failure the slots
    /// say: the host could not say, or it failed to build.</summary>
    private sealed record Presence(bool Found, string? Failure);

    /// <summary>A base image that failed to build, when, and the problem the slots say.</summary>
    private sealed record BaseFailure(string Image, DateTimeOffset At, string Problem);

    /// <summary>A try at removing the old base images: for which, keeping which, and when.</summary>
    private sealed record CleanTry(string Image, string Kept, DateTimeOffset At);
}