using System.Diagnostics;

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
}