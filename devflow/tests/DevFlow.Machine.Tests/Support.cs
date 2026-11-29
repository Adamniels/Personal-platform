using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

using DevFlow.Tests.Reading;

namespace DevFlow.Machine.Tests;

/// <summary>What the machine program's tests share.</summary>
internal static class Support
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The machine as the tests' program says it is.</summary>
    public static ThisMachine Mini { get; } = new("mac-mini", "macos", "arm64", "2026.11.29");

    /// <summary>A synchronized writer, so a test reads what the program writes while it runs.</summary>
    public static TextWriter Writer(out StringBuilder text)
    {
        text = new StringBuilder();
        return TextWriter.Synchronized(new StringWriter(text));
    }

    /// <summary>The program with its arguments, its state in <paramref name="folder"/>, against
    /// Dev flow in process through <paramref name="line"/>.</summary>
    public static Task<int> Program(
        string[] args,
        string folder,
        DevFlowLine line,
        TextWriter output,
        TextWriter error,
        CancellationToken stopping) =>
        MachineProgram.Run(args, folder, Mini, output, error, stopping, line);

    /// <summary>Enrolls the program in <paramref name="folder"/> with a new code of the fixture's
    /// user's, checking it did. Answers the machine's id.</summary>
    public static async Task<Guid> Enroll(Routes routes, string folder, DevFlowLine line)
    {
        var code = await DevFlow.Tests.Machines.Machines.NewCode(routes);
        var exit = await Program(["enroll", Address(routes), code], folder, line, Writer(out _), Writer(out var error), Ct);
        Assert.True(exit == 0, error.ToString());
        return Guid.Parse((string)JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "machine.json"), Ct))!["machine_id"]!);
    }

    /// <summary>Dev flow's address as the test server has it.</summary>
    public static string Address(Routes routes) => routes.App.Server.BaseAddress.ToString().TrimEnd('/');

    /// <summary>A folder of the test's own for the program's state, deleted when it ends.</summary>
    public static TempFolder Folder() => new();
}

/// <summary>A folder of the test's own, deleted when disposed.</summary>
internal sealed class TempFolder : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("devflow-machine-");

    /// <summary>Where the program keeps its state, not made yet, as on a new machine.</summary>
    public string State => Path.Combine(_root.FullName, "devflow-machine");

    public string MachineJson => Path.Combine(State, "machine.json");

    public void Dispose() => _root.Delete(recursive: true);
}

/// <summary>A call the program made, and what it was answered: the status, or the failure.</summary>
internal sealed record Call(string Path, string Body, string Answer);

/// <summary>
/// The line to Dev flow in process: passes every call on and records it with its status, unless
/// <see cref="Away"/>, when each fails as a connection refused does.
/// </summary>
internal sealed class DevFlowLine(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly List<Call> _calls = [];
    private volatile bool _away;

    public bool Away
    {
        get => _away;
        set => _away = value;
    }

    public IReadOnlyList<Call> Calls
    {
        get
        {
            lock (_calls)
            {
                return [.. _calls];
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var path = request.RequestUri!.AbsolutePath;
        if (Away)
        {
            Record(new Call(path, body, "refused"));
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused", new SocketException((int)SocketError.ConnectionRefused));
        }

        var response = await base.SendAsync(request, cancellationToken);
        Record(new Call(path, body, ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return response;
    }

    private void Record(Call call)
    {
        lock (_calls)
        {
            _calls.Add(call);
        }
    }
}