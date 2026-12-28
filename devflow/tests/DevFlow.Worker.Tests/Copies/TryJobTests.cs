using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Copies;
using DevFlow.Protocol;
using DevFlow.Tests.Copies;
using DevFlow.Worker.Agents;
using DevFlow.Worker.Build;
using DevFlow.Worker.Pages;
using DevFlow.Worker.Tests.Build;
using DevFlow.Worker.Try;

using Microsoft.Extensions.DependencyInjection;

using static DevFlow.Worker.Tests.Support;

// The tests below are named as the card that asked for them names them, #725, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Worker.Tests.Copies;

/// <summary>
/// A copy of a feature on the worker, in process against Dev flow with the fake code host's real
/// git: the worker of the copy's try slot is handed its run, clones the copy's commit afresh, starts
/// the project as the agent with <c>DEVFLOW=1</c> and <c>DEVFLOW_ORIGIN</c>, says the copy is up
/// once its address answers, and keeps it running until the copy is closed, or fails it, with its
/// last lines, when it does not start or stops by itself. Dev flow's side is
/// <c>DevFlow.Tests.Copies.CopyRunTests</c>. See "Trying a feature" in devflow/README.md.
/// </summary>
public sealed class TryJobTests
{
    private const string Start = "npm run dev";

    private const string Url = "http://localhost:5173/app";

    [Fact]
    public async Task A_copy_starts_the_commit_it_was_asked_for()
    {
        await using var bench = await Bench.Start();
        var asked = await bench.PushAsSomeoneElse("feature-10", "main", "The feature's work", ("feature.txt", "feature\n"));
        var copy = await Copy(bench, asked);
        // The branch moves after the copy was asked for: the copy is of the commit it was asked
        // for, which never moves.
        await bench.PushAsSomeoneElse("feature-10", "feature-10", "A later commit", ("later.txt", "later\n"));
        string? startedAt = null;
        bench.Starter.OnStart = async spec => startedAt = await Bench.Git(spec.WorkingDirectory, "rev-parse", "HEAD");
        var before = await bench.Refs();

        var running = copy.Run();
        await UpOrEnded(bench, copy, running);

        // Started at exactly that commit, as the agent's start, and up at its origin with the path
        // of the project's url.
        Assert.Equal(asked, startedAt);
        var project = Assert.Single(bench.Starter.Started);
        Assert.Equal(["-c", Start], project.Spec.Arguments);
        Assert.Equal(bench.Folders.For(copy.JobId).Pages, project.Spec.WorkingDirectory);
        var up = await CopyRuns.Copy(bench.Jobs, copy.Id);
        Assert.Equal(CopyStates.Up, up.State);
        Assert.Equal(CopyRuns.Origin + "/app", up.Address);
        Assert.Contains(bench.Probe.Asked, asked => asked.AbsoluteUri == Url);

        await Close(bench, copy, running);

        // Closed, the project was ended, and the run ended as told; nothing was pushed, and the
        // job's folders are gone.
        Assert.Equal(1, project.Ends);
        Assert.Equal("stopped", (string)bench.SentResult(copy.JobId)["outcome"]!);
        var run = await CopyRuns.Run(bench.Jobs, copy.Id);
        Assert.Equal("ended", run!.Result);
        Assert.Equal(before, await bench.Refs());
        Assert.Null(copy.Agent.Given);
        Assert.Empty(Bench.Files(bench.Folders.Work));
        Assert.Empty(Bench.Files(bench.Folders.Secrets));
    }

