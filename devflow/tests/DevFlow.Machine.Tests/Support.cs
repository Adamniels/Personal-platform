using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

using DevFlow.Tests.Reading;

using Microsoft.Extensions.Time.Testing;

namespace DevFlow.Machine.Tests;

/// <summary>What the machine program's tests share.</summary>
internal static class Support
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The machine as the tests' program says it is, on <c>dev</c>, the release the tests'
    /// Dev flow answers unless a test sets one, so it updates itself only where a test means it
    /// to.</summary>
    public static ThisMachine Mini { get; } = new("mac-mini", "macos", "arm64", "dev");

    /// <summary>8 GB, as Docker Desktop's <c>MemTotal</c> reports a machine given 8 GB.</summary>
    public const long EightGb = 8L * 1024 * 1024 * 1024;

    /// <summary>A synchronized writer, so a test reads what the program writes while it runs.</summary>
    public static TextWriter Writer(out WrittenText text)
    {
        text = new WrittenText();
        return TextWriter.Synchronized(text);
    }

    /// <summary>The program with its arguments, its state in <paramref name="folder"/>, against
    /// Dev flow in process through <paramref name="line"/>; as <paramref name="machine"/>, by
    /// default <see cref="Mini"/>, run from <paramref name="program"/>, the test host otherwise, and
    /// signing with <paramref name="codesign"/>'s.</summary>
    public static Task<int> Program(
        string[] args,
        string folder,
        FakeDocker docker,
        DevFlowLine line,
        TextWriter output,
        TextWriter error,
        CancellationToken stopping,
        TimeProvider? time = null,
        ThisMachine? machine = null,
        string? program = null,
        FakeCodesign? codesign = null) =>
        MachineProgram.Run(args, folder, machine ?? Mini, docker.Cli, output, error, stopping, line, time ?? new WatchedClock(),
            program, codesign?.Program ?? "codesign");

    /// <summary>Enrolls the program in <paramref name="folder"/> with a new code of the fixture's
    /// user's, checking it did. Answers the machine's id.</summary>
    public static async Task<Guid> Enroll(Routes routes, string folder, FakeDocker docker, DevFlowLine line)
    {
        var code = await DevFlow.Tests.Machines.Machines.NewCode(routes);
        var exit = await Program(["enroll", Address(routes), code], folder, docker, line, Writer(out _), Writer(out var error), Ct);
        Assert.True(exit == 0, error.ToString());
        return Guid.Parse((string)JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "machine.json"), Ct))!["machine_id"]!);
    }

    /// <summary>Waits until <paramref name="done"/>, checking every 20 ms for at most ten seconds,
    /// for what the program does beside its loop.</summary>
    public static async Task Eventually(Func<bool> done)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < until, "it did not happen within ten seconds");
            await Task.Delay(20, Ct);
        }
    }

    /// <summary>Puts the fake command <paramref name="script"/>, a path beside the tests, at
    /// <paramref name="program"/>, as a link and never a copy: Linux refuses to run a file some
    /// process holds open for writing, "Text file busy", and a process another test starts during a
    /// copy holds the copy open for a moment.</summary>
    public static void LinkFake(string program, params string[] script) =>
        File.CreateSymbolicLink(program, Path.Combine([AppContext.BaseDirectory, .. script]));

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

