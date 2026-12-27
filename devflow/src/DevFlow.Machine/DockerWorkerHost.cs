using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>
/// The worker host over Docker, through <see cref="IDocker"/>, the one implementation of
/// <see cref="IWorkerHost"/>. A worker slot's recipe is fetched with the slot's key and built FROM
/// the base image, from standard input with no context, as
/// <c>devflow-&lt;project&gt;:&lt;first 12 of its version&gt;-&lt;first 12 of the base's
/// SHA-256&gt;</c>, skipped when that tag exists, so every slot of one version and base shares one
/// build; ahead of a replacement, <see cref="Build"/> fetches it with the machine's key instead, so
/// the old worker keeps its own. A setup slot builds nothing and runs the base image itself. A trial
/// slot's recipe is fetched with its key at its trial's commit and built the same way, always, as
/// <c>devflow/&lt;project&gt;:trial-&lt;first 12 of the commit&gt;</c>, an image of that trial
/// alone, named on its container by <see cref="DockerLabels.TrialImage"/> so it is removed with
/// it. Each worker is started labelled as the program's, with its slot's memory, restarted by
/// Docker unless stopped, able to reach the machine as <c>host.docker.internal</c>, and with its key
/// only in the <c>docker</c> process's environment, never in an argument or a file. A container of
/// its name that the program did not start, or started for another slot, is never removed: the
/// slot's problem says it is in the way. See "The machine program" in devflow/README.md.
/// </summary>
/// <param name="devFlow">Where the recipe is fetched, with the slot's key.</param>
/// <param name="workerUrl">The address the worker calls Dev flow at, <see cref="WorkerUrl"/>.</param>
internal sealed class DockerWorkerHost(IDocker docker, MachineClient devFlow, string workerUrl) : IWorkerHost
{
    /// <summary>The variable the worker reads its key from, which <c>docker run</c> is given by
    /// name alone.</summary>
    public const string KeyVariable = "DEVFLOW_PROJECT_KEY";

    /// <summary>Where a copy's worker finds its build cache, the agent's <c>DEVFLOW_CACHE_DIR</c>, which
    /// the base image makes the agent's, so a new volume mounted there is the agent's too.</summary>
    public const string CacheFolder = "/home/agent/.cache/devflow";

    /// <summary>The volume a project's copies keep their build cache in, <c>devflow-&lt;project&gt;-try-cache</c>.</summary>
    public static string CacheVolume(string projectName) => $"devflow-{projectName}-try-cache";

    /// <summary>The worker's image tag carries this many characters of its recipe's version.</summary>
    private const int VersionInTag = 12;

    public async Task<IReadOnlyList<HostedWorker>> Workers(CancellationToken cancellationToken)
    {
        try
        {
            return [.. (await docker.Containers(cancellationToken)).Select(container =>
                new HostedWorker(container.Slot, container.Name, container.State, container.RecipeVersion, container.BaseImage, container.MemoryGb, container.TrialImage))];
        }
        catch (DockerFailedException e)
        {
            throw new HostFailedException(e.Message);
        }
    }

    public async Task<bool> HasBaseImage(string image, CancellationToken cancellationToken)
    {
        try
        {
            return await docker.ImageExists(image, cancellationToken);
        }
        catch (DockerFailedException e)
        {
            throw new HostFailedException(e.Message);
        }
    }

