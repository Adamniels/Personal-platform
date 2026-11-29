using System.Security.Cryptography;
using System.Text;

using DevFlow.Machines;
using DevFlow.Protocol;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Machines;

/// <summary>
/// The worker's base image's build context, packed into Dev flow's image by the
/// <c>worker-context</c> stage of devflow/Dockerfile and served to a machine at
/// <c>GET /devflow/api/machine/base-context</c>, so each machine builds the base image itself. See
/// "The base image" in devflow/README.md and "Each machine builds the base image" in
/// devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class BaseContextTests
{
    private static CancellationToken Ct => Machines.Ct;

    [Fact]
    public void TheContextHoldsWhatTheDockerfileCopies()
    {
        // What the base image copies from its context: every COPY of worker.Dockerfile but those
        // from another stage, and the Dockerfile itself, which the machine builds with -f.
        var worker = Dockerfile.Read(Repository.Path("devflow", "worker.Dockerfile"));
        var expected = worker.SelectMany(stage => stage.Copies)
            .Where(copy => !copy.FromStage)
            .SelectMany(copy => copy.Sources)
            .Append(MachineApi.BaseContextDockerfile)
            .Order(StringComparer.Ordinal)
            .ToList();

        var devflow = Dockerfile.Read(Repository.Path("devflow", "Dockerfile"));
        var stage = Assert.Single(devflow, stage => stage.Name == "worker-context");
        Assert.All(stage.Copies, copy => Assert.False(copy.FromStage, $"the context copies from another stage: {copy.Line}"));
        var packed = stage.Copies.SelectMany(copy => copy.Sources).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(expected, packed);

        // Each at its path in the repository, so `docker build -f devflow/worker.Dockerfile -`
        // finds it where the Dockerfile says.
        foreach (var copy in stage.Copies)
        {
            foreach (var source in copy.Sources)
            {
                var at = copy.Destination.EndsWith('/') ? copy.Destination + source[(source.LastIndexOf('/') + 1)..] : copy.Destination;
                Assert.Equal(source, at);
            }
        }

        // Packed with fixed times and owners, so the same commit packs the same bytes.
        var pack = Assert.Single(stage.Runs);
        foreach (var flag in new[] { "--sort=name", "--mtime=@0", "--owner=0", "--group=0", "--numeric-owner", "gzip -n" })
        {
            Assert.Contains(flag, pack, StringComparison.Ordinal);
        }

        // And put where Dev flow reads it.
        var last = devflow[^1];
        Assert.Contains(last.Copies, copy => copy.FromStage && copy.Line.Contains("--from=worker-context", StringComparison.Ordinal)
            && copy.Destination == "/app/" + BaseContext.FileName);
    }

    [Fact]
    public async Task AMachineGetsTheContext()
    {
        var bytes = RandomNumberGenerator.GetBytes(4096);
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        await using var routes = await Routes.Start(builder => builder.Services.AddSingleton(new BaseContext(bytes)));
        var (_, key) = await Slots.Machine(routes, Machines.User);

        var response = await routes.App.Send("GET", MachineApi.BaseContextPath, null, ("Authorization", Machines.Bearer(key)));

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal("application/gzip", response.Response.ContentType);
        Assert.Equal(Harness.Defaults.WorkerImage, (string?)response.Response.Headers[MachineApi.BaseImageHeader]);
        Assert.Equal($"\"{sha}\"", (string?)response.Response.Headers.ETag);
        Assert.Equal("no-store", (string?)response.Response.Headers.CacheControl);
        using var body = new MemoryStream();
        await response.Response.Body.CopyToAsync(body, Ct);
        Assert.Equal(bytes, body.ToArray());

        // Without a key, refused with an empty body, as every machine route is.
        var anonymous = await routes.App.Send("GET", MachineApi.BaseContextPath);
        Assert.Equal(StatusCodes.Status401Unauthorized, anonymous.Response.StatusCode);
        Assert.Equal("", await Harness.Body(anonymous));
        var wrong = await routes.App.Send("GET", MachineApi.BaseContextPath, null, ("Authorization", Machines.Bearer("dfm_" + new string('A', 43))));
        Assert.Equal(StatusCodes.Status401Unauthorized, wrong.Response.StatusCode);
    }

    [Fact]
    public async Task WithNoPackedContextItIsNotFound()
    {
        // The test build, as the dev stack, has no worker-context.tar.gz beside the app.
        await using var routes = await Routes.Start();
        var (_, key) = await Slots.Machine(routes, Machines.User);

        var response = await routes.App.Send("GET", MachineApi.BaseContextPath, null, ("Authorization", Machines.Bearer(key)));

        Assert.Equal(StatusCodes.Status404NotFound, response.Response.StatusCode);
        Assert.Equal("no-store", (string?)response.Response.Headers.CacheControl);
        Assert.Contains("no packed base context", await Harness.Body(response), StringComparison.Ordinal);
    }

    [Fact]
    public void AContextIsReadFromItsFileOrIsNone()
    {
        var folder = Directory.CreateTempSubdirectory("devflow-context-").FullName;
        try
        {
            Assert.False(BaseContext.Load(folder).Packed);
            var bytes = Encoding.UTF8.GetBytes("not really a tarball");
            File.WriteAllBytes(Path.Combine(folder, BaseContext.FileName), bytes);
            var loaded = BaseContext.Load(folder);
            Assert.True(loaded.Packed);
            Assert.Equal(bytes, loaded.Bytes.ToArray());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), loaded.Sha256);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A Dockerfile's stages, as far as the tests read one: each stage's name, its
    /// <c>COPY</c> instructions and its <c>RUN</c>s, with continued lines joined.</summary>
    private sealed record Dockerfile(string? Name, List<Copy> Copies, List<string> Runs)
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
                        stages.Add(new Dockerfile(words.Length >= 4 && words[^2].Equals("AS", StringComparison.OrdinalIgnoreCase) ? words[^1] : null, [], []));
                        break;
                    case "COPY":
                        var flags = words.Skip(1).TakeWhile(word => word.StartsWith("--", StringComparison.Ordinal)).ToList();
                        var paths = words.Skip(1 + flags.Count).ToList();
                        stages[^1].Copies.Add(new Copy(instruction, flags.Any(flag => flag.StartsWith("--from=", StringComparison.Ordinal)), paths[..^1], paths[^1]));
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

    private sealed record Copy(string Line, bool FromStage, List<string> Sources, string Destination);
}