/// <summary>
/// The fake <c>docker</c>, <c>FakeDocker/docker</c>, copied to a folder of its own, where the test
/// writes what Docker answers and reads what the program asked. See the script.
/// </summary>
internal sealed class FakeDocker : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("devflow-fake-docker-");

    public FakeDocker()
    {
        Support.LinkFake(Program, "FakeDocker", "docker");
        Running();
    }

    public string Program => Path.Combine(_folder.FullName, "docker");

    public DockerCli Cli => new(Program);

    /// <summary>Docker running with <paramref name="memory"/> bytes, as <c>docker info --format
    /// '{{json .}}'</c> prints it, trimmed to what matters, and listing what
    /// <see cref="Containers"/> last said.</summary>
    public FakeDocker Running(long memory = Support.EightGb)
    {
        Write("info.out", $$"""{"ID":"6b1a","Containers":3,"MemTotal":{{memory}},"NCPU":8,"OperatingSystem":"Docker Desktop","ServerVersion":"29.1.2","ServerErrors":null}""" + "\n");
        Delete("info.err", "info.exit", "ps.err", "ps.exit");
        return this;
    }

    /// <summary>Docker not running: <c>docker info</c> prints the client's half and the server's
    /// error and exits 1, as the CLI does, and <c>docker ps</c> fails with it.</summary>
    public FakeDocker NotRunning(string reason)
    {
        Write("info.out", new JsonObject
        {
            ["ID"] = "",
            ["Containers"] = 0,
            ["MemTotal"] = 0,
            ["ServerErrors"] = new JsonArray(reason),
            ["ClientInfo"] = new JsonObject { ["Version"] = "29.1.2" },
        }.ToJsonString() + "\n");
        Write("info.err", $"ERROR: {reason}\n");
        Write("info.exit", "1");
        Write("ps.err", $"{reason}\n");
        Write("ps.exit", "1");
        return this;
    }

    /// <summary>Docker running, but <c>docker ps</c> failing with <paramref name="reason"/>, as it
    /// does while Docker Desktop is still starting.</summary>
    public FakeDocker ListFails(string reason)
    {
        Write("ps.err", $"{reason}\n");
        Write("ps.exit", "1");
        return this;
    }

    /// <summary>What <c>docker ps</c> lists, one <c>{{json .}}</c> line each.</summary>
    public FakeDocker Containers(params string[] lines)
    {
        Write("ps.out", string.Concat(lines.Select(line => line + "\n")));
        return this;
    }

    /// <summary>A container as <c>docker ps --format '{{json .}}'</c> prints one: its labels as one
    /// text, <c>key=value</c> joined by commas.</summary>
    public static string Container(string name, string state, string image, params (string Key, string Value)[] labels) =>
        new JsonObject
        {
            ["Command"] = "\"/usr/local/bin/devflow-worker\"",
            ["CreatedAt"] = "2026-11-29 09:00:00 +0000 UTC",
            ["ID"] = "4c01db0b339c",
            ["Image"] = image,
            ["Labels"] = string.Join(',', labels.Select(label => $"{label.Key}={label.Value}")),
            ["Names"] = name,
            ["State"] = state,
            ["Status"] = state == "running" ? "Up 2 hours" : "Exited (0) 5 minutes ago",
        }.ToJsonString();

    /// <summary>The image <paramref name="image"/> on the machine, as a build or a pull leaves
    /// it.</summary>
    public FakeDocker HasImage(string image)
    {
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "images"));
        File.WriteAllText(Path.Combine(_folder.FullName, "images", image.Replace('/', '_').Replace(':', '_')), "");
        File.AppendAllText(Path.Combine(_folder.FullName, "images.list"), image + "\n");
        return this;
    }

    /// <summary>The image of each container on the machine, the owner's too, as <c>docker ps
    /// --all --format '{{.Image}}'</c> prints them.</summary>
    public FakeDocker ImagesInUse(params string[] images)
    {
        Write("ps-images.out", string.Concat(images.Select(image => image + "\n")));
        return this;
    }

    /// <summary>A container named <paramref name="name"/> with <paramref name="labels"/>, as
    /// <c>docker container inspect --format '{{json .Config.Labels}}'</c> prints them.</summary>
    public FakeDocker Named(string name, params (string Key, string Value)[] labels)
    {
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "containers"));
        var json = new JsonObject();
        foreach (var (key, value) in labels)
        {
            json[key] = value;
        }

        File.WriteAllText(Path.Combine(_folder.FullName, "containers", name), json.ToJsonString() + "\n");
        return this;
    }

    /// <summary><c>docker <paramref name="command"/></c>, <c>build</c>, <c>run</c>, <c>rm</c> or
    /// <c>image-rm</c>, failing with <paramref name="error"/> on standard error.</summary>
    public FakeDocker Fails(string command, string error)
    {
        Write($"{command}.err", error.EndsWith('\n') ? error : error + "\n");
        Write($"{command}.exit", "1");
        return this;
    }

    /// <summary><c>docker <paramref name="command"/></c> succeeding again, after
    /// <see cref="Fails"/>.</summary>
    public FakeDocker Succeeds(string command)
    {
        Delete($"{command}.err", $"{command}.exit");
        return this;
    }

    /// <summary>The container <paramref name="name"/> last started at <paramref name="at"/>, as
    /// <c>docker container inspect --format '{{.State.StartedAt}}'</c> prints it.</summary>
    public FakeDocker Started(string name, string at)
    {
        Write($"started-{name}", at + "\n");
        return this;
    }

    /// <summary>What each <c>docker run</c> read as <c>DEVFLOW_PROJECT_KEY</c> from its
    /// environment, by the container's name, in order.</summary>
    public IReadOnlyList<(string Name, string Key)> RunKeys
    {
        get
        {
            var path = Path.Combine(_folder.FullName, "run.keys");
            return File.Exists(path)
                ? [.. File.ReadAllLines(path).Select(line => line.Split('\t')).Select(parts => (parts[0], parts[1]))]
                : [];
        }
    }

    /// <summary>What each <c>docker run</c> read as <c>TS_AUTHKEY</c> from its environment, by the
    /// container's name, in order: a Tailscale node's key.</summary>
    public IReadOnlyList<(string Name, string Key)> NodeKeys
    {
        get
        {
            var path = Path.Combine(_folder.FullName, "run.keys");
            return File.Exists(path)
                ? [.. File.ReadAllLines(path).Select(line => line.Split('\t')).Select(parts => (parts[0], parts.Length > 2 ? parts[2] : ""))]
                : [];
        }
    }

    /// <summary>What <c>docker ps --filter label=devflow.node_for</c> lists, one <c>{{json .}}</c>
    /// line each: the Tailscale nodes.</summary>
    public FakeDocker Nodes(params string[] lines)
    {
        Write("ps-nodes.out", string.Concat(lines.Select(line => line + "\n")));
        return this;
    }

    /// <summary><c>docker exec <paramref name="name"/> ...</c> printing <paramref name="output"/>
    /// and exiting <paramref name="exit"/>.</summary>
    public FakeDocker Exec(string name, string output, int exit = 0)
    {
        Write($"exec-{name}.out", output);
        Write($"exec-{name}.exit", exit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return this;
    }

    /// <summary><c>docker logs ... <paramref name="name"/></c> printing <paramref name="lines"/>.</summary>
    public FakeDocker Logs(string name, string lines)
    {
        Write($"logs-{name}.out", lines);
        return this;
    }

    /// <summary>What the last <c>docker build</c> read from standard input.</summary>
    public string BuildInput => File.ReadAllText(Path.Combine(_folder.FullName, "build.stdin"));

    /// <summary>What the last <c>docker build</c> of <paramref name="tag"/> read from standard
    /// input, as bytes, as a build context is.</summary>
    public byte[] BuildBytes(string tag) => File.ReadAllBytes(Path.Combine(_folder.FullName, "builds", tag.Replace('/', '_').Replace(':', '_')));

    /// <summary>Every file the fake holds, but its record of the keys <c>docker run</c> read, with
    /// what each holds.</summary>
    public IEnumerable<(string Path, string Text)> Files =>
        Directory.EnumerateFiles(_folder.FullName, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(path) != "run.keys")
            .Select(path => (path, File.ReadAllText(path)));

    /// <summary>Every call so far, each its arguments.</summary>
    public IReadOnlyList<string[]> Calls
    {
        get
        {
            var path = Path.Combine(_folder.FullName, "calls");
            return File.Exists(path)
                ? [.. File.ReadAllLines(path).Select(line => line.Split('\t')[..^1])]
                : [];
        }
    }

    public void Dispose() => _folder.Delete(recursive: true);

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_folder.FullName, name), text);

    private void Delete(params string[] names)
    {
        foreach (var name in names)
        {
            File.Delete(Path.Combine(_folder.FullName, name));
        }
    }
}

