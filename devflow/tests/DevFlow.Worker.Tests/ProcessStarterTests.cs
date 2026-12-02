using DevFlow.Worker.Agents;

using static DevFlow.Worker.Tests.Support;

namespace DevFlow.Worker.Tests;

/// <summary>
/// The real starter: the process gets exactly the environment given and nothing of the worker's,
/// so an <c>ANTHROPIC_API_KEY</c> the worker happens to hold cannot reach Claude Code; and a
/// process past its time limit is ended. Runs <c>/usr/bin/env</c> and <c>/bin/sh</c>, which every
/// machine the tests run on has.
/// </summary>
[Collection(nameof(ProcessEnvironment))]
public sealed class ProcessStarterTests
{
    [Fact]
    public async Task TheProcessGetsOnlyTheEnvironmentGiven()
    {
        System.Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "sk-ant-api03-must-not-reach-the-run");
        System.Environment.SetEnvironmentVariable("CLAUDE_CODE_SIMPLE", "1");
        try
        {
            var given = new Dictionary<string, string> { ["HOME"] = "/tmp", ["LANG"] = "C.UTF-8", ["ONLY_THIS"] = "yes" };

            var outcome = await new SystemProcessStarter(runAs: null, TimeProvider.System)
                .Run(new ProcessSpec("/usr/bin/env", [], Path.GetTempPath(), given), TimeSpan.FromSeconds(30), Ct);

            Assert.Equal(0, outcome.ExitCode);
            Assert.False(outcome.TimedOut);
            Assert.Equal(
                ["HOME=/tmp", "LANG=C.UTF-8", "ONLY_THIS=yes"],
                outcome.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);
            System.Environment.SetEnvironmentVariable("CLAUDE_CODE_SIMPLE", null);
        }
    }

    [Fact]
    public async Task ItKeepsStdoutStderrAndTheExitCode()
    {
        var outcome = await new SystemProcessStarter(runAs: null, TimeProvider.System)
            .Run(new ProcessSpec("/bin/sh", ["-c", "echo out; echo err >&2; exit 3"], Path.GetTempPath(), new Dictionary<string, string>()), TimeSpan.FromSeconds(30), Ct);

        Assert.Equal(new ProcessOutcome(3, "out\n", "err\n", false), outcome);
    }

    [Fact]
    public async Task LinesReachTheSinkAsTheyAreWritten()
    {
        // The program writes each line only once the sink has answered the one before, by a file it
        // waits for: were the lines handed over only when it ended, it would wait until its time
        // limit, and the outcome would say it timed out.
        var folder = Directory.CreateTempSubdirectory("devflow-lines-");
        try
        {
            var lines = new List<(ProcessStream Stream, string Text)>();
            var script = """
                echo one
                while [ ! -f go1 ]; do sleep 0.05; done
                echo two >&2
                while [ ! -f go2 ]; do sleep 0.05; done
                printf 'three'
                """;
            void Sink(ProcessStream stream, string text)
            {
                lock (lines)
                {
                    lines.Add((stream, text));
                    File.WriteAllText(Path.Combine(folder.FullName, $"go{lines.Count}"), "");
                }
            }

            var outcome = await new SystemProcessStarter(runAs: null, TimeProvider.System)
                .Run(new ProcessSpec("/bin/sh", ["-c", script], folder.FullName, new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }, Lines: Sink), TimeSpan.FromSeconds(30), Ct);

            Assert.False(outcome.TimedOut);
            Assert.Equal(0, outcome.ExitCode);
            Assert.Equal([(ProcessStream.Stdout, "one"), (ProcessStream.Stderr, "two"), (ProcessStream.Stdout, "three")], lines);
            // The outcome still holds all of both, exactly as written.
            Assert.Equal("one\nthree", outcome.Stdout);
            Assert.Equal("two\n", outcome.Stderr);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ALineSplitAcrossReadsIsOneLine()
    {
        // A line longer than any one read, with a carriage return before its end, is handed over
        // whole and without the return, and the outcome keeps both.
        var lines = new List<string>();
        var outcome = await new SystemProcessStarter(runAs: null, TimeProvider.System)
            .Run(
                new ProcessSpec("/bin/sh", ["-c", "head -c 20000 /dev/zero | tr '\\0' x; printf '\\r\\nend\\n'"], Path.GetTempPath(), new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }, Lines: (_, text) => lines.Add(text)),
                TimeSpan.FromSeconds(30),
                Ct);

        Assert.Equal([new string('x', 20000), "end"], lines);
        Assert.Equal(new string('x', 20000) + "\r\nend\n", outcome.Stdout);
    }

    [Fact]
    public async Task AProcessPastItsTimeLimitIsEnded()
    {
        var started = DateTimeOffset.UtcNow;

        var outcome = await new SystemProcessStarter(runAs: null, TimeProvider.System)
            .Run(new ProcessSpec("/bin/sh", ["-c", "echo started; sleep 60"], Path.GetTempPath(), new Dictionary<string, string>()), TimeSpan.FromSeconds(1), Ct);

        Assert.True(outcome.TimedOut);
        Assert.Equal("started\n", outcome.Stdout);
        Assert.True(DateTimeOffset.UtcNow - started < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task StoppingEndsTheProcessGently()
    {
        // The program and a process it started each say when SIGTERM reaches them: the program
        // then exits, and the process it started goes on, as one that ignores it would.
        var folder = Directory.CreateTempSubdirectory("devflow-stop-");
        try
        {
            var script = """
                trap 'echo program >> said; exit 0' TERM
                sh -c 'trap "echo child >> said" TERM; echo $$ > child.pid; while :; do sleep 0.1; done' &
                while [ ! -f child.pid ]; do sleep 0.05; done
                echo ready > ready
                wait
                """;
            var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
            using var stop = new CancellationTokenSource();
            var run = new SystemProcessStarter(runAs: null, time)
                .Run(new ProcessSpec("/bin/sh", ["-c", script], folder.FullName, new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }, Stop: stop.Token), TimeSpan.FromHours(1), Ct);
            await Until(() => File.Exists(Path.Combine(folder.FullName, "ready")));
            var child = int.Parse(File.ReadAllText(Path.Combine(folder.FullName, "child.pid")).Trim(), System.Globalization.CultureInfo.InvariantCulture);

            await stop.CancelAsync();

            // SIGTERM reached both, the program first or not.
            await Until(() => File.Exists(Path.Combine(folder.FullName, "said"))
                && File.ReadAllLines(Path.Combine(folder.FullName, "said")).Order(StringComparer.Ordinal).SequenceEqual(["child", "program"]));
            // Short of 10 seconds the child still runs, and the stop waits for it.
            time.Advance(TimeSpan.FromSeconds(9));
            await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
            Assert.False(run.IsCompleted);
            Assert.True(Alive(child));

            // At 10 seconds, SIGKILL.
            time.Advance(TimeSpan.FromSeconds(1));
            var outcome = await run.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            Assert.True(outcome.Stopped);
            Assert.False(outcome.TimedOut);
            await Until(() => !Alive(child));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TheStopGraceStartsBeforeTheSignal()
    {
        // `kill` is a stand in first on the worker's PATH: it says when it is called, and waits for
        // the test before it signals, so the clock moves while it still runs. The program ignores
        // SIGTERM, so only SIGKILL ends it.
        var folder = Directory.CreateTempSubdirectory("devflow-grace-").FullName;
        var path = System.Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
        var realKill = path.Split(':').Select(dir => Path.Combine(dir, "kill")).First(File.Exists);
        var bin = Directory.CreateDirectory(Path.Combine(folder, "bin")).FullName;
        var kills = Path.Combine(folder, "kills");
        var go = Path.Combine(folder, "go");
        File.WriteAllText(Path.Combine(bin, "kill"), $"#!/bin/sh\necho \"$2\" >> '{kills}'\nwhile [ ! -f '{go}' ]; do sleep 0.05; done\nexec '{realKill}' \"$@\"\n");
        Build.Bench.Executable(Path.Combine(bin, "kill"));
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        using var stop = new CancellationTokenSource();
        Task<ProcessOutcome>? run = null;
        System.Environment.SetEnvironmentVariable("PATH", $"{bin}:{path}");
        try
        {
            run = new SystemProcessStarter(runAs: null, time)
                .Run(new ProcessSpec("/bin/sh", ["-c", "trap '' TERM; echo $$ > program.pid; while :; do sleep 0.1; done"], folder, new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }, Stop: stop.Token), TimeSpan.FromHours(1), Ct);
            await Until(() => File.Exists(Path.Combine(folder, "program.pid")) && File.ReadAllText(Path.Combine(folder, "program.pid")).EndsWith('\n'));
            var program = int.Parse(File.ReadAllText(Path.Combine(folder, "program.pid")).Trim(), System.Globalization.CultureInfo.InvariantCulture);

            await stop.CancelAsync();

            // While `kill` still runs, 9 of the 10 seconds pass; then it signals.
            await Until(() => File.Exists(kills) && File.ReadAllLines(kills).SequenceEqual(["TERM"]));
            time.Advance(TimeSpan.FromSeconds(9));
            await File.WriteAllTextAsync(go, "", Ct);
            await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
            Assert.False(run.IsCompleted);
            Assert.True(Alive(program));

            // One more second is 10 from the start of the stop: SIGKILL.
            time.Advance(TimeSpan.FromSeconds(1));
            var outcome = await run.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            Assert.True(outcome.Stopped);
            Assert.Equal(["TERM", "KILL"], File.ReadAllLines(kills));
            await Until(() => !Alive(program));
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("PATH", path);
            // Whatever the test found, the stop's deadline passes, so the program is ended.
            File.WriteAllText(go, "");
            time.Advance(TimeSpan.FromMinutes(1));
            if (run is not null)
            {
                await Record.ExceptionAsync(() => run.WaitAsync(TimeSpan.FromSeconds(30), Ct));
            }

            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(25, Ct);
        }

        Assert.True(condition(), "it never happened");
    }

    /// <summary>Whether a process with the id runs and is not a zombie, by <c>ps</c>.</summary>
    private static bool Alive(int pid)
    {
        using var ps = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ps", ["-o", "stat=", "-p", pid.ToString(System.Globalization.CultureInfo.InvariantCulture)]) { RedirectStandardOutput = true })!;
        var stat = ps.StandardOutput.ReadToEnd().Trim();
        ps.WaitForExit();
        return stat.Length > 0 && !stat.StartsWith('Z');
    }
}

/// <summary>The tests that change the test process's own environment, run one at a time.</summary>
[CollectionDefinition(nameof(ProcessEnvironment), DisableParallelization = true)]
public sealed class ProcessEnvironment;