    [Fact]
    public async Task A_copy_runs_until_it_is_ended_and_leaves_nothing_running()
    {
        // setsid is util-linux's, in the image and on Linux; macOS has none.
        Assert.SkipUnless(File.Exists("/usr/bin/setsid") || File.Exists("/bin/setsid"), "setsid is not on this machine; CI runs this on Linux");
        await using var bench = await Bench.Start();
        var commit = await bench.PushAsSomeoneElse("feature-10", "main", "The feature's work", ("feature.txt", "feature\n"));
        var pids = Path.Combine(bench.Root, "pids");
        // A server left in the background, one detached from its parent, and the start itself, each
        // ignoring the first signal, so only the second ends them.
        var start = $"trap '' TERM; (trap '' TERM; sleep 300) & echo $! >> {pids}; (trap '' TERM; sleep 300 & echo $! >> {pids}); echo $$ >> {pids}; echo up; while :; do sleep 1; done";
        var copy = await Copy(bench, commit, start, real: true);

        var running = copy.Run();
        await UpOrEnded(bench, copy, running);
        await Real(() => File.Exists(pids) && File.ReadAllLines(pids).Length == 3);
        var started = File.ReadAllLines(pids).Select(int.Parse).ToList();

        // It runs on, hour after hour of the worker's clock, until it is told to stop.
        for (var i = 0; i < 20; i++)
        {
            bench.Clock.Advance(TimeSpan.FromMinutes(10));
            await Task.Delay(TimeSpan.FromMilliseconds(25), Ct);
        }

        Assert.False(running.IsCompleted);
        Assert.All(started, pid => Assert.True(Alive(pid), $"{pid} should run"));
        Assert.Equal(CopyStates.Up, (await CopyRuns.Copy(bench.Jobs, copy.Id)).State);

        await Close(bench, copy, running);

        // Its whole group is gone, what ignored the first signal too.
        Assert.All(started, pid => Assert.False(Alive(pid), $"{pid} should have ended"));
        Assert.Equal("stopped", (string)bench.SentResult(copy.JobId)["outcome"]!);
        Assert.Contains("up", bench.Logged("check", copy.JobId));
    }

