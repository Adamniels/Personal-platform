using System.Security.Cryptography;

using DevFlow.Machines;
using DevFlow.Protocol;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Machines;

/// <summary>
/// The install script and the machine program, served without a user, since a machine has no key
/// before it is enrolled and neither file holds anything secret: <c>GET
/// /devflow/machine/install.sh</c> and <c>GET /devflow/machine/devflow-machine-&lt;runtime&gt;</c>,
/// the latter with its SHA-256, which the script checks what it downloaded against. See "The
/// machine program" in devflow/README.md.
/// </summary>
public sealed class MachineDownloadTests
{
    private static CancellationToken Ct => Machines.Ct;

    [Fact]
    public async Task TheProgramIsServedForEachPlatform()
    {
        var app = Directory.CreateTempSubdirectory("devflow-downloads-");
        try
        {
            // Dev flow's image, as its machine stage leaves it: one program per runtime beside the app.
            Directory.CreateDirectory(Path.Combine(app.FullName, MachineDownloads.FolderName));
            var programs = new Dictionary<string, byte[]>();
            foreach (var runtime in MachineApi.ProgramRuntimes)
            {
                programs[runtime] = RandomNumberGenerator.GetBytes(4096);
                await File.WriteAllBytesAsync(Path.Combine(app.FullName, MachineDownloads.FolderName, "devflow-machine-" + runtime), programs[runtime], Ct);
            }

            await using var routes = await Routes.Start(builder => builder.Services.AddSingleton(MachineDownloads.Load(app.FullName)));

            Assert.Equal(["osx-arm64", "linux-arm64", "linux-x64"], MachineApi.ProgramRuntimes);
            foreach (var (runtime, bytes) in programs)
            {
                // No token, no key and no cookie.
                var response = await routes.App.Send("GET", $"/devflow/machine/devflow-machine-{runtime}");

                Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
                Assert.Equal("application/octet-stream", response.Response.ContentType);
                Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), (string?)response.Response.Headers["X-Devflow-Sha256"]);
                Assert.Equal("no-store", (string?)response.Response.Headers.CacheControl);
                Assert.Equal(bytes, await Bytes(response));
            }

            // Any other name, another runtime's among them, is not there.
            foreach (var name in new[] { "devflow-machine-osx-x64", "devflow-machine-win-x64", "devflow-machine", "devflow-machine-", "devflow-machine-OSX-ARM64", "install.sh.bak", "worker-context.tar.gz" })
            {
                var response = await routes.App.Send("GET", "/devflow/machine/" + name);
                Assert.Equal(StatusCodes.Status404NotFound, response.Response.StatusCode);
                Assert.False(response.Response.Headers.ContainsKey("X-Devflow-Sha256"), name);
            }
        }
        finally
        {
            app.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AProgramWhoseFileIsNotThereIsNotFound()
    {
        var app = Directory.CreateTempSubdirectory("devflow-downloads-");
        try
        {
            // One runtime's program alone.
            Directory.CreateDirectory(Path.Combine(app.FullName, MachineDownloads.FolderName));
            await File.WriteAllBytesAsync(Path.Combine(app.FullName, MachineDownloads.FolderName, "devflow-machine-linux-x64"), RandomNumberGenerator.GetBytes(64), Ct);
            await using var routes = await Routes.Start(builder => builder.Services.AddSingleton(MachineDownloads.Load(app.FullName)));

            Assert.Equal(StatusCodes.Status200OK, (await routes.App.Send("GET", "/devflow/machine/devflow-machine-linux-x64")).Response.StatusCode);
            foreach (var runtime in new[] { "osx-arm64", "linux-arm64" })
            {
                var response = await routes.App.Send("GET", $"/devflow/machine/devflow-machine-{runtime}");
                Assert.Equal(StatusCodes.Status404NotFound, response.Response.StatusCode);
                Assert.Contains("not in this build", await Harness.Body(response), StringComparison.Ordinal);
            }
        }
        finally
        {
            app.Delete(recursive: true);
        }

        // A test build, as the dev stack, has none of the programs, which only Dev flow's image
        // publishes.
        await using var built = await Routes.Start();
        foreach (var runtime in MachineApi.ProgramRuntimes)
        {
            var response = await built.App.Send("GET", $"/devflow/machine/devflow-machine-{runtime}");
            Assert.Equal(StatusCodes.Status404NotFound, response.Response.StatusCode);
        }
    }

    [Fact]
    public async Task TheInstallScriptIsServed()
    {
        // From the build, which carries devflow/machine/install.sh beside the app, as Dev flow's
        // image and the dev stack do.
        await using var routes = await Routes.Start();

        var response = await routes.App.Send("GET", "/devflow/machine/install.sh");

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal("text/x-shellscript", response.Response.ContentType);
        Assert.Equal("no-store", (string?)response.Response.Headers.CacheControl);
        Assert.Equal(await File.ReadAllBytesAsync(Repository.Path("devflow", "machine", "install.sh"), Ct), await Bytes(response));
        Assert.Equal(MachineInstall.ScriptPath, MachineApi.InstallScriptPath);
    }

    private static async Task<byte[]> Bytes(HttpContext response)
    {
        using var body = new MemoryStream();
        await response.Response.Body.CopyToAsync(body, Ct);
        return body.ToArray();
    }
}