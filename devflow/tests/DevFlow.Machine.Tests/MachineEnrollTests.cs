using System.Text.Json.Nodes;

using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

using static DevFlow.Machine.Tests.Support;

using MachineRoutes = DevFlow.Tests.Machines.Machines;

namespace DevFlow.Machine.Tests;

/// <summary>
/// <c>devflow-machine enroll &lt;address&gt; &lt;code&gt;</c>: it trades the code for the machine's
/// key and keeps it in <c>machine.json</c>, which only its user may read, and never prints it. See
/// "The machine program" in devflow/README.md.
/// </summary>
public sealed class MachineEnrollTests
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode Folder = Private | UnixFileMode.UserExecute;

    [Fact]
    public async Task EnrollSavesTheKeyReadableOnlyByMe()
    {
        await using var routes = await Routes.Start();
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var code = await MachineRoutes.NewCode(routes);

        var exit = await Program(["enroll", Address(routes), code], folder.State, docker, line, Writer(out var output), Writer(out var error), Ct);

        Assert.True(exit == 0, error.ToString());
        // The machine Dev flow made, with what the program said of it.
        var listed = Assert.Single(await MachineRoutes.List(routes))!;
        Assert.Equal(("mac-mini", "macos", "arm64"), ((string)listed["name"]!, (string)listed["os"]!, (string)listed["arch"]!));
        var enroll = Assert.Single(line.Calls);
        Assert.Equal("/devflow/api/machine/enroll", enroll.Path);
        Assert.Equal(JsonNode.Parse($$"""{"code":"{{code}}","name":"mac-mini","os":"macos","arch":"arm64"}"""), JsonNode.Parse(enroll.Body), JsonNode.DeepEquals);

        // The address, the machine's id and its key, in a file of mode 600 in a folder of 700.
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(folder.MachineJson, Ct))!.AsObject();
        Assert.Equal(["address", "machine_id", "key"], saved.Select(pair => pair.Key));
        Assert.Equal(Address(routes), (string)saved["address"]!);
        Assert.Equal((string)listed["id"]!, (string)saved["machine_id"]!);
        var key = (string)saved["key"]!;
        Assert.Matches("^dfm_[A-Za-z0-9_-]{43}$", key);
        Assert.Equal(Private, File.GetUnixFileMode(folder.MachineJson));
        Assert.Equal(Folder, File.GetUnixFileMode(folder.State));
        Assert.Equal(["machine.json"], Directory.GetFiles(folder.State).Select(Path.GetFileName));
        // The key is the machine's.
        Assert.Equal(StatusCodes.Status200OK, (await MachineRoutes.SayHello(routes, key)).Response.StatusCode);
        // Nothing of the key is printed; where it is kept is.
        Assert.DoesNotContain(key[4..12], output.ToString() + error, StringComparison.Ordinal);
        Assert.Contains(folder.MachineJson, output.ToString(), StringComparison.Ordinal);

        // Enrolling again, as the owner does to give the machine a new key, replaces the file,
        // still the user's alone.
        exit = await Program(["enroll", Address(routes), await MachineRoutes.NewCode(routes)], folder.State, docker, line, Writer(out _), Writer(out error), Ct);
        Assert.True(exit == 0, error.ToString());
        var again = JsonNode.Parse(await File.ReadAllTextAsync(folder.MachineJson, Ct))!;
        Assert.NotEqual(key, (string)again["key"]!);
        Assert.Equal(Private, File.GetUnixFileMode(folder.MachineJson));
        Assert.Equal(["machine.json"], Directory.GetFiles(folder.State).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("http://192.168.1.20:9080", true)]
    [InlineData("http://mini.example", true)]
    [InlineData("http://localhost", false)]
    [InlineData("http://127.0.0.1:8084", false)]
    [InlineData("http://[::1]:8084", false)]
    [InlineData("https://mini.example", false)]
    public async Task PlainHttpBeyondThisMachineIsWarnedOf(string address, bool warned)
    {
        await using var routes = await Routes.Start();
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());

        var exit = await Program(["enroll", address, await MachineRoutes.NewCode(routes)], folder.State, docker, line, Writer(out _), Writer(out var error), Ct);

        // Enrolled either way, since the local command may name such an address, but told the key
        // would travel in the clear.
        Assert.Equal(0, exit);
        Assert.True(File.Exists(folder.MachineJson));
        Assert.Equal(warned, error.ToString().Contains("in the clear", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AWrongCodeSavesNothing()
    {
        await using var routes = await Routes.Start();
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler());
        var used = await MachineRoutes.NewCode(routes);
        await MachineRoutes.Enrolled(routes, code: used);

        foreach (var code in new[] { used, "dfe_AAAAAAAAAAAAAAAAAAAAAA", "not-a-code" })
        {
            var exit = await Program(["enroll", Address(routes), code], folder.State, docker, line, Writer(out var output), Writer(out var error), Ct);

            Assert.Equal(2, exit);
            Assert.Contains("refused the code", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("Add a machine", error.ToString(), StringComparison.Ordinal);
            Assert.False(Directory.Exists(folder.State));
        }

        // Only the machine the code enrolled first.
        Assert.Single(await MachineRoutes.List(routes));
    }

    [Fact]
    public async Task DevFlowAwayIsExit1AndSavesNothing()
    {
        await using var routes = await Routes.Start();
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(routes.App.Server.CreateHandler()) { Away = true };

        var exit = await Program(["enroll", Address(routes), await MachineRoutes.NewCode(routes)], folder.State, docker, line, Writer(out _), Writer(out var error), Ct);

        Assert.Equal(1, exit);
        Assert.Contains("could not be reached", error.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(folder.State));
    }

    [Theory]
    [InlineData("enroll")]
    [InlineData("enroll", "http://localhost")]
    [InlineData("enroll", "http://localhost/devflow", "dfe_AAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("enroll", "ftp://localhost", "dfe_AAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("start")]
    [InlineData]
    public async Task AWrongCommandIsExit2WithHowToUseIt(params string[] args)
    {
        using var folder = Folder();
        using var docker = new FakeDocker();
        using var line = new DevFlowLine(new HttpClientHandler());

        var exit = await Program(args, folder.State, docker, line, Writer(out _), Writer(out var error), Ct);

        Assert.Equal(2, exit);
        Assert.Contains("devflow-machine enroll <address> <code>", error.ToString(), StringComparison.Ordinal);
        Assert.Empty(line.Calls);
        Assert.False(Directory.Exists(folder.State));
    }
}