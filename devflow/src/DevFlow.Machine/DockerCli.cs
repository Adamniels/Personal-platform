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

    /// <summary>The most Dev flow keeps of a reason, as its checks say.</summary>
    private const int MaxReason = 255;

    private const string NotFound = "docker was not found on PATH";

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
            var recipe = labels.GetValueOrDefault(DockerLabels.RecipeVersion);
            var image = labels.GetValueOrDefault(DockerLabels.BaseImage) is { Length: > 0 } labelled ? labelled : Text(container, "Image");
            return new DockerContainer(
                slot,
                state.Length > 0 ? Cut(state) : "unknown",
                string.IsNullOrEmpty(recipe) ? null : Cut(recipe),
                image.Length > 0 ? Cut(image) : "unknown");
        }
        catch (JsonException)
        {
            return null;
        }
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

    private async Task<Outcome> Run(string[] arguments, CancellationToken cancellationToken)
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
            process.StandardInput.Close();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(CallLimit);
            var stdout = process.StandardOutput.ReadToEndAsync(limit.Token);
            var stderr = process.StandardError.ReadToEndAsync(limit.Token);
            try
            {
                await process.WaitForExitAsync(limit.Token);
                return new Outcome(process.ExitCode, await stdout, await stderr);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                cancellationToken.ThrowIfCancellationRequested();
                throw new DockerFailedException($"docker {arguments[0]} did not answer in {CallLimit.TotalSeconds:0} seconds");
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
    }
}