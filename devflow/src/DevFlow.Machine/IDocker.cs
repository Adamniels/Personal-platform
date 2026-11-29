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
/// <param name="State">Docker's state of it, such as <c>running</c> or <c>exited</c>.</param>
/// <param name="RecipeVersion">The recipe it was built from, <see cref="DockerLabels.RecipeVersion"/>;
/// null for a setup worker, which runs the base image itself.</param>
/// <param name="BaseImage">The base image it runs on, <see cref="DockerLabels.BaseImage"/>.</param>
internal sealed record DockerContainer(Guid Slot, string State, string? RecipeVersion, string BaseImage);

/// <summary>Docker could not be asked, or did not answer: why, in a line for the log.</summary>
internal sealed class DockerFailedException(string reason) : Exception(reason);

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
}

/// <summary>
/// The one seam between the program and Docker: one method per thing the program asks it.
/// <see cref="DockerCli"/> runs the <c>docker</c> command; the tests run it against a fake
/// <c>docker</c>. Starting and stopping workers are added here by the slices that need them. See
/// "The machine program" in devflow/README.md.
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
}