/// <summary>
/// The fake <c>codesign</c>, <c>FakeCodesign/codesign</c>, linked into a folder of its own: it
/// records each call, and signs by appending "signed ad hoc" to the file, or fails with what
/// <see cref="Fails"/> set. See the script.
/// </summary>
internal sealed class FakeCodesign : IDisposable
{
    /// <summary>What a signed file ends with.</summary>
    public const string Signed = "signed ad hoc";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("devflow-fake-codesign-");

    public FakeCodesign()
    {
        Support.LinkFake(Program, "FakeCodesign", "codesign");
    }

    public string Program => Path.Combine(_folder.FullName, "codesign");

    /// <summary>Signing fails from now on, with <paramref name="error"/> on standard error.</summary>
    public FakeCodesign Fails(string error)
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "codesign.err"), error + "\n");
        return this;
    }

    /// <summary>Every call so far, each its arguments.</summary>
    public IReadOnlyList<string[]> Calls
    {
        get
        {
            var path = Path.Combine(_folder.FullName, "calls");
            return File.Exists(path)
                ? [.. File.ReadAllLines(path).Select(line => line.Split('\t')[..^1])]
                : [];
        }
    }

    public void Dispose() => _folder.Delete(recursive: true);
}

/// <summary>
/// What the program wrote, read by <see cref="ToString"/> while it writes: a
/// <see cref="StringBuilder"/> read during a write can throw, so both take one lock. A
/// <see cref="TextWriter"/> writes everything through the overrides here, and a line in one of them.
/// </summary>
internal sealed class WrittenText : TextWriter
{
    private readonly Lock _lock = new();
    private readonly StringBuilder _text = new();

