using System.Text;

namespace DevFlow.Tests;

/// <summary>
/// A Dockerfile's stages, as far as the tests read one: each stage's name, its <c>COPY</c>
/// instructions, its <c>ARG</c>s and its <c>RUN</c>s, with continued lines joined. Shared by the
/// tests that hold devflow/Dockerfile to what it must build, <c>BaseContextTests</c> and the
/// machine program's <c>MachinePublishTests</c>.
/// </summary>
internal sealed record Dockerfile(string? Name, List<DockerfileCopy> Copies, List<string> Args, List<string> Runs)
{
    public static List<Dockerfile> Read(string path)
    {
        var stages = new List<Dockerfile>();
        foreach (var instruction in Instructions(File.ReadAllLines(path)))
        {
            var words = instruction.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (words[0].ToUpperInvariant())
            {
                case "FROM":
                    stages.Add(new Dockerfile(words.Length >= 4 && words[^2].Equals("AS", StringComparison.OrdinalIgnoreCase) ? words[^1] : null, [], [], []));
                    break;
                case "COPY":
                    var flags = words.Skip(1).TakeWhile(word => word.StartsWith("--", StringComparison.Ordinal)).ToList();
                    var paths = words.Skip(1 + flags.Count).ToList();
                    stages[^1].Copies.Add(new DockerfileCopy(instruction, flags.Any(flag => flag.StartsWith("--from=", StringComparison.Ordinal)), paths[..^1], paths[^1]));
                    break;
                case "ARG":
                    stages[^1].Args.Add(string.Join(' ', words.Skip(1)));
                    break;
                case "RUN":
                    stages[^1].Runs.Add(instruction);
                    break;
            }
        }

        return stages;
    }

    /// <summary>The instructions, each on one line, without comments or blank lines.</summary>
    private static IEnumerable<string> Instructions(string[] lines)
    {
        var current = new StringBuilder();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('#') || (line.Length == 0 && current.Length == 0))
            {
                continue;
            }

            var continued = line.EndsWith('\\');
            current.Append(continued ? line[..^1] : line).Append(' ');
            if (!continued)
            {
                yield return current.ToString().Trim();
                current.Clear();
            }
        }
    }
}

/// <summary>One <c>COPY</c>: the whole line, whether it copies from another stage, its sources
/// and its destination.</summary>
internal sealed record DockerfileCopy(string Line, bool FromStage, List<string> Sources, string Destination);