    public async Task<StartOutcome> Start(MachineSlot slot, string baseImage, string key, Action building, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(building);
        var setup = slot.Kind == "setup";
        // A copy's worker is built as a trial's is, from the recipe at its commit, into an image of
        // its own removed with it.
        var copy = slot.Kind == "try";
        var trial = slot.Kind == "trial" || copy;
        var name = setup ? $"devflow-{slot.ProjectName}-setup"
            : trial ? $"devflow-{slot.ProjectName}-{slot.Kind}"
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"devflow-{slot.ProjectName}-{slot.Number}");
        try
        {
            // First what is in the way, so nothing is built for a worker that cannot start.
            if (await docker.Labels(name, cancellationToken) is { } labels)
            {
                if (labels.GetValueOrDefault(DockerLabels.Managed) != "true")
                {
                    return new StartOutcome.Problem(SlotStates.Failed, $"A container named {name} that Dev flow did not start is in the way");
                }

                // Another slot's worker, such as a project of the same name's on this machine: the
                // reconcile rules for its own slot decide when it goes, which leave a busy slot's
                // worker to finish, so it is never removed for this one. One whose slot Dev flow no
                // longer lists is removed by the next reconcile, and this slot starts after it.
                if (labels.GetValueOrDefault(DockerLabels.Slot) is { Length: > 0 } owner
                    && !string.Equals(owner, slot.Id.ToString("D"), StringComparison.OrdinalIgnoreCase))
                {
                    return new StartOutcome.Problem(SlotStates.Failed, $"A container named {name} that Dev flow started for another slot is in the way");
                }

                // This slot's own, left by its last worker, or the program's without a slot's label.
                await docker.Remove(name, cancellationToken);
            }

            string image;
            string version;
            if (setup)
            {
                image = baseImage;
                version = DockerLabels.NoRecipe;
            }
            else if (trial)
            {
                if (slot.RecipeVersion is not { } commit)
                {
                    // A trial slot no trial wants, or a try slot with no copy, is not wanted, so this is
                    // not reached; said all the same.
                    return new StartOutcome.Problem(SlotStates.Waiting, copy ? "Dev flow named no copy for the slot" : "Dev flow named no trial for the slot");
                }

                switch (await TrialImage(slot, baseImage, await devFlow.Recipe(key, cancellationToken, commit), building, cancellationToken))
                {
                    case ImageOutcome.Built { Image: var built, Version: var read }:
                        image = built;
                        version = read;
                        break;
                    case ImageOutcome.Unbuilt { Problem: var problem }:
                        return problem;
                    default:
                        throw new InvalidOperationException("an image outcome that is not one of the two");
                }
            }
            else
            {
                switch (await Image(slot, baseImage, await devFlow.Recipe(key, cancellationToken), building, cancellationToken))
                {
                    case ImageOutcome.Built { Image: var built, Version: var read }:
                        image = built;
                        version = read;
                        break;
                    case ImageOutcome.Unbuilt { Problem: var problem }:
                        return problem;
                    default:
                        throw new InvalidOperationException("an image outcome that is not one of the two");
                }
            }

            List<string> arguments =
            [
                "-d", "--name", name,
                "--label", $"{DockerLabels.Managed}=true",
                "--label", $"{DockerLabels.Slot}={slot.Id:D}",
                "--label", $"{DockerLabels.RecipeVersion}={version}",
                "--label", $"{DockerLabels.BaseImage}={baseImage}",
                "--label", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{DockerLabels.MemoryGb}={slot.MemoryGb}"),
                "--restart", "unless-stopped",
                "--memory", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{slot.MemoryGb}g"),
                // Docker's default /dev/shm is 64 MB, and Chromium, in a project's e2e tests and in the
                // worker's pictures, crashes when it fills. A ceiling, not a reservation: its pages count
                // against --memory only as they are used. Never --ipc=host, which would share the IPC
                // namespace of Docker's VM with every other container there.
                "--shm-size", "1g",
                "--add-host", $"{WorkerUrl.DockerHost}:host-gateway",
                "-e", $"DEVFLOW_URL={workerUrl}",
                "-e", KeyVariable,
            ];
            if (setup)
            {
                // Not set by an image built FROM the base, so said here: hello reports it.
                arguments.AddRange(["-e", $"DEVFLOW_BASE_IMAGE={baseImage}"]);
            }

            if (trial)
            {
                // The trial's own image, removed with its worker.
                arguments.InsertRange(arguments.IndexOf("--restart"), ["--label", $"{DockerLabels.TrialImage}={image}"]);
            }

            if (copy)
            {
                // The project's build cache for its copies, a volume of its own kept from one copy to
                // the next, as DEVFLOW_CACHE_DIR; never given to a worker that builds cards, since code
                // nobody has approved writes to it.
                arguments.InsertRange(arguments.IndexOf("--restart"), ["--volume", $"{CacheVolume(slot.ProjectName)}:{CacheFolder}"]);
            }

            arguments.Add(image);
            try
            {
                await docker.Run(arguments, new Dictionary<string, string> { [KeyVariable] = key }, cancellationToken);
            }
            catch (DockerFailedException) when (trial)
            {
                // A trial's image is of that trial alone and no container names it, so it goes now
                // rather than be left behind; the next try builds it again.
                await RemoveTrialImage(image, cancellationToken);
                throw;
            }

            return new StartOutcome.Started();
        }
        catch (DockerFailedException e)
        {
            // Not the recipe's failure, which TrialImage answers itself: a trial is tried again.
            return new StartOutcome.Problem(SlotStates.Failed, e.Message);
        }
    }

    public async Task<StartOutcome.Problem?> Build(MachineSlot slot, string baseImage, Action building, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(building);
        // A setup slot runs the base image itself, and a trial's image is built when its worker
        // starts, being of that trial alone.
        if (slot.Kind is "setup" or "trial" or "try")
        {
            return null;
        }

        try
        {
            return await Image(slot, baseImage, await devFlow.SlotRecipe(slot.Id, cancellationToken), building, cancellationToken) is ImageOutcome.Unbuilt { Problem: var problem }
                ? problem
                : null;
        }
        catch (DockerFailedException e)
        {
            return new StartOutcome.Problem(SlotStates.Failed, e.Message);
        }
    }

    /// <summary>The image of a worker slot, <c>devflow-&lt;project&gt;:&lt;first 12 of the
    /// version&gt;-&lt;first 12 of the SHA-256 of the base image's name&gt;</c>, built from
    /// <paramref name="answer"/> FROM <paramref name="baseImage"/> unless that tag is there: a
    /// <see cref="ImageOutcome.Built"/>, or the problem that kept it from being one. The base is in the tag, so
    /// a new base image builds a new image even of the same recipe, and the old one stays its
    /// own tag, for <see cref="RemoveUnusedImages"/> to find. Throws
    /// <see cref="DockerFailedException"/> when Docker fails.</summary>
    private async Task<ImageOutcome> Image(MachineSlot slot, string baseImage, RecipeAnswer answer, Action building, CancellationToken cancellationToken)
    {
        switch (answer)
        {
            case RecipeAnswer.Found { Recipe: var recipe, Version: var version }:
                var image = $"{Repository(slot.ProjectName)}:{version[..VersionInTag]}-{BaseInTag(baseImage)}";
                if (!await docker.ImageExists(image, cancellationToken))
                {
                    building();
                    await docker.Build(image, [new("DEVFLOW_BASE", baseImage), new("DEVFLOW_RECIPE_VERSION", version)], recipe, cancellationToken);
                }

                return new ImageOutcome.Built(image, version);
            case RecipeAnswer.Refused { Detail: var detail }:
                return new ImageOutcome.Unbuilt(new StartOutcome.Problem(SlotStates.Failed, detail));
            case RecipeAnswer.NotNow { Detail: var detail }:
                return new ImageOutcome.Unbuilt(new StartOutcome.Problem(SlotStates.Waiting, detail));
            default:
                throw new InvalidOperationException("a recipe answer that is not one of the three");
        }
    }

    /// <summary>
    /// A trial's image, <c>devflow/&lt;project&gt;:trial-&lt;first 12 of the commit&gt;</c>, built
    /// from <paramref name="answer"/>, the recipe at the trial's commit, FROM
    /// <paramref name="baseImage"/>, with the same build as a worker's, every time: it is that
    /// trial's alone and removed with its worker, so one left by a removal that failed is never
    /// taken for it. Apart from the project's workers' repository, so their clean up never meets
    /// it. A build that ran and exited with an error, or a recipe Dev flow refused, is the recipe's
    /// failure, a problem with <see cref="StartOutcome.Problem.RecipeFailure"/>. Throws
    /// <see cref="DockerFailedException"/> when Docker fails otherwise, such as not answering
    /// within its limit, which says nothing of the recipe.
    /// </summary>
    private async Task<ImageOutcome> TrialImage(MachineSlot slot, string baseImage, RecipeAnswer answer, Action building, CancellationToken cancellationToken)
    {
        switch (answer)
        {
            case RecipeAnswer.Found { Recipe: var recipe, Version: var version }:
                var image = $"devflow/{slot.ProjectName}:{slot.Kind}-{version[..VersionInTag]}";
                building();
                try
                {
                    await docker.Build(image, [new("DEVFLOW_BASE", baseImage), new("DEVFLOW_RECIPE_VERSION", version)], recipe, cancellationToken);
                }
                catch (DockerFailedException e) when (e.Output is { } lines)
                {
                    // Only a build that ran and exited with an error carries its lines.
                    return new ImageOutcome.Unbuilt(new StartOutcome.Problem(SlotStates.Failed, e.Message, lines));
                }

                return new ImageOutcome.Built(image, version);
            case RecipeAnswer.Refused { Detail: var detail }:
                return new ImageOutcome.Unbuilt(new StartOutcome.Problem(SlotStates.Failed, detail, detail));
            case RecipeAnswer.NotNow { Detail: var detail }:
                return new ImageOutcome.Unbuilt(new StartOutcome.Problem(SlotStates.Waiting, detail));
            default:
                throw new InvalidOperationException("a recipe answer that is not one of the three");
        }
    }

    /// <summary>The repository every image of <paramref name="projectName"/>'s workers is tagged
    /// in.</summary>
    private static string Repository(string projectName) => $"devflow-{projectName}";

    /// <summary>The base image in a worker's tag: the first 12 of the SHA-256 of its name, in
    /// lowercase hex, since a name holds characters no tag may.</summary>
    private static string BaseInTag(string baseImage) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(baseImage)))[..VersionInTag];

    /// <summary>What making sure of a worker's image came to.</summary>
    private abstract record ImageOutcome
    {
        private ImageOutcome()
        {
        }

        /// <summary>The image is there, built from the recipe at <paramref name="Version"/>.</summary>
        public sealed record Built(string Image, string Version) : ImageOutcome;

        /// <summary>It is not, for <paramref name="Problem"/>.</summary>
        public sealed record Unbuilt(StartOutcome.Problem Problem) : ImageOutcome;
    }

    public async Task RemoveUnusedImages(string projectName, CancellationToken cancellationToken)
    {
        try
        {
            // The images first, then what the containers use, so one that came into use between
            // the two lists is kept.
            var images = await docker.Images(Repository(projectName), cancellationToken);
            var used = await docker.ImagesInUse(cancellationToken);
            foreach (var image in images)
            {
                if (!used.Contains(image))
                {
                    await docker.RemoveImage(image, cancellationToken);
                }
            }
        }
        catch (DockerFailedException e)
        {
            throw new HostFailedException(e.Message);
        }
    }

    public async Task<string?> BuildBaseImage(string image, ReadOnlyMemory<byte> context, CancellationToken cancellationToken)
    {
        try
        {
            await docker.BuildContext(image, MachineApi.BaseContextDockerfile, context, cancellationToken);
            return null;
        }
        catch (DockerFailedException e)
        {
            return e.Message;
        }
    }

    public async Task<OldBaseImages> RemoveOldBaseImages(string image, IReadOnlySet<string> kept, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(kept);

        // The repository is what comes before the tag: a colon after the last slash, so a
        // registry's port is never taken for one. One named by digest, or with no tag, has none.
        var colon = image.LastIndexOf(':');
        if (colon <= image.LastIndexOf('/') || image.Contains('@', StringComparison.Ordinal))
        {
            return new OldBaseImages([], [], Done: true);
        }

        try
        {
            // The images first, then what the containers use, so one that came into use between
            // the two lists is kept.
            var tags = await docker.Images(image[..colon], cancellationToken);
            var used = await docker.ImagesInUse(cancellationToken);
            var removed = new List<string>();
            var failed = new List<(string, string)>();
            foreach (var tag in tags.Where(tag => tag != image && !kept.Contains(tag) && !used.Contains(tag)))
            {
                try
                {
                    await docker.RemoveImage(tag, cancellationToken);
                    removed.Add(tag);
                }
                catch (DockerFailedException e)
                {
                    failed.Add((tag, e.Message));
                }
            }

            return new OldBaseImages(removed, failed, Done: tags.All(tag => tag == image || removed.Contains(tag)));
        }
        catch (DockerFailedException e)
        {
            throw new HostFailedException(e.Message);
        }
    }

    public async Task RemoveImage(string image, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        try
        {
            await docker.RemoveImage(image, cancellationToken);
        }
        catch (DockerFailedException e)
        {
            throw new HostFailedException(e.Message);
        }
    }

    /// <summary>Removes a trial's image whose worker did not start, never by force. One Docker
    /// keeps is left: the trial's next try builds the same tag again, and the start's own failure
    /// is what the slot reports.</summary>
    private async Task RemoveTrialImage(string image, CancellationToken cancellationToken)
    {
        try
        {
            await docker.RemoveImage(image, cancellationToken);
        }
        catch (DockerFailedException)
        {
            // Said by the start's failure, which is the slot's problem.
        }
    }

    public async Task Remove(HostedWorker worker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(worker);
        try
        {
            await docker.Remove(worker.Name, cancellationToken);
        }
        catch (DockerFailedException e)
        {
            throw new HostFailedException(e.Message);
        }
    }
}