    public override Encoding Encoding => Encoding.Unicode;

    public override void Write(char value)
    {
        lock (_lock)
        {
            _text.Append(value);
        }
    }

    public override void Write(char[] buffer, int index, int count)
    {
        lock (_lock)
        {
            _text.Append(buffer, index, count);
        }
    }

    public override void Write(string? value)
    {
        lock (_lock)
        {
            _text.Append(value);
        }
    }

    public override void WriteLine(string? value) => Write(value + NewLine);

    public override string ToString()
    {
        lock (_lock)
        {
            return _text.ToString();
        }
    }
}

/// <summary>A call the program made, and what it was answered: the status, or the failure.</summary>
internal sealed record Call(string Path, string Body, string Answer);

/// <summary>
/// The line to Dev flow in process: passes every call on and records it with its status, unless
/// <see cref="Away"/>, or its path is <see cref="AwayFor"/>, when each fails as a connection
/// refused does. With <see cref="Release"/> set, <c>hello</c> is answered that release in place of
/// the one Dev flow was started with, as a Dev flow released since would answer.
/// </summary>
internal sealed class DevFlowLine(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly List<Call> _calls = [];
    private volatile bool _away;
    private volatile string? _awayFor;
    private volatile string? _release;

    public bool Away
    {
        get => _away;
        set => _away = value;
    }

    /// <summary>A path whose calls fail, as Dev flow going away just after an answer does.</summary>
    public string? AwayFor
    {
        get => _awayFor;
        set => _awayFor = value;
    }

    /// <summary>The release <c>hello</c> answers, when set.</summary>
    public string? Release
    {
        get => _release;
        set => _release = value;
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
        if (Away || path == AwayFor)
        {
            Record(new Call(path, body, "refused"));
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused", new SocketException((int)SocketError.ConnectionRefused));
        }

        var response = await base.SendAsync(request, cancellationToken);
        if (Release is { } release && path == Protocol.MachineApi.HelloPath && response.IsSuccessStatusCode)
        {
            response.Content = new StringContent(new JsonObject { ["release"] = release }.ToJsonString(), Encoding.UTF8, "application/json");
        }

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

/// <summary>
/// A fake clock that says each time something starts waiting on it, and for how long, so a test
/// moves time only once the program waits, and reads the waits it chose; the worker's tests' own.
/// </summary>
internal sealed class WatchedClock : FakeTimeProvider
{
    private readonly Channel<TimeSpan> _waits = Channel.CreateUnbounded<TimeSpan>();

    public WatchedClock()
        : base(new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero))
    {
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        if (period == Timeout.InfiniteTimeSpan)
        {
            _waits.Writer.TryWrite(dueTime);
        }

        return timer;
    }

    /// <summary>The next wait started, at most ten seconds of real time from now.</summary>
    public async Task<TimeSpan> NextWait() =>
        await _waits.Reader.ReadAsync(Support.Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), Support.Ct);

    /// <summary>Waits for the next wait, checks it is <paramref name="expected"/>, and lets it
    /// pass.</summary>
    public async Task Pass(TimeSpan expected)
    {
        Assert.Equal(expected, await NextWait());
        Advance(expected);
    }
}