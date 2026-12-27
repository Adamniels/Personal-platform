using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace DevFlow.Machine;

/// <summary>
/// The docker seam over the <c>docker</c> command, run as a process, never a library: the CLI is
/// there wherever Docker is, and needs no dependency. <paramref name="docker"/> is the command,
/// <c>docker</c> found on <c>PATH</c>, or a test's fake. Each call may take
/// <see cref="CallLimit"/>, since Docker that is starting can hang. See "The machine program" in
/// devflow/README.md.
/// </summary>
internal sealed class DockerCli(string docker = "docker") : IDocker
{
    /// <summary>How long one docker command may take before it is ended.</summary>
    public static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(30);

    /// <summary>How long a build may take: a recipe installs a project's tools, which can take
    /// minutes.</summary>
    public static readonly TimeSpan BuildLimit = TimeSpan.FromMinutes(30);

    /// <summary>How many of a failed build's last lines are its problem.</summary>
    public const int BuildLines = 20;

    /// <summary>The most Dev flow keeps of a reason, as its checks say.</summary>
    private const int MaxReason = 255;

    private const string NotFound = "docker was not found on PATH";

    private static readonly IReadOnlyDictionary<string, string> NoEnvironment = new Dictionary<string, string>();

    public async Task<DockerState> Info(CancellationToken cancellationToken)
    {
        Outcome outcome;
        try
        {
            outcome = await Run(["info", "--format", "{{json .}}"], cancellationToken);
        }
        catch (DockerFailedException e)
        {
            return new DockerState(e.Message, null);
        }

        // docker prints the client's half and the server's errors even when it exits 1.
        JsonElement? info = null;
        try
        {
            using var parsed = JsonDocument.Parse(outcome.Stdout);
            info = parsed.RootElement.Clone();
        }
        catch (JsonException)
        {
            // Not JSON, so its standard error says why.
        }

        if (info is { ValueKind: JsonValueKind.Object } root
            && root.TryGetProperty("ServerErrors", out var errors) && errors.ValueKind == JsonValueKind.Array
            && errors.EnumerateArray().Select(error => error.ToString()).FirstOrDefault(error => !string.IsNullOrWhiteSpace(error)) is { } serverError)
        {
            return new DockerState(Reason(serverError), null);
        }

        if (outcome.ExitCode != 0 || info is not { ValueKind: JsonValueKind.Object } answer)
        {
            return new DockerState(Reason(outcome.Problem("docker info")), null);
        }

        var memory = answer.TryGetProperty("MemTotal", out var total) && total.ValueKind == JsonValueKind.Number && total.TryGetInt64(out var bytes) && bytes > 0
            ? bytes
            : (long?)null;
        return new DockerState(DockerState.Running, memory);
    }

    public async Task<IReadOnlyList<DockerContainer>> Containers(CancellationToken cancellationToken)
    {
        var outcome = await Run(["ps", "--all", "--filter", $"label={DockerLabels.Managed}=true", "--format", "{{json .}}"], cancellationToken);
        if (outcome.ExitCode != 0)
        {
            throw new DockerFailedException(Reason(outcome.Problem("docker ps")));
        }

        var containers = new List<DockerContainer>();
        foreach (var line in outcome.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Read(line) is { } container)
            {
                containers.Add(container);
            }
        }

