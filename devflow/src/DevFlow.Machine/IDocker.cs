namespace DevFlow.Machine;

/// <summary>What Docker on the machine is doing, as <c>hello</c> reports it.</summary>
/// <param name="Docker"><see cref="DockerState.Running"/>, or why Docker is not, 1 to 255
/// characters.</param>
/// <param name="MemoryBytes">The memory Docker has, its <c>MemTotal</c>; null when it is not
/// running.</param>
internal sealed record DockerState(string Docker, long? MemoryBytes)
{
    public const string Running = "running";
}

/// <summary>A container of the program's own, as its labels say.</summary>
/// <param name="Slot">The slot it was started for, <see cref="DockerLabels.Slot"/>.</param>
/// <param name="Name">Its name, such as <c>devflow-fodr-1</c>.</param>
/// <param name="State">Docker's state of it, such as <c>running</c> or <c>exited</c>.</param>
/// <param name="RecipeVersion">The recipe it was built from, <see cref="DockerLabels.RecipeVersion"/>;
/// null for a setup worker, which runs the base image itself.</param>
/// <param name="BaseImage">The base image it runs on, <see cref="DockerLabels.BaseImage"/>.</param>
/// <param name="MemoryGb">The memory it was started with in whole gigabytes,
/// <see cref="DockerLabels.MemoryGb"/>; null when it has no such label, or one that is no
/// number.</param>
/// <param name="TrialImage">For a trial's worker, the image built for it alone,
/// <see cref="DockerLabels.TrialImage"/>, removed with it; null for any other.</param>
internal sealed record DockerContainer(Guid Slot, string Name, string State, string? RecipeVersion, string BaseImage, int? MemoryGb = null, string? TrialImage = null);

/// <summary>A Tailscale node of the program's own, beside a copy, as its labels say.</summary>
/// <param name="Slot">The copy's slot, <see cref="DockerLabels.NodeFor"/>.</param>
/// <param name="Name">Its name, such as <c>devflow-fodr-try-tailscale</c>.</param>
/// <param name="State">Docker's state of it.</param>
internal sealed record DockerNode(Guid Slot, string Name, string State);

/// <summary>Docker could not be asked, or did not answer: why, in a line for the log; and for a
/// build that failed, its longer end, <paramref name="output"/>, which a trial keeps.</summary>
internal sealed class DockerFailedException(string reason, string? output = null) : Exception(reason)
{
    /// <summary>A build's last <see cref="Protocol.TrialBuildFailedRequest.Lines"/> lines, or
    /// null for any other failure.</summary>
    public string? Output { get; } = output;
}

/// <summary>
/// The labels the program puts on every container it starts, and the only containers it ever
/// lists or touches: those with <see cref="Managed"/> <c>true</c>. Every other container on the
/// machine is the owner's, and left alone.
/// </summary>
internal static class DockerLabels
{
    public const string Managed = "devflow.managed";
    public const string Slot = "devflow.slot";
    public const string RecipeVersion = "devflow.recipe_version";
    public const string BaseImage = "devflow.base_image";
    public const string MemoryGb = "devflow.memory_gb";

    /// <summary>On a trial's worker, the image built for that trial alone, which goes with it.</summary>
    public const string TrialImage = "devflow.trial_image";

    /// <summary>On the Tailscale node beside a copy, the copy's slot. A node has no
    /// <see cref="Slot"/> label, so it is never taken for a worker.</summary>
    public const string NodeFor = "devflow.node_for";

    /// <summary>The recipe label's value for a setup worker, which runs the base image itself and
    /// so was built from no recipe.</summary>
    public const string NoRecipe = "none";
}

/// <summary>
/// The one seam between the program and Docker: one method per thing the program asks it.
/// <see cref="DockerCli"/> runs the <c>docker</c> command; the tests run it against a fake
/// <c>docker</c>. <see cref="DockerWorkerHost"/> builds and starts workers through it. See "The
/// machine program" in devflow/README.md.
/// </summary>
internal interface IDocker
{
    /// <summary>Whether Docker runs, and its memory. Never throws for Docker: a Docker that is not
    /// running, or not installed, is a <see cref="DockerState"/> saying why.</summary>
    Task<DockerState> Info(CancellationToken cancellationToken);

    /// <summary>Every container labelled <see cref="DockerLabels.Managed"/> <c>true</c>, running
    /// or not, and no other. Throws <see cref="DockerFailedException"/> when Docker cannot
    /// say.</summary>
    Task<IReadOnlyList<DockerContainer>> Containers(CancellationToken cancellationToken);

