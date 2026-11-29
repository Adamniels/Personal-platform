using System.Diagnostics;

using DevFlow.Protocol;

using DevFlow.Tests;

using static DevFlow.Machine.Tests.Support;

namespace DevFlow.Machine.Tests;

/// <summary>
/// The program publishes as one self-contained file for each machine it runs on, so a machine
/// needs no .NET. Each publish runs in a folder of its own, apart from the build the tests run
/// from, against the committed lock files, as the worker's <c>PublishTests</c> do.
/// </summary>
public sealed class MachinePublishTests
{
    /// <summary>The file's header: ELF's magic and its machine field at byte 18, or Mach-O's 64
    /// bit magic and its CPU type at byte 4, <c>CPU_TYPE_ARM64</c>.</summary>
    [Theory]
    [InlineData("osx-arm64", new byte[] { 0xCF, 0xFA, 0xED, 0xFE }, 4, 0x0100000C)]
    [InlineData("linux-arm64", new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F' }, 18, 0xB7)]
    [InlineData("linux-x64", new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F' }, 18, 0x3E)]
    public async Task TheProgramPublishesAsOneFile(string runtime, byte[] magic, int at, int machine)
    {
        var work = Directory.CreateTempSubdirectory("devflow-machine-publish-");
        try
        {
            var output = Path.Combine(work.FullName, "out");
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = Repository.Path("devflow"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var argument in new[]
            {
                "publish", "src/DevFlow.Machine/DevFlow.Machine.csproj",
                "-c", "Release",
                "-r", runtime,
                "-o", output,
                // Its own build and restore folders, so it never touches the tests' own build.
                "--artifacts-path", Path.Combine(work.FullName, "artifacts"),
                "-p:RestoreLockedMode=true",
                "-p:DevFlowRelease=2026.11.29",
                "--nologo",
            })
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync(Ct);
            var stderr = process.StandardError.ReadToEndAsync(Ct);
            await process.WaitForExitAsync(Ct);

            Assert.True(process.ExitCode == 0, $"dotnet publish failed:\n{await stdout}\n{await stderr}");
            // One file, the command, with its runtime inside.
            var file = Assert.Single(Directory.GetFiles(output));
            Assert.Equal("devflow-machine", Path.GetFileName(file));
            var header = new byte[20];
            await using (var stream = File.OpenRead(file))
            {
                await stream.ReadExactlyAsync(header, Ct);
            }

            Assert.Equal(magic, header[..4]);
            Assert.Equal(machine, at == 4 ? BitConverter.ToInt32(header, 4) : BitConverter.ToUInt16(header, 18));
            Assert.True(new FileInfo(file).Length > 20_000_000, "a self-contained file carries the runtime");
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Dev flow's image holds the program for each runtime, published by its <c>machine</c> stage
    /// with the release as its version, beside the install script, where Dev flow serves them from:
    /// <c>/app/machine/</c>. The release reaches the stage as the build argument
    /// <c>DEVFLOW_RELEASE</c>, which infra/hosted/compose.yaml passes as the same value Dev flow is
    /// given as its setting <c>DEVFLOW_RELEASE</c>.
    /// </summary>
    [Fact]
    public void DevFlowsImageHoldsThePrograms()
    {
        var devflow = Dockerfile.Read(Repository.Path("devflow", "Dockerfile"));
        var stage = Assert.Single(devflow, stage => stage.Name == "machine");
        Assert.Contains(stage.Args, arg => arg.StartsWith("DEVFLOW_RELEASE", StringComparison.Ordinal));
        var publish = Assert.Single(stage.Runs, run => run.Contains("dotnet publish", StringComparison.Ordinal));
        Assert.Contains("src/DevFlow.Machine/DevFlow.Machine.csproj", publish, StringComparison.Ordinal);
        Assert.Contains("-p:DevFlowRelease=$DEVFLOW_RELEASE", publish, StringComparison.Ordinal);
        Assert.Contains("--no-restore", publish, StringComparison.Ordinal);
        foreach (var runtime in MachineApi.ProgramRuntimes)
        {
            Assert.Contains(runtime, publish, StringComparison.Ordinal);
        }

        // Each published file named for its runtime, in the folder Dev flow serves them from.
        Assert.Contains("devflow-machine-$runtime", publish, StringComparison.Ordinal);
        var last = devflow[^1];
        Assert.Contains(last.Copies, copy => copy.FromStage && copy.Line.Contains("--from=machine", StringComparison.Ordinal)
            && copy.Destination.TrimEnd('/') == "/app/machine");

        // The install script reaches /app/machine/ with the app, published beside it, so the build
        // stage copies devflow/machine/.
        var build = Assert.Single(devflow, stage => stage.Name == "build");
        Assert.Contains(build.Copies, copy => copy.Sources.Contains("devflow/machine"));

        // And the hosted copy's build passes the release, the same value Dev flow is given.
        var compose = File.ReadAllText(Repository.Path("infra", "hosted", "compose.yaml"));
        var service = compose[compose.IndexOf("\n  devflow:\n", StringComparison.Ordinal)..];
        var serviceBuild = service[..service.IndexOf("    restart:", StringComparison.Ordinal)];
        Assert.Contains("      args:\n        DEVFLOW_RELEASE: ${PLATFORM_RELEASE:-dev}\n", serviceBuild, StringComparison.Ordinal);
        Assert.Contains("      DEVFLOW_RELEASE: ${PLATFORM_RELEASE:-dev}\n", service, StringComparison.Ordinal);
    }
}