        return containers;
    }

    public async Task<IReadOnlyList<DockerNode>> Nodes(CancellationToken cancellationToken)
    {
        var outcome = await Run(["ps", "--all", "--filter", $"label={DockerLabels.NodeFor}", "--format", "{{json .}}"], cancellationToken);
        if (outcome.ExitCode != 0)
        {
            throw new DockerFailedException(Reason(outcome.Problem("docker ps")));
        }

        var nodes = new List<DockerNode>();
        foreach (var line in Lines(outcome.Stdout))
        {
            if (ReadNode(line) is { } node)
            {
                nodes.Add(node);
            }
        }

        return nodes;
    }

    public async Task Pull(string image, CancellationToken cancellationToken)
    {
        var outcome = await Run(["pull", image], cancellationToken, limit: BuildLimit);
        if (outcome.ExitCode != 0)
        {
            throw new DockerFailedException(Reason(outcome.Problem("docker pull")));
        }
    }

    public async Task<string?> Exec(string name, IReadOnlyList<string> command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            var outcome = await Run(["exec", name, .. command], cancellationToken);
            return outcome.ExitCode == 0 ? outcome.Stdout : null;
        }
        catch (DockerFailedException)
        {
            return null;
        }
    }

    public async Task<string> Logs(string name, int lines, CancellationToken cancellationToken)
    {
        try
        {
            // docker writes the container's output to its own and its errors to its own.
            var outcome = await Run(["logs", "--tail", lines.ToString(System.Globalization.CultureInfo.InvariantCulture), name], cancellationToken);
            return outcome.ExitCode == 0 ? (outcome.Stdout + outcome.Stderr).Trim() : "";
        }
        catch (DockerFailedException)
        {
            return "";
        }
    }

    public async Task<DateTimeOffset?> StartedAt(string name, CancellationToken cancellationToken)
    {
        var outcome = await Run(["container", "inspect", "--format", "{{.State.StartedAt}}", name], cancellationToken);
        if (outcome.ExitCode != 0)
        {
            return NoSuch(outcome, "container") ? null : throw new DockerFailedException(Reason(outcome.Problem("docker container inspect")));
        }

        return Instant(outcome.Stdout.Trim());
    }

    /// <summary>A time as Docker prints it, RFC 3339 with up to nine digits of a second, of which
    /// .NET reads seven; null for one never started, Go's zero time, or one it cannot read.</summary>
    internal static DateTimeOffset? Instant(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text, @"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,9}))?(Z|[+-]\d\d:\d\d)$");
        if (!match.Success)
        {
            return null;
        }

        var fraction = match.Groups[2].Value;
        var read = match.Groups[1].Value + (fraction.Length > 0 ? "." + fraction[..Math.Min(fraction.Length, 7)] : "") + match.Groups[3].Value;
        return DateTimeOffset.TryParse(read, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at) && at.Year > 1
            ? at
            : null;
    }

    public async Task<bool> ImageExists(string image, CancellationToken cancellationToken)
    {
        var outcome = await Run(["image", "inspect", "--format", "{{.Id}}", image], cancellationToken);
        if (outcome.ExitCode == 0)
        {
            return true;
        }

        return NoSuch(outcome, "image") ? false : throw new DockerFailedException(Reason(outcome.Problem("docker image inspect")));
    }

    public async Task Build(string tag, IReadOnlyList<KeyValuePair<string, string>> buildArgs, string recipe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(buildArgs);
        List<string> arguments = ["build"];
        foreach (var (name, value) in buildArgs)
        {
            arguments.AddRange(["--build-arg", $"{name}={value}"]);
        }

        arguments.AddRange(["-t", tag, "-"]);
        var outcome = await Run([.. arguments], cancellationToken, input: recipe, limit: BuildLimit);
        if (outcome.ExitCode != 0)
        {
            // BuildKit writes its progress to standard error and its error last: the lines before
            // it say which step failed and how. A trial keeps more of them than a slot's problem.
            throw new DockerFailedException(
                outcome.LastLines("docker build", BuildLines, DevFlow.Protocol.SlotStates.MostProblem),
                outcome.LastLines("docker build", DevFlow.Protocol.TrialBuildFailedRequest.Lines, DevFlow.Protocol.TrialBuildFailedRequest.MostOutput));
        }
    }

    public async Task BuildContext(string tag, string dockerfile, ReadOnlyMemory<byte> context, CancellationToken cancellationToken)
    {
        var outcome = await Run(["build", "-f", dockerfile, "-t", tag, "-"], cancellationToken, bytes: context, limit: BuildLimit);
        if (outcome.ExitCode != 0)
        {
            throw new DockerFailedException(outcome.LastLines("docker build", BuildLines, DevFlow.Protocol.SlotStates.MostProblem));
        }
    }

    public async Task<IReadOnlyList<string>> Images(string repository, CancellationToken cancellationToken)
    {
        var outcome = await Run(["image", "ls", "--format", "{{.Repository}}:{{.Tag}}", repository], cancellationToken);
        if (outcome.ExitCode != 0)
        {
            throw new DockerFailedException(Reason(outcome.Problem("docker image ls")));
        }

        // docker matches the repository whole; checked again, as the list of containers is.
        return [.. Lines(outcome.Stdout).Where(image => image.StartsWith(repository + ":", StringComparison.Ordinal) && !image.EndsWith(":<none>", StringComparison.Ordinal))];
    }

    public async Task<IReadOnlySet<string>> ImagesInUse(CancellationToken cancellationToken)
    {
        var outcome = await Run(["ps", "--all", "--format", "{{.Image}}"], cancellationToken);
        if (outcome.ExitCode != 0)
        {
            throw new DockerFailedException(Reason(outcome.Problem("docker ps")));
        }

        return new HashSet<string>(Lines(outcome.Stdout), StringComparer.Ordinal);
    }

    public async Task RemoveImage(string image, CancellationToken cancellationToken)
    {
        var outcome = await Run(["image", "rm", image], cancellationToken);
        if (outcome.ExitCode != 0 && !NoSuch(outcome, "image"))
        {
            throw new DockerFailedException(Reason(outcome.Problem("docker image rm")));
        }
    }

    /// <summary>The lines of <paramref name="text"/> that hold something, trimmed.</summary>
    private static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public async Task<IReadOnlyDictionary<string, string>?> Labels(string name, CancellationToken cancellationToken)
    {
        var outcome = await Run(["container", "inspect", "--format", "{{json .Config.Labels}}", name], cancellationToken);
        if (outcome.ExitCode != 0)
        {
            return NoSuch(outcome, "container") ? null : throw new DockerFailedException(Reason(outcome.Problem("docker container inspect")));
        }

        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var parsed = JsonDocument.Parse(outcome.Stdout);
            if (parsed.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var label in parsed.RootElement.EnumerateObject())
                {
                    labels[label.Name] = label.Value.ValueKind == JsonValueKind.String ? label.Value.GetString()! : label.Value.ToString();
                }
            }
        }
        catch (JsonException)
        {
            // A container with no labels prints null, or nothing that is an object: none.
        }

        return labels;
    }

    public async Task Run(IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var outcome = await Run(["run", .. arguments], cancellationToken, environment: environment);
        if (outcome.ExitCode != 0)
        {
            throw new DockerFailedException(Reason(outcome.Problem("docker run")));
        }
    }

    public async Task Remove(string name, CancellationToken cancellationToken)
    {
        var outcome = await Run(["rm", "-f", name], cancellationToken);
        if (outcome.ExitCode != 0 && !NoSuch(outcome, "container"))
        {
            throw new DockerFailedException(Reason(outcome.Problem("docker rm")));
        }
    }

    /// <summary>Whether docker failed because there is no such <paramref name="thing"/>, as it
    /// says, "No such image" or "No such container", whatever comes before it.</summary>
    private static bool NoSuch(Outcome outcome, string thing) =>
        outcome.Stderr.Contains($"No such {thing}", StringComparison.OrdinalIgnoreCase)
        || outcome.Stderr.Contains($"no such object", StringComparison.OrdinalIgnoreCase);

    /// <summary>One line of <c>docker ps --format '{{json .}}'</c> as a container of the program's
    /// own; null for one that is not, or for a line that is no container. Its labels are one text,
    /// <c>key=value</c> joined by commas, which none of the program's values hold.</summary>
    private static DockerContainer? Read(string line)
    {
        try
        {
            using var parsed = JsonDocument.Parse(line);
            var container = parsed.RootElement;
            if (container.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var labels = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var label in Text(container, "Labels").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = label.IndexOf('=', StringComparison.Ordinal);
                if (equals > 0)
                {
                    labels[label[..equals]] = label[(equals + 1)..];
                }
            }

            // docker's filter says so too; the program never trusts a list it did not filter itself.
            if (labels.GetValueOrDefault(DockerLabels.Managed) != "true"
                || !Guid.TryParse(labels.GetValueOrDefault(DockerLabels.Slot), out var slot) || slot == Guid.Empty)
            {
                return null;
            }

            var state = Text(container, "State");
            var name = Text(container, "Names").Split(',')[0];
            var recipe = labels.GetValueOrDefault(DockerLabels.RecipeVersion);
            var image = labels.GetValueOrDefault(DockerLabels.BaseImage) is { Length: > 0 } labelled ? labelled : Text(container, "Image");
            int? memory = int.TryParse(labels.GetValueOrDefault(DockerLabels.MemoryGb), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var gb) && gb > 0 ? gb : null;
            var trialImage = labels.GetValueOrDefault(DockerLabels.TrialImage);
            return new DockerContainer(
                slot,
                name,
                state.Length > 0 ? Cut(state) : "unknown",
                string.IsNullOrEmpty(recipe) || recipe == DockerLabels.NoRecipe ? null : Cut(recipe),
                image.Length > 0 ? Cut(image) : "unknown",
                memory,
                string.IsNullOrEmpty(trialImage) ? null : trialImage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>One line of <c>docker ps --format '{{json .}}'</c> as a Tailscale node of the
    /// program's own; null for any other container.</summary>
    private static DockerNode? ReadNode(string line)
    {
        try
        {
            using var parsed = JsonDocument.Parse(line);
            var container = parsed.RootElement;
            if (container.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var labels = LabelsOf(Text(container, "Labels"));
            if (labels.GetValueOrDefault(DockerLabels.Managed) != "true" || labels.ContainsKey(DockerLabels.Slot)
                || !Guid.TryParse(labels.GetValueOrDefault(DockerLabels.NodeFor), out var slot) || slot == Guid.Empty)
            {
                return null;
            }

            var state = Text(container, "State");
            return new DockerNode(slot, Text(container, "Names").Split(',')[0], state.Length > 0 ? Cut(state) : "unknown");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The labels of <c>docker ps</c>, one text, <c>key=value</c> joined by commas.</summary>
    private static Dictionary<string, string> LabelsOf(string text)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var label in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = label.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
            {
                labels[label[..equals]] = label[(equals + 1)..];
            }
        }

        return labels;
    }

    private static string Text(JsonElement container, string name) =>
        container.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";

    /// <summary>A reason as Dev flow keeps it: one line, at most 255 characters.</summary>
    private static string Reason(string text)
    {
        var line = text.Trim();
        if (line.StartsWith("ERROR: ", StringComparison.Ordinal))
        {
            line = line["ERROR: ".Length..];
        }

        return Cut(line.Length > 0 ? line : "docker failed");
    }

    private static string Cut(string text) => text.Length > MaxReason ? text[..MaxReason] : text;

    /// <summary>Runs <c>docker</c> with <paramref name="arguments"/>, writing
    /// <paramref name="input"/>, or <paramref name="bytes"/>, to its standard input, with
    /// <paramref name="environment"/> added
    /// to the program's own, for at most <paramref name="limit"/>, by default
    /// <see cref="CallLimit"/>.</summary>
    private async Task<Outcome> Run(
        string[] arguments,
        CancellationToken cancellationToken,
        string? input = null,
        IReadOnlyDictionary<string, string>? environment = null,
        TimeSpan? limit = null,
        ReadOnlyMemory<byte>? bytes = null)
    {
        var start = new ProcessStartInfo(docker)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in environment ?? NoEnvironment)
        {
            start.Environment[name] = value;
        }

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new DockerFailedException(NotFound);
        }
        catch (Win32Exception)
        {
            throw new DockerFailedException(NotFound);
        }

        using (process)
        {
            var allowed = limit ?? CallLimit;
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            ending.CancelAfter(allowed);
            var stdout = process.StandardOutput.ReadToEndAsync(ending.Token);
            var stderr = process.StandardError.ReadToEndAsync(ending.Token);
            try
            {
                try
                {
                    if (input is not null)
                    {
                        await process.StandardInput.WriteAsync(input.AsMemory(), ending.Token);
                    }
                    else if (bytes is { } raw)
                    {
                        await process.StandardInput.BaseStream.WriteAsync(raw, ending.Token);
                        await process.StandardInput.BaseStream.FlushAsync(ending.Token);
                    }

                    process.StandardInput.Close();
                }
                catch (IOException)
                {
                    // docker ended before it read it all; its exit code and error say why.
                }
                await process.WaitForExitAsync(ending.Token);
                return new Outcome(process.ExitCode, await stdout, await stderr);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                cancellationToken.ThrowIfCancellationRequested();
                throw new DockerFailedException($"docker {arguments[0]} did not answer in {allowed.TotalSeconds:0} seconds");
            }
        }
    }

    private sealed record Outcome(int ExitCode, string Stdout, string Stderr)
    {
        /// <summary>Why the command failed: the first line of its standard error, or its exit
        /// code.</summary>
        public string Problem(string command) =>
            Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
            ?? $"{command} exited {ExitCode}";

        /// <summary>Why the command failed: the last <paramref name="count"/> lines of its
        /// standard error, one per line, its end kept when they are longer than
        /// <paramref name="most"/> characters; or its exit code.</summary>
        public string LastLines(string command, int count, int most)
        {
            var lines = Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length == 0)
            {
                return $"{command} exited {ExitCode}";
            }

            var text = string.Join('\n', lines.TakeLast(count));
            return text.Length > most ? text[^most..] : text;
        }
    }
}