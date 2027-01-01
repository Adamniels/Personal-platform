using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>A worker the host runs, as the labels it was started with say.</summary>
/// <param name="Slot">The slot it was started for.</param>
/// <param name="Name">Its name on the host, which removing it names.</param>
/// <param name="State">The host's state of it, such as <c>running</c>, <c>exited</c> or
/// <c>restarting</c>.</param>
/// <param name="RecipeVersion">The recipe it was built from; null for a setup worker, which runs
/// the base image itself.</param>
/// <param name="BaseImage">The base image it runs on.</param>
/// <param name="MemoryGb">The memory it was started with, in whole gigabytes; null for one started
/// before the program labelled it, which is then not the slot's.</param>
/// <param name="TrialImage">For a trial's worker, the image built for it alone, which is removed
/// once the worker is; null for any other.</param>
internal sealed record HostedWorker(Guid Slot, string Name, string State, string? RecipeVersion, string BaseImage, int? MemoryGb = null, string? TrialImage = null)
{
    /// <summary>The state of a worker that runs.</summary>
    public const string Running = "running";

    /// <summary>Whether it has stopped for good or keeps failing, so it is removed and started
    /// again with a new key: exited, dead, restarting, or created and never started.</summary>
    public bool Dead => State is "exited" or "dead" or "restarting" or "created";
}

/// <summary>A Tailscale node the host runs beside a copy, as its labels say.</summary>
/// <param name="Slot">The copy's try slot.</param>
/// <param name="Name">Its name on the host.</param>
/// <param name="State">The host's state of it.</param>
internal sealed record HostedNode(Guid Slot, string Name, string State)
{
    /// <summary>Whether it stopped, or keeps failing: exited, dead, restarting, or created and
    /// never started.</summary>
    public bool Dead => State is "exited" or "dead" or "restarting" or "created";
}

/// <summary>What starting a slot's worker came to.</summary>
internal abstract record StartOutcome
{
    private StartOutcome()
    {
    }

    /// <summary>The worker was started; the next list says whether it runs.</summary>
    public sealed record Started : StartOutcome;

    /// <summary>It was not started: <paramref name="State"/>, <see cref="SlotStates.Waiting"/> for
    /// something outside it that comes by itself, or <see cref="SlotStates.Failed"/>, and why, for
    /// the owner. <paramref name="RecipeFailure"/> is set only for a trial whose recipe itself
    /// failed, its build exiting with an error or Dev flow refusing it: the build's longer end, or
    /// the refusal, which ends the trial failed. Every other failure, such as a container in the
    /// way or Docker failing to start the worker, says nothing of the recipe and leaves it
    /// null.</summary>
    public sealed record Problem(string State, string Text, string? RecipeFailure = null) : StartOutcome;
}

/// <summary>What removing the old base images came to.</summary>
/// <param name="Removed">Each removed.</param>
/// <param name="Failed">Each the host would not remove, and why, such as a container that uses it
/// and that the list before did not show.</param>
/// <param name="Done">Whether no tag of the repository is left but the current one and those
/// kept.</param>
internal sealed record OldBaseImages(IReadOnlyList<string> Removed, IReadOnlyList<(string Image, string Why)> Failed, bool Done);

/// <summary>The host could not be asked, or did not answer: why, in a line for the log.</summary>
internal sealed class HostFailedException(string reason) : Exception(reason);

/// <summary>
/// The one seam for where a worker runs: list the workers this program runs, say whether the base
/// image is there, start one for a slot with its key, remove one. <see cref="DockerWorkerHost"/>,
/// containers through <see cref="IDocker"/>, is the one implementation; part 6.1, "workers on a
/// Mac", adds a second. The <see cref="Reconciler"/> decides what to start and remove and knows
/// nothing of how. See "The machine program" in devflow/README.md.
/// </summary>
internal interface IWorkerHost
{
    /// <summary>Every worker this program started and that is still there, running or not, and no
    /// other. Throws <see cref="HostFailedException"/> when the host cannot say.</summary>
    Task<IReadOnlyList<HostedWorker>> Workers(CancellationToken cancellationToken);

    /// <summary>Whether <paramref name="image"/>, the base image every worker runs on, is on the
    /// machine. Throws <see cref="HostFailedException"/> when the host cannot say.</summary>
    Task<bool> HasBaseImage(string image, CancellationToken cancellationToken);

    /// <summary>Starts the worker of <paramref name="slot"/> on <paramref name="baseImage"/>, with
    /// <paramref name="key"/>, the slot's key just minted, calling <paramref name="building"/>
    /// when it begins a build that takes a while. Never throws for the host: a failure is a
    /// <see cref="StartOutcome.Problem"/>.</summary>
    Task<StartOutcome> Start(MachineSlot slot, string baseImage, string key, Action building, CancellationToken cancellationToken);

    /// <summary>Builds the image the worker of <paramref name="slot"/> runs on
    /// <paramref name="baseImage"/>, ahead of starting it, while the slot's old worker may still
    /// hold a run, so its key is neither needed nor replaced; calls <paramref name="building"/>
    /// when the build takes a while. Null once the image is there, built now or before; nothing
    /// for a setup slot, which runs the base image itself. Never throws for the host: a failure is
    /// a <see cref="StartOutcome.Problem"/>.</summary>
    Task<StartOutcome.Problem?> Build(MachineSlot slot, string baseImage, Action building, CancellationToken cancellationToken);