    /// <summary>Every Tailscale node labelled <see cref="DockerLabels.Managed"/> <c>true</c> with a
    /// <see cref="DockerLabels.NodeFor"/>, running or not, and no other container. Throws
    /// <see cref="DockerFailedException"/> when Docker cannot say.</summary>
    Task<IReadOnlyList<DockerNode>> Nodes(CancellationToken cancellationToken);

    /// <summary>Pulls <paramref name="image"/>, for at most <see cref="DockerCli.BuildLimit"/>.
    /// Throws <see cref="DockerFailedException"/> with why when it fails.</summary>
    Task Pull(string image, CancellationToken cancellationToken);

    /// <summary>Runs <paramref name="command"/> in the running container <paramref name="name"/>:
    /// what it printed, or null when it, or docker, failed.</summary>
    Task<string?> Exec(string name, IReadOnlyList<string> command, CancellationToken cancellationToken);

    /// <summary>The last <paramref name="lines"/> lines the container <paramref name="name"/>
    /// wrote, its output and its errors; empty when there are none or Docker cannot say.</summary>
    Task<string> Logs(string name, int lines, CancellationToken cancellationToken);

    /// <summary>Whether the image <paramref name="image"/> is on the machine. Throws
    /// <see cref="DockerFailedException"/> when Docker cannot say.</summary>
    Task<bool> ImageExists(string image, CancellationToken cancellationToken);

    /// <summary>Builds <paramref name="recipe"/>, a Dockerfile, from standard input with no
    /// context, as <paramref name="tag"/>, with <paramref name="buildArgs"/>. Throws
    /// <see cref="DockerFailedException"/> with why when it fails: the last
    /// <see cref="DockerCli.BuildLines"/> lines it wrote, at most a slot's problem.</summary>
    Task Build(string tag, IReadOnlyList<KeyValuePair<string, string>> buildArgs, string recipe, CancellationToken cancellationToken);

    /// <summary>Builds <paramref name="dockerfile"/>, a path inside <paramref name="context"/>, a
    /// gzipped tarball given on standard input, as <paramref name="tag"/>. Throws
    /// <see cref="DockerFailedException"/> with why when it fails: the last
    /// <see cref="DockerCli.BuildLines"/> lines it wrote, at most a slot's problem.</summary>
    Task BuildContext(string tag, string dockerfile, ReadOnlyMemory<byte> context, CancellationToken cancellationToken);

    /// <summary>Every tag of <paramref name="repository"/>, such as
    /// <c>devflow-fodr:0123456789ab-9ed505509bcb</c>, and no image of another repository, nor one
    /// without a tag. Throws <see cref="DockerFailedException"/> when Docker cannot say.</summary>
    Task<IReadOnlyList<string>> Images(string repository, CancellationToken cancellationToken);

    /// <summary>The image of every container on the machine, running or not, the owner's too, as
    /// it was named when it was started. Throws <see cref="DockerFailedException"/> when Docker
    /// cannot say.</summary>
    Task<IReadOnlySet<string>> ImagesInUse(CancellationToken cancellationToken);

    /// <summary>Removes the tag <paramref name="image"/>, never by force, so Docker refuses one a
    /// container uses; one already gone is no failure. Throws
    /// <see cref="DockerFailedException"/> with why when it fails.</summary>
    Task RemoveImage(string image, CancellationToken cancellationToken);

    /// <summary>The labels of the container named <paramref name="name"/>, anyone's, or null when
    /// there is none. Throws <see cref="DockerFailedException"/> when Docker cannot say.</summary>
    Task<IReadOnlyDictionary<string, string>?> Labels(string name, CancellationToken cancellationToken);

    /// <summary>When the container named <paramref name="name"/> last started, as Docker says, or
    /// null when there is none or it never started. Throws <see cref="DockerFailedException"/> when
    /// Docker cannot say.</summary>
    Task<DateTimeOffset?> StartedAt(string name, CancellationToken cancellationToken);

    /// <summary><c>docker run</c> with <paramref name="arguments"/>, the <c>docker</c> process
    /// started with <paramref name="environment"/> added to its own, so a value given as
    /// <c>-e NAME</c> is read from there and is in no argument. Throws
    /// <see cref="DockerFailedException"/> with why when it fails.</summary>
    Task Run(IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken);

    /// <summary>Removes the container named <paramref name="name"/>, stopping it first if it runs;
    /// one already gone is no failure. Throws <see cref="DockerFailedException"/> with why when it
    /// fails.</summary>
    Task Remove(string name, CancellationToken cancellationToken);
}