    [Fact]
    public async Task The_project_is_started_as_agent_and_sees_no_key()
    {
        await using var bench = await Bench.Start();
        var commit = await bench.PushAsSomeoneElse("feature-10", "main", "The feature's work", ("feature.txt", "feature\n"));
        var copy = await Copy(bench, commit);
        var job = JsonNode.Parse(copy.Job.GetRawText())!;
        string[] secrets = [copy.Key, bench.Jobs.Key, (string)job["push_key"]!, DevFlow.Tests.Jobs.Jobs.ClaudeToken, DevFlow.Tests.Jobs.Jobs.ApiKey];
        var readable = new List<string>();
        bench.Starter.OnStart = _ =>
        {
            // What the agent can read while its project runs: its working folders and the bundles
            // handed to it, and its home.
            readable.AddRange(new[] { bench.Folders.Work, bench.Folders.Handover, bench.User.Home }.SelectMany(Bench.Files).Select(file => file.Text));
            return Task.CompletedTask;
        };

        var running = copy.Run();
        await UpOrEnded(bench, copy, running);
        await Close(bench, copy, running);

        // Its environment is built from nothing: the agent's home, PATH and LANG, DEVFLOW=1, the
        // origin and its build cache; none of the keys and no Claude login.
        var project = Assert.Single(bench.Starter.Started);
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["HOME"] = bench.User.Home,
                ["PATH"] = bench.User.Path,
                ["LANG"] = "C.UTF-8",
                ["DEVFLOW"] = "1",
                [TryJob.OriginVariable] = CopyRuns.Origin,
                [BuildJob.CacheDirVariable] = bench.User.Cache,
            },
            project.Spec.Environment);
        Assert.Null(job["credential"]);
        Assert.NotEmpty(readable);
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(project.Spec.Environment.Values, value => value.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(readable, text => text.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(bench.Logged("system", copy.JobId), line => line.Contains(secret, StringComparison.Ordinal));
        }

        // In the image, the project's start is the agent's, through setpriv and setsid.
        var tools = WorkerProgram.Tools(TimeProvider.System, new WorkerLog(TextWriter.Null, TimeProvider.System));
        Assert.Equal("agent", Assert.IsType<SystemBackgroundStarter>(tools.Pages.Starter).RunAs);
    }

    [Fact]
    public async Task A_start_that_fails_says_so_with_its_last_lines()
    {
        await using var bench = await Bench.Start();
        var commit = await bench.PushAsSomeoneElse("feature-10", "main", "The feature's work", ("feature.txt", "feature\n"));
        var copy = await Copy(bench, commit);
        bench.Probe.Answer = _ => throw new HttpRequestException("refused");
        bench.Starter.Output = "compiling the platform\nerror: port 5173 is already taken\n";
        bench.Starter.ExitCode = 3;

        var running = copy.Run();
        await bench.MoveUntil(() => running.IsCompleted);
        await running;

        var failure = bench.SentResult(copy.JobId)["failure"]!;
        Assert.Contains("exited with 3", (string)failure["reason"]!, StringComparison.Ordinal);
        Assert.Contains("error: port 5173 is already taken", (string)failure["reason"]!, StringComparison.Ordinal);
        var ended = await CopyRuns.Copy(bench.Jobs, copy.Id);
        Assert.Equal(CopyStates.Failed, ended.State);
        Assert.Contains("error: port 5173 is already taken", ended.Problem, StringComparison.Ordinal);
        Assert.Equal("failed", (await CopyRuns.Run(bench.Jobs, copy.Id))!.Result);
        // Its output is the run's log, as it came.
        Assert.Contains("error: port 5173 is already taken", bench.Logged("check", copy.JobId));
        Assert.Equal(1, Assert.Single(bench.Starter.Started).Ends);
    }

    [Fact]
    public async Task One_that_never_answers_fails_after_its_limit()
    {
        await using var bench = await Bench.Start();
        var commit = await bench.PushAsSomeoneElse("feature-10", "main", "The feature's work", ("feature.txt", "feature\n"));
        var copy = await Copy(bench, commit);
        bench.Probe.Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);
        bench.Starter.Output = "still compiling\n";

        var running = copy.Run();
        // Its limit counts from its first ask, once the commit is fetched and the project started,
        // which take real time: the clock moves only once it asks, or it passes a limit not begun.
        for (var i = 0; i < 6000 && bench.Probe.Asks == 0 && !running.IsCompleted; i++)
        {
            await Task.Delay(10, Ct);
        }

        Assert.True(bench.Probe.Asks > 0, "the copy did not ask its url within a minute");
        // Past the three minutes a build's pictures wait, it still waits: a first start compiles.
        await Move(bench, TimeSpan.FromMinutes(10));
        Assert.False(running.IsCompleted);
        await Move(bench, TryJob.UpWithin, until: () => running.IsCompleted);
        // Failed rather than waited for: with the clock no longer moved, nothing would end it.
        Assert.True(running.IsCompleted, "the copy still waits past its limit");
        await running;

        var reason = (string)bench.SentResult(copy.JobId)["failure"]!["reason"]!;
        Assert.Contains("did not answer at http://localhost:5173/app within 30 minutes", reason, StringComparison.Ordinal);
        Assert.Contains("still compiling", reason, StringComparison.Ordinal);
        Assert.Equal(CopyStates.Failed, (await CopyRuns.Copy(bench.Jobs, copy.Id)).State);
        Assert.Equal(1, Assert.Single(bench.Starter.Started).Ends);
    }

    [Fact]
    public async Task A_project_that_stops_by_itself_ends_the_copy_as_failed()
    {
        await using var bench = await Bench.Start();
        var commit = await bench.PushAsSomeoneElse("feature-10", "main", "The feature's work", ("feature.txt", "feature\n"));
        var copy = await Copy(bench, commit);

        var running = copy.Run();
        await UpOrEnded(bench, copy, running);
        // Up, its start exits, with 0 even: a copy runs while its start does.
        bench.Starter.Output = "server closed\n";
        bench.Starter.ExitCode = 0;
        await bench.MoveUntil(() => running.IsCompleted);
        await running;

        var reason = (string)bench.SentResult(copy.JobId)["failure"]!["reason"]!;
        Assert.Contains("stopped by itself", reason, StringComparison.Ordinal);
        Assert.Contains("server closed", reason, StringComparison.Ordinal);
        var ended = await CopyRuns.Copy(bench.Jobs, copy.Id);
        Assert.Equal(CopyStates.Failed, ended.State);
        Assert.Contains("stopped by itself", ended.Problem, StringComparison.Ordinal);
        Assert.Equal("failed", (await CopyRuns.Run(bench.Jobs, copy.Id))!.Result);
        Assert.False(await CopyRuns.SlotWanted(bench.Jobs, copy.Slot));
        Assert.Equal(1, Assert.Single(bench.Starter.Started).Ends);
    }

    /// <summary>A copy of <paramref name="commit"/> as far as its run handed to its try slot's worker:
    /// the job, as it came, and the worker's job that runs it, with a starter of the bench's, or a real
    /// one in a group of its own with <paramref name="real"/>.</summary>
    private static async Task<CopyUnderTest> Copy(Bench bench, string commit, string start = Start, bool real = false)
    {
        var started = await CopyRuns.Start(bench.Jobs, commit, start, Url);
        await CopyRuns.Hello(bench.Jobs, started.Key, commit);
        var settings = WorkerSettings.Load(Environment(("DEVFLOW_URL", bench.Jobs.Routes.App.Server.BaseAddress.ToString()), ("DEVFLOW_PROJECT_KEY", started.Key)), out _)!;
        var http = DevFlowClient.CreateHttpClient(settings, bench.Handler);
        var client = new DevFlowClient(http);
        var next = await client.NextJob(new NextJobRequest(CopyRuns.TryWorker), Ct);
        Assert.Equal(AnswerKind.Job, next.Kind);
        var pages = real ? bench.Pages with { Starter = new SystemBackgroundStarter(null, TimeProvider.System) } : bench.Pages;
        var agent = new ScriptedAgent((_, _) => Task.CompletedTask);
        var job = new TryJob(client, CopyRuns.TryWorker, new JobTools(agent, bench.AsRoot, bench.AsAgent, bench.Folders, bench.User, pages), bench.Clock, new WorkerLog(TextWriter.Synchronized(new StringWriter(bench.Log)), bench.Clock));
        return new CopyUnderTest(started.Copy, started.Slot, started.Key, next.Body, next.Body.GetProperty("job_id").GetGuid(), job, agent, http);
    }

    /// <summary>Moves the worker's clock until the copy is up or its run ended.</summary>
    private static async Task UpOrEnded(Bench bench, CopyUnderTest copy, Task running)
    {
        for (var i = 0; i < 400 && !running.IsCompleted && (await CopyRuns.Copy(bench.Jobs, copy.Id)).State != CopyStates.Up; i++)
        {
            bench.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(TimeSpan.FromMilliseconds(25), Ct);
        }

        Assert.False(running.IsCompleted, "the copy's run ended before it was up");
        Assert.Equal(CopyStates.Up, (await CopyRuns.Copy(bench.Jobs, copy.Id)).State);
    }

    /// <summary>The owner closes the copy, and the worker's clock moves, so its log posts and hears
    /// stop, until the run has ended, within half a minute of real time for a group's grace.</summary>
    private static async Task Close(Bench bench, CopyUnderTest copy, Task running)
    {
        Assert.True(await bench.Jobs.Routes.App.Services.GetRequiredService<CopyStore>().Close(DevFlow.Tests.Jobs.Jobs.User, Ct));
        Assert.True((await CopyRuns.Run(bench.Jobs, copy.Id))!.StopAsked);
        for (var i = 0; i < 1200 && !running.IsCompleted; i++)
        {
            bench.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(TimeSpan.FromMilliseconds(25), Ct);
        }

        Assert.True(running.IsCompleted, "the copy's run did not end once it was closed");
        await running;
    }

    /// <summary>Moves the worker's clock by <paramref name="by"/>, half a minute at a time, or until
    /// <paramref name="until"/>.</summary>
    private static async Task Move(Bench bench, TimeSpan by, Func<bool>? until = null)
    {
        for (var moved = TimeSpan.Zero; moved <= by && until?.Invoke() != true; moved += TimeSpan.FromSeconds(30))
        {
            bench.Clock.Advance(TimeSpan.FromSeconds(30));
            await Task.Delay(TimeSpan.FromMilliseconds(25), Ct);
        }

        for (var i = 0; i < 200 && until is not null && !until(); i++)
        {
            bench.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(TimeSpan.FromMilliseconds(25), Ct);
        }
    }

    /// <summary>Waits, in real time, at most ten seconds, until <paramref name="done"/>.</summary>
    private static async Task Real(Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++)
        {
            await Task.Delay(10, Ct);
        }

        Assert.True(done(), "it did not happen within ten seconds");
    }

    private static bool Alive(int pid)
    {
        using var kill = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("kill", ["-0", pid.ToString(System.Globalization.CultureInfo.InvariantCulture)]) { RedirectStandardError = true })!;
        kill.WaitForExit();
        return kill.ExitCode == 0;
    }

    /// <summary>A copy handed to its worker: the copy, its try slot and that slot's key, the job as
    /// it came, and the worker's job that runs it.</summary>
    private sealed record CopyUnderTest(Guid Id, Guid Slot, string Key, JsonElement Job, Guid JobId, TryJob Worker, ScriptedAgent Agent, HttpClient Http)
    {
        public Task Run() => Task.Run(() => Worker.Run(Job, Ct), Ct);
    }
}