    /// <summary>Builds the base image <paramref name="image"/> from <paramref name="context"/>, its
    /// build context as Dev flow serves it, a gzipped tarball holding
    /// <see cref="MachineApi.BaseContextDockerfile"/>. Null once it is built, else why it failed:
    /// the build's last lines. Never throws for the host.</summary>
    Task<string?> BuildBaseImage(string image, ReadOnlyMemory<byte> context, CancellationToken cancellationToken);

    /// <summary>Removes every other tag of the repository of <paramref name="image"/>, the base image
    /// every worker runs on now, that no container uses and that is not in <paramref name="kept"/>,
    /// the base images the program's workers run on: a base image of a release before. Nothing for
    /// an image named with no tag. Throws <see cref="HostFailedException"/> when the host cannot
    /// list them.</summary>
    Task<OldBaseImages> RemoveOldBaseImages(string image, IReadOnlySet<string> kept, CancellationToken cancellationToken);

    /// <summary>Removes every image of the project <paramref name="projectName"/>'s workers that
    /// no container uses, after one of them was replaced; never the base image. Throws
    /// <see cref="HostFailedException"/> when it could not.</summary>
    Task RemoveUnusedImages(string projectName, CancellationToken cancellationToken);

    /// <summary>Removes the image <paramref name="image"/>, never by force, so one a container uses
    /// stays: a trial's, once its worker is gone. Throws <see cref="HostFailedException"/> when it
    /// could not.</summary>
    Task RemoveImage(string image, CancellationToken cancellationToken);

    /// <summary>Removes <paramref name="worker"/>, running or not. Throws
    /// <see cref="HostFailedException"/> when it could not.</summary>
    Task Remove(HostedWorker worker, CancellationToken cancellationToken);

    /// <summary>Every Tailscale node this program started beside a copy and that is still there,
    /// running or not. Throws <see cref="HostFailedException"/> when the host cannot say.</summary>
    Task<IReadOnlyList<HostedNode>> Nodes(CancellationToken cancellationToken);

    /// <summary>Starts the Tailscale node beside the worker of the try slot <paramref name="slot"/>,
    /// with <paramref name="key"/>, the key and the url it serves. Never throws for the host: a
    /// failure is a <see cref="StartOutcome.Problem"/>.</summary>
    Task<StartOutcome> StartNode(MachineSlot slot, TailscaleKeyAnswer key, CancellationToken cancellationToken);

    /// <summary>The address <paramref name="node"/> answers, once it has a name; null before, and
    /// when it cannot be asked.</summary>
    Task<string?> NodeAddress(HostedNode node, CancellationToken cancellationToken);

    /// <summary>Whether <paramref name="copy"/>'s container started after <paramref name="node"/>
    /// did, so the node is in the network the copy had before, where nothing answers now; false
    /// when the host cannot say.</summary>
    Task<bool> NodeBehind(HostedNode node, HostedWorker copy, CancellationToken cancellationToken);

    /// <summary>The last lines <paramref name="node"/> wrote, as they are; empty when none.</summary>
    Task<string> NodeLines(HostedNode node, CancellationToken cancellationToken);

    /// <summary>Removes <paramref name="node"/>, running or not, and never its state's volume. Throws
    /// <see cref="HostFailedException"/> when it could not.</summary>
    Task RemoveNode(HostedNode node, CancellationToken cancellationToken);
}

/// <summary>Where the program reports that a trial's image failed to build: Dev flow's
/// <see cref="MachineApi.TrialBuildFailedPath"/>, through <see cref="MachineClient"/>.</summary>
internal interface ITrialReports
{
    /// <summary>Reports that the image of <paramref name="trialId"/> failed to build, for
    /// <paramref name="output"/>. Never throws for Dev flow being away.</summary>
    Task<Answer> TrialBuildFailed(Guid trialId, string output, CancellationToken cancellationToken);

    /// <summary>Reports that the Tailscale node beside the copy <paramref name="copyId"/> failed, for
    /// <paramref name="reason"/>, at <see cref="MachineApi.CopyNodeFailedPath"/>. Never throws for Dev
    /// flow being away.</summary>
    Task<Answer> CopyNodeFailed(Guid copyId, string reason, CancellationToken cancellationToken);

    /// <summary>Reports that the image of the copy <paramref name="copyId"/> failed to build, for
    /// <paramref name="output"/>, at <see cref="MachineApi.CopyBuildFailedPath"/>. Never throws for
    /// Dev flow being away.</summary>
    Task<Answer> CopyBuildFailed(Guid copyId, string output, CancellationToken cancellationToken);
}

/// <summary>Where the program gets a slot's key, each time it starts the slot's worker: Dev flow's
/// <see cref="MachineApi.SlotKeyPath"/>, through <see cref="MachineClient"/>.</summary>
internal interface ISlotKeys
{
    /// <summary>A new key for <paramref name="slotId"/>, answered as a
    /// <see cref="SlotKeyAnswer"/>, which replaces the slot's last.</summary>
    Task<Answer> NewKey(Guid slotId, CancellationToken cancellationToken);

    /// <summary>The Tailscale key for the node beside the copy on the try slot
    /// <paramref name="slotId"/>, at <see cref="MachineApi.SlotTailscalePath"/>, answered as a
    /// <see cref="TailscaleKeyAnswer"/>; <c>409</c> when the owner gave none.</summary>
    Task<Answer> TailscaleKey(Guid slotId, CancellationToken cancellationToken);
}