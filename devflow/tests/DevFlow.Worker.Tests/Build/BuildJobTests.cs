using System.Diagnostics;
using System.Text.Json.Nodes;

using DevFlow.CodeHost;
using DevFlow.Worker.Agents;
using DevFlow.Worker.Build;

using static DevFlow.Worker.Tests.Support;

namespace DevFlow.Worker.Tests.Build;

using Jobs = DevFlow.Tests.Jobs.Jobs;

/// <summary>
/// A worker carrying a build job through, against Dev flow in process and the fake code host's real
/// git repository: the clean working copy, the agent, the check on a clean copy of its last
/// commit, the push and the result, and nothing left behind. See "The worker" in
/// devflow/README.md.
/// </summary>
public sealed class BuildJobTests
{
    [Fact]
    public async Task ACardIsBuiltCheckedAndPushed()
    {
        await using var bench = await Bench.Start(check: $"git rev-parse HEAD > '{Bench.Out}' && test -f greeting.txt");
        string? committed = null;
        var agent = new ScriptedAgent(async (run, _) => committed = await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting"));

        var job = await bench.RunJob(agent);

        // The agent worked in its copy of the job's branch, with the job's brief and limits.
        var jobId = job.GetProperty("job_id").GetGuid();
        Assert.Equal(bench.Folders.For(jobId).Copy, agent.Given!.WorkingDirectory);
        Assert.Equal(job.GetProperty("brief").GetString(), agent.Given.Brief);
        Assert.Equal(new AgentLimits(200, 25m, TimeSpan.FromMinutes(90)), agent.Given.Limits);
        Assert.Equal(Jobs.ClaudeToken, agent.Given.Credential.Reveal());

        // The branch is on the remote at the agent's commit, made as the app's bot.
        var head = await bench.RemoteHead();
        Assert.Equal(committed, head);
        Assert.Equal(
            $"Add the greeting|{FakeCodeHost.AppLogin}|{FakeCodeHost.AppEmail}|{FakeCodeHost.AppLogin}",
            await Bench.Git(bench.Remote, "log", "-1", "--format=%s|%an|%ae|%cn", head!));

        // The check ran on that commit.
        Assert.Equal(head, (await File.ReadAllTextAsync(bench.OutFile, Ct)).Trim());

        // Dev flow recorded the result with the head commit and the check's exit code.
        var recorded = await bench.Run();
        Assert.Equal("succeeded", recorded.Result);
        Assert.Equal(head, recorded.HeadCommit);
        Assert.Equal(0, recorded.CheckExitCode);
        Assert.Equal(Bench.Branch, recorded.Branch);
        Assert.Equal("oauth_token", recorded.AuthMethod);
        Assert.Equal("a warning\n", recorded.Stderr);
        Assert.NotNull(recorded.CheckingAt);
        Assert.Equal("checking", (await bench.Jobs.Card(1)).State);

        // Nothing of the job is left.
        Assert.Empty(Directory.EnumerateFileSystemEntries(bench.Folders.Secrets));
        Assert.Empty(Directory.EnumerateFileSystemEntries(bench.Folders.Handover));
        Assert.Empty(Directory.EnumerateFileSystemEntries(bench.Folders.Work));
    }

    [Fact]
    public async Task TheCheckRunsOnACleanCopyOfTheCommit()
    {
        await using var bench = await Bench.Start(check: $"pwd > '{Bench.Out}' && ls -A >> '{Bench.Out}' && test ! -e build/stale.txt");
        var agent = new ScriptedAgent(async (run, _) =>
        {
            await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting");
            // Left behind in the copy, uncommitted and untracked: ignored by the project.
            await ScriptedAgent.Write(run, "build/stale.txt", "a build the check must not see\n");
            Assert.Contains("build/", await Bench.Git(run.WorkingDirectory, "status", "--porcelain", "--ignored"), StringComparison.Ordinal);
        });

        var job = await bench.RunJob(agent);

        var lines = (await File.ReadAllLinesAsync(bench.OutFile, Ct)).ToList();
        var paths = bench.Folders.For(job.GetProperty("job_id").GetGuid());
        // pwd answers the folder as the system resolves it, which on macOS is under /private.
        Assert.EndsWith(paths.Check, lines[0], StringComparison.Ordinal);
        Assert.Contains("greeting.txt", lines);
        Assert.DoesNotContain("build", lines);
        Assert.Equal(0, (await bench.Run()).CheckExitCode);
        Assert.Equal("succeeded", (await bench.Run()).Result);
    }

    [Fact]
    public async Task AFailingCheckIsReportedAndTheBranchIsStillPushed()
    {
        // 302 lines, the last on standard error, so only the last 200 are kept.
        await using var bench = await Bench.Start(check: "echo first; i=1; while [ $i -le 300 ]; do echo line $i; i=$((i+1)); done; echo boom >&2; exit 3");
        string? committed = null;
        var agent = new ScriptedAgent(async (run, _) => committed = await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting"));

        await bench.RunJob(agent);

        var check = bench.SentResult()["check"]!;
        Assert.Equal(3, (int)check["exit_code"]!);
        var output = ((string)check["output"]!).TrimEnd('\n').Split('\n');
        Assert.Equal(200, output.Length);
        Assert.Equal("line 102", output[0]);
        Assert.Equal("boom", output[^1]);

        var recorded = await bench.Run();
        Assert.Equal("check_failed", recorded.Result);
        Assert.Equal(3, recorded.CheckExitCode);
        Assert.Equal(committed, recorded.HeadCommit);
        Assert.Equal(committed, await bench.RemoteHead());
        // A first failure in the card runs it again, see "Stops".
        var card = await bench.Jobs.Card(1);
        Assert.Equal("queued", card.State);
        Assert.Equal(DevFlow.Jobs.RunStore.Again("The check failed with exit code 3"), card.Reason);
    }

    [Fact]
    public async Task AFailedTestFarAboveTheLastLinesIsSentAndKept()
    {
        // The failed test at line 3, then 300 lines, so it is not among the last 200.
        await using var bench = await Bench.Start(check:
            "echo first; echo '  Failed Cards.ReadsACard [4 ms]'; echo '  Error Message: expected 1'; i=1; while [ $i -le 300 ]; do echo line $i; i=$((i+1)); done; exit 1");
        var agent = new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting"));

        await bench.RunJob(agent);

        var check = bench.SentResult()["check"]!;
        Assert.DoesNotContain("Cards.ReadsACard", (string)check["output"]!, StringComparison.Ordinal);
        var failures = (string)check["failures"]!;
        Assert.Contains("Failed Cards.ReadsACard [4 ms]", failures, StringComparison.Ordinal);
        Assert.Contains("Error Message: expected 1", failures, StringComparison.Ordinal);
        Assert.Contains("Lines 1 to 12 of 303:", failures, StringComparison.Ordinal);
        var recorded = await bench.Run();
        Assert.Equal("check_failed", recorded.Result);
        Assert.Equal(failures, recorded.CheckFailures);
    }

    [Fact]
    public async Task APassedCheckSendsNoFailuresAndAFailedOneWithNoneKnownSendsThemEmpty()
    {
        await using (var passing = await Bench.Start(check: "echo 'FAIL looks like one'; exit 0"))
        {
            await passing.RunJob(new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting")));
            Assert.Null(passing.SentResult()["check"]!["failures"]);
            Assert.Null((await passing.Run()).CheckFailures);
        }

        await using var failing = await Bench.Start(check: "echo something went wrong; exit 2");
        await failing.RunJob(new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting")));
        Assert.Equal("", (string)failing.SentResult()["check"]!["failures"]!);
        Assert.Equal("", (await failing.Run()).CheckFailures);
    }

    [Fact]
    public async Task WorkChangingAWorkflowIsNotPushedUnlessAllowed()
    {
        const string Workflow = ".github/workflows/ci.yml";
        var off = $"The work changes {Workflow}, which this project does not let agents push: turn on \"Agents may change CI\" in the project's settings to allow it";
        var notGranted = $"The work changes {Workflow}, and this project lets agents change CI, but GitHub has not granted this app Workflows for the repository: accept it on the app's installation page";
        Assert.Equal(off, DevFlow.Protocol.CiChanges.Refusal(DevFlow.Protocol.CiChanges.Off, Workflow));
        Assert.Equal(notGranted, DevFlow.Protocol.CiChanges.Refusal(DevFlow.Protocol.CiChanges.NotGranted, Workflow));

        // With off, work that adds, changes, deletes or renames a workflow, a rename's old path and
        // any case of the folders included, is not pushed, and fails in the card naming it.
        (string Named, Func<AgentRun, Task> Work, bool Seeded)[] changes =
        [
            (".github/workflows/lint.yml", run => ScriptedAgent.Commit(run, ".github/workflows/lint.yml", "name: lint\n", "Add a lint"), true),
            (Workflow, run => ScriptedAgent.Commit(run, Workflow, "name: changed\n", "Change CI"), true),
            (Workflow, async run =>
            {
                await Bench.Git(run.WorkingDirectory, "rm", "--quiet", "--", Workflow);
                await Bench.Git(run.WorkingDirectory, "commit", "--quiet", "-m", "Remove CI");
            }, true),
            (Workflow, async run =>
            {
                Directory.CreateDirectory(Path.Combine(run.WorkingDirectory, "old"));
                await Bench.Git(run.WorkingDirectory, "mv", "--", Workflow, "old/ci.yml");
                await Bench.Git(run.WorkingDirectory, "commit", "--quiet", "-m", "Move CI away");
            }, true),
            (".GitHub/Workflows/release.yml", run => ScriptedAgent.Commit(run, ".GitHub/Workflows/release.yml", "name: release\n", "Add a release"), false),
        ];
        foreach (var (named, work, seeded) in changes)
        {
            // The default branch has a workflow to change, delete or rename, and only the work counts;
            // but none for the folders in another case, which a filesystem that ignores case, as a
            // Mac's does, would write into the folder there is.
            await using var bench = await Bench.Start(before: bench => seeded ? bench.PushAsSomeoneElse("main", "main", "Add CI", (Workflow, "name: ci\n")) : Task.CompletedTask);
            await bench.RunJob(new ScriptedAgent(async (run, _) =>
            {
                await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting");
                await work(run);
            }));

            Assert.Null(await bench.RemoteHead());
            var reason = DevFlow.Protocol.CiChanges.Refusal(DevFlow.Protocol.CiChanges.Off, named);
            var recorded = await bench.Run();
            Assert.Equal("failed_in_card", recorded.Result);
            // Dev flow words a build's failure in the card as it words any.
            Assert.Equal($"The run failed: {reason}", recorded.Reason);
            Assert.Equal(DevFlow.Jobs.RunStore.Again($"The run failed: {reason}"), (await bench.Jobs.Card(1)).Reason);
            Assert.Contains(reason, bench.SentResult()["failure"]!["reason"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.True(bench.SentResult()["failure"]!["in_card"]!.GetValue<bool>());
        }

        // With not_granted, the same, with the reason that says to accept the permission.
        await using (var bench = await Bench.Start(before: async bench =>
        {
            await DevFlow.Tests.Jobs.DispatchTests.CiSetting(bench.Jobs, true);
            DevFlow.Tests.Jobs.DispatchTests.Grant(bench.Jobs, FakeInstallation.Read);
        }))
        {
            var job = await bench.RunJob(new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, Workflow, "name: ci\n", "Add CI")));
            Assert.Equal(DevFlow.Protocol.CiChanges.NotGranted, job.GetProperty("ci_changes").GetString());
            Assert.Null(await bench.RemoteHead());
            var recorded = await bench.Run();
            Assert.Equal("failed_in_card", recorded.Result);
            Assert.Equal($"The run failed: {notGranted}", recorded.Reason);
        }

        // With allowed, it is pushed, with a key that may change workflows.
        await using (var bench = await Bench.Start(before: async bench =>
        {
            await DevFlow.Tests.Jobs.DispatchTests.CiSetting(bench.Jobs, true);
            DevFlow.Tests.Jobs.DispatchTests.Grant(bench.Jobs, FakeInstallation.Write);
        }))
        {
            string? committed = null;
            var job = await bench.RunJob(new ScriptedAgent(async (run, _) => committed = await ScriptedAgent.Commit(run, Workflow, "name: ci\n", "Add CI")));
            Assert.Equal(DevFlow.Protocol.CiChanges.Allowed, job.GetProperty("ci_changes").GetString());
            Assert.Equal(committed, await bench.RemoteHead());
            Assert.Equal("succeeded", (await bench.Run()).Result);
        }
    }

    [Fact]
    public async Task WorkOutsideWorkflowsIsPushedAsBefore()
    {
        // With off, a change elsewhere under .github/ is pushed: the rule that every change under
        // .github/ waits for the owner sends it to him at merge.
        foreach (var path in new[] { ".github/actions/x/action.yml", ".github/dependabot.yml" })
        {
            await using var bench = await Bench.Start();
            string? committed = null;
            var job = await bench.RunJob(new ScriptedAgent(async (run, _) => committed = await ScriptedAgent.Commit(run, path, "version: 2\n", "Change the repository's settings")));

            Assert.Equal(DevFlow.Protocol.CiChanges.Off, job.GetProperty("ci_changes").GetString());
            Assert.Equal(committed, await bench.RemoteHead());
            Assert.Equal("succeeded", (await bench.Run()).Result);
        }
    }

    [Fact]
    public async Task WorkLeftUncommittedIsKept()
    {
        await using var bench = await Bench.Start(check: "test -f notes/todo.txt && grep -q changed README.md");
        var agent = new ScriptedAgent(async (run, _) =>
        {
            await ScriptedAgent.Write(run, "notes/todo.txt", "Count the habits\n");
            await ScriptedAgent.Write(run, "README.md", "# The project, changed\n");
        });

        await bench.RunJob(agent);

        var head = await bench.RemoteHead();
        Assert.NotNull(head);
        Assert.Equal(
            $"Work the agent left uncommitted|{FakeCodeHost.AppLogin}",
            await Bench.Git(bench.Remote, "log", "-1", "--format=%s|%an", head!));
        Assert.Equal("Count the habits", await Bench.Git(bench.Remote, "show", $"{head}:notes/todo.txt"));
        Assert.Equal("The first commit", await Bench.Git(bench.Remote, "log", "-1", "--format=%s", $"{head}^"));

        // It was committed as the agent, in its copy, before the check, which passed on it.
        var commit = Assert.Single(bench.AsAgent.Started, started => started.Spec.Arguments.Contains("commit"));
        Assert.EndsWith("/copy", commit.Spec.WorkingDirectory, StringComparison.Ordinal);
        Assert.Contains("Work the agent left uncommitted", commit.Spec.Arguments);
        var recorded = await bench.Run();
        Assert.Equal(0, recorded.CheckExitCode);
        Assert.Equal(head, recorded.HeadCommit);
    }

    [Fact]
    public async Task AnExistingBranchIsContinued()
    {
        string? earlier = null;
        await using var bench = await Bench.Start(before: async bench =>
            earlier = await bench.PushAsSomeoneElse(Bench.Branch, "main", "Work from a lost run", ("earlier.txt", "from before\n")));
        var agent = new ScriptedAgent(async (run, _) =>
        {
            Assert.Equal("from before\n", await File.ReadAllTextAsync(Path.Combine(run.WorkingDirectory, "earlier.txt"), Ct));
            Assert.Equal(Bench.Branch, await Bench.Git(run.WorkingDirectory, "branch", "--show-current"));
            await ScriptedAgent.Commit(run, "later.txt", "and after\n", "Finish the work");
        });

        await bench.RunJob(agent);

        var head = await bench.RemoteHead();
        Assert.Equal(earlier, await Bench.Git(bench.Remote, "rev-parse", $"{head}^"));
        Assert.Equal("Finish the work", await Bench.Git(bench.Remote, "log", "-1", "--format=%s", head!));
        Assert.Equal("succeeded", (await bench.Run()).Result);
    }

    [Fact]
    public async Task TheTimeLimitEndsTheAgent()
    {
        await using var bench = await Bench.Start();
        var pidFile = Path.Combine(bench.Root, "agent.pid");
        string? committed = null;
        var agent = new ScriptedAgent(async (run, cancellationToken) =>
        {
            committed = await ScriptedAgent.Commit(run, "partial.txt", "half done\n", "Do half of it");
            // An agent that never returns: its process sleeps until it is ended.
            await new SystemProcessStarter(null, TimeProvider.System).Run(
                new ProcessSpec("sh", ["-c", $"echo $$ > '{pidFile}'; exec sleep 600"], run.WorkingDirectory, new Dictionary<string, string> { ["PATH"] = bench.User.Path }),
                Timeout.InfiniteTimeSpan,
                cancellationToken);
        });
        var job = await bench.NextJob();

        var running = bench.Build(agent).Run(job, Ct);
        var pid = await WaitForPid(pidFile);
        Assert.False(running.IsCompleted);
        bench.Clock.Advance(TimeSpan.FromMinutes(90));
        await running.WaitAsync(TimeSpan.FromMinutes(1), Ct);

        // The process is ended, the run is a failure in the card, and the commit is pushed.
        Assert.False(Alive(pid));
        var recorded = await bench.Run();
        Assert.Equal("failed_in_card", recorded.Result);
        Assert.Contains("time limit of 90 minutes", recorded.Reason, StringComparison.Ordinal);
        Assert.Null(recorded.CheckExitCode);
        Assert.Equal(committed, recorded.HeadCommit);
        Assert.Equal(committed, await bench.RemoteHead());
        Assert.Equal("stopped", (await bench.Jobs.Card(1)).State);
    }

    [Fact]
    public async Task TheWorkerIsSeenWhileItsCheckRuns()
    {
        // A check that runs until the test lets it end, telling it when it has started.
        await using var bench = await Bench.Start(check: $"touch '{Bench.Out}.started'; while [ ! -e '{Bench.Out}.end' ]; do sleep 0.05; done");
        var agent = new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting"));
        var job = await bench.NextJob();
        int Progress() => bench.Handler.Calls.Count(call => call.Path.EndsWith("/progress", StringComparison.Ordinal));

        var running = bench.Build(agent).Run(job, Ct);
        try
        {
            await Until(() => File.Exists($"{bench.OutFile}.started"));
            Assert.Equal(1, Progress());

            // Every 5 minutes it says again that the check runs, which marks it seen, so a check
            // longer than Dev flow's quiet window never makes its run look lost.
            await FiveMinutesLater(bench, Progress, 2);
            await FiveMinutesLater(bench, Progress, 3);
        }
        finally
        {
            // The check ends whatever happened, so no process outlives the test.
            await File.WriteAllTextAsync($"{bench.OutFile}.end", "", Ct);
            await running.WaitAsync(TimeSpan.FromMinutes(1), Ct);
        }

        Assert.All(bench.Handler.Calls.Where(call => call.Path.EndsWith("/progress", StringComparison.Ordinal)), call => Assert.Equal("204", call.Answer));
        Assert.Equal("succeeded", (await bench.Run()).Result);
        Assert.Equal("checking", (await bench.Jobs.Card(1)).State);
    }

    [Fact]
    public async Task TheCheckIsLoggedAsItRuns()
    {
        // The check writes two lines, one on each stream, and waits for the test before its third.
        await using var bench = await Bench.Start(check: $"echo one; echo two >&2; while [ ! -f '{Bench.Out}' ]; do sleep 0.05; done; echo three");
        var agent = new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting"));
        var job = await bench.NextJob();

        var running = bench.Build(agent).Run(job, Ct);

        // While the check still runs, its lines reach Dev flow as check lines, on the log's own beat.
        for (var i = 0; i < 400 && !bench.Logged("check").Contains("two"); i++)
        {
            bench.Clock.Advance(RunLogSender.Every);
            await Task.Delay(25, Ct);
        }

        Assert.Equal(["one", "two"], bench.Logged("check"));
        Assert.False(running.IsCompleted);
        await File.WriteAllTextAsync(bench.OutFile, "", Ct);
        await running;

        Assert.Equal(["one", "two", "three"], bench.Logged("check"));
        // The result's check output is as before: the output's last lines, both streams together.
        Assert.Equal("one\ntwo\nthree\n", (string)bench.SentResult()["check"]!["output"]!);
    }

    [Fact]
    public async Task TheWorkersStepsAreLogged()
    {
        await using var bench = await Bench.Start(check: "test -f greeting.txt");
        var agent = new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting"));

        var job = await bench.RunJob(agent);

        var steps = new[]
        {
            "Cloning Adamniels/Personal-platform",
            $"Starting the agent on {job.GetProperty("model").GetString()}",
            "Running the check: test -f greeting.txt",
            $"Pushing {Bench.Branch}",
        };
        var system = bench.Logged("system");
        Assert.All(steps, step => Assert.Contains(step, system));
        Assert.Equal(steps, system.Where(steps.Contains));
        // The worker's own log lines about the job go too.
        Assert.Contains(system, line => line.StartsWith("Made devflow/1-add-the-greeting from main at ", StringComparison.Ordinal));

        // Every line went before the result.
        var calls = bench.Handler.Calls.ToList();
        var result = calls.FindIndex(call => call.Path.EndsWith("/result", StringComparison.Ordinal));
        Assert.True(result > 0);
        Assert.All(calls.Skip(result + 1), call => Assert.False(call.Path.EndsWith("/log", StringComparison.Ordinal), "a log post after the result"));
    }

    /// <summary>
    /// Moves the bench's clock five minutes on until the worker has said at least
    /// <paramref name="calls"/> times that the check runs. The clock may move before the worker has
    /// begun its next five minute wait, which then never ends, so it is moved again while no new
    /// call came, a bounded number of times.
    /// </summary>
    private static async Task FiveMinutesLater(Bench bench, Func<int> progress, int calls)
    {
        for (var i = 0; i < 40 && progress() < calls; i++)
        {
            bench.Clock.Advance(BuildJob.SeenEvery);
            for (var waited = 0; waited < 10 && progress() < calls; waited++)
            {
                await Task.Delay(25, Ct);
            }
        }

        Assert.True(progress() >= calls, "it never said again that the check runs");
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(25, Ct);
        }

        Assert.True(condition(), "it never happened");
    }

    [Fact]
    public async Task AStoppedBuildPushesWhatItDid()
    {
        await using (var bench = await Bench.Start(check: $"touch '{Bench.Out}'"))
        {
            // The agent commits once, leaves more uncommitted, and is stopped by the owner while it
            // works: it ends as Claude Code ends on SIGTERM, with no report.
            string? committed = null;
            var agent = new ScriptedAgent(
                async (run, _) =>
                {
                    committed = await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting");
                    await ScriptedAgent.Write(run, "notes/half.txt", "half done\n");
                    await bench.StopTheRun();
                    await bench.MoveUntil(() => run.Stop.IsCancellationRequested);
                },
                () => AgentResult.Stopped(new JsonObject { ["usage"] = new JsonObject { ["input_tokens"] = 7, ["output_tokens"] = 3 } }, "", "oauth_token"));

            await bench.RunJob(agent);

            // What the copy held is committed on top, as the app's bot, and pushed; the check never ran.
            var head = await bench.RemoteHead();
            Assert.NotNull(head);
            Assert.NotEqual(committed, head);
            Assert.Equal(committed, await Bench.Git(bench.Remote, "rev-parse", $"{head}^"));
            Assert.Equal($"{BuildJob.StoppedWork}|{FakeCodeHost.AppLogin}", await Bench.Git(bench.Remote, "log", "-1", "--format=%s|%an", head!));
            Assert.Equal("notes/half.txt", await Bench.Git(bench.Remote, "show", "--format=", "--name-only", head!));
            Assert.False(File.Exists(bench.OutFile));

            // The result says stopped, with the commit, the usage so far, and no report or check.
            var sent = bench.SentResult();
            Assert.Equal("stopped", (string)sent["outcome"]!);
            Assert.Equal(head, (string)sent["head_commit"]!);
            Assert.Null(sent["report"]);
            Assert.Null(sent["check"]);
            Assert.Null(sent["failure"]);
            Assert.Equal(7, (int)sent["usage"]!["usage"]!["input_tokens"]!);
            Assert.Contains("Stopped by the owner", bench.Logged("system"));

            var recorded = await bench.Run();
            Assert.Equal("stopped_by_owner", recorded.Result);
            Assert.Equal(head, recorded.HeadCommit);
            Assert.Equal("stopped", (await bench.Jobs.Card(1)).State);
        }

        // An agent stopped before it changed anything leaves the branch with nothing beyond its
        // base: nothing is pushed, and the result names no commit.
        await using (var bench = await Bench.Start())
        {
            var agent = new ScriptedAgent(
                async (run, _) =>
                {
                    await bench.StopTheRun();
                    await bench.MoveUntil(() => run.Stop.IsCancellationRequested);
                },
                () => AgentResult.Stopped([], "", "oauth_token"));

            await bench.RunJob(agent);

            Assert.Null(await bench.RemoteHead());
            var sent = bench.SentResult();
            Assert.Equal("stopped", (string)sent["outcome"]!);
            Assert.Null(sent["head_commit"]);
            Assert.Equal("stopped_by_owner", (await bench.Run()).Result);
        }
    }

    [Fact]
    public async Task AFailedRunWithNoCommitPushesNothing()
    {
        // An agent that fails before it changes anything leaves the branch with nothing beyond its
        // base: nothing is pushed, as a stop's rule has it, and the result names no commit.
        await using var bench = await Bench.Start();
        var agent = new ScriptedAgent((_, _) => Task.CompletedTask, () => AgentResult.Failed(FailureSide.Card, "The agent gave up", [], "", "oauth_token"));

        await bench.RunJob(agent);

        Assert.Null(await bench.RemoteHead());
        Assert.DoesNotContain(bench.AsRoot.Started, started => started.Spec.Arguments.Contains("push"));
        var sent = bench.SentResult();
        Assert.Equal("failed", (string)sent["outcome"]!);
        Assert.Null(sent["head_commit"]);
        Assert.Contains($"{Bench.Branch} has nothing beyond main, so nothing is pushed.", bench.Logged("system"));
        var recorded = await bench.Run();
        Assert.Equal("failed_in_card", recorded.Result);
        Assert.Null(recorded.HeadCommit);
    }

    [Fact]
    public async Task AFailedRunThatLeftWorkPushesIt()
    {
        // An agent that fails after writing files: they are committed as work it left uncommitted,
        // and pushed, as before.
        await using var bench = await Bench.Start();
        var agent = new ScriptedAgent(
            async (run, _) => await ScriptedAgent.Write(run, "notes/half.txt", "half done\n"),
            () => AgentResult.Failed(FailureSide.Card, "The agent gave up", [], "", "oauth_token"));

        await bench.RunJob(agent);

        var head = await bench.RemoteHead();
        Assert.NotNull(head);
        Assert.Equal($"{BuildJob.LeftUncommitted}|{FakeCodeHost.AppLogin}", await Bench.Git(bench.Remote, "log", "-1", "--format=%s|%an", head!));
        Assert.Equal("half done", await Bench.Git(bench.Remote, "show", $"{head}:notes/half.txt"));
        var sent = bench.SentResult();
        Assert.Equal("failed", (string)sent["outcome"]!);
        Assert.Equal(head, (string)sent["head_commit"]!);
        var recorded = await bench.Run();
        Assert.Equal("failed_in_card", recorded.Result);
        Assert.Equal(head, recorded.HeadCommit);
    }

    [Fact]
    public async Task ABenchDisposedMidCheckLeavesNoProcess()
    {
        // The check, and a process it starts, each write their id to a folder outside the bench and
        // then run for as long as that folder is there, which the test removes only at its end, so
        // nothing outlives the test whatever it finds.
        var outside = Directory.CreateTempSubdirectory("devflow-outside-").FullName;
        var checkPid = Path.Combine(outside, "check.pid");
        var childPid = Path.Combine(outside, "child.pid");
        var bench = await Bench.Start(check:
            $"sh -c 'echo $$ > \"{childPid}\"; while [ -d \"{outside}\" ]; do sleep 0.05; done' & echo $$ > '{checkPid}'; while [ -d '{outside}' ]; do sleep 0.05; done");
        var disposed = false;
        try
        {
            var agent = new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting"));
            var job = await bench.NextJob();
            var running = bench.Build(agent).Run(job, Ct);
            var check = await WaitForPid(checkPid);
            var child = await WaitForPid(childPid);

            // Disposed while its build's check runs, the build not awaited.
            Assert.False(running.IsCompleted);
            disposed = true;
            await bench.DisposeAsync();

            Assert.False(Alive(check));
            await Until(() => !Alive(child));
            // The build ends too, whatever it then says, since its bench is gone.
            await Record.ExceptionAsync(() => running.WaitAsync(TimeSpan.FromMinutes(1), Ct));
            Assert.True(running.IsCompleted);
        }
        finally
        {
            if (!disposed)
            {
                await bench.DisposeAsync();
            }

            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public async Task AStoppedCheckIsEndedToo()
    {
        // A check that would run for a minute, stopped once it has begun.
        await using var bench = await Bench.Start(check: $"touch '{Bench.Out}'; sleep 60; echo finished");
        string? committed = null;
        var agent = new ScriptedAgent(async (run, _) => committed = await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting"));
        var job = await bench.NextJob();
        var started = Stopwatch.StartNew();

        var running = bench.Build(agent).Run(job, Ct);
        await Until(() => File.Exists(bench.OutFile) || running.IsCompleted);
        Assert.False(running.IsCompleted);
        await bench.StopTheRun();
        await bench.MoveUntil(() => running.IsCompleted);
        await running;

        // The check was ended well before its minute, and the agent's commit pushed.
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(40), $"the check took {started.Elapsed}");
        Assert.Equal(committed, await bench.RemoteHead());
        var sent = bench.SentResult();
        Assert.Equal("stopped", (string)sent["outcome"]!);
        Assert.Equal(committed, (string)sent["head_commit"]!);
        Assert.Null(sent["check"]);
        Assert.DoesNotContain("finished", bench.Logged("check"));
        Assert.Equal("stopped_by_owner", (await bench.Run()).Result);
    }

    private static async Task<int> WaitForPid(string pidFile)
    {
        for (var i = 0; i < 200; i++)
        {
            if (File.Exists(pidFile) && int.TryParse((await File.ReadAllTextAsync(pidFile, Ct)).Trim(), out var pid))
            {
                return pid;
            }

            await Task.Delay(50, Ct);
        }

        throw new TimeoutException("the agent's process never started");
    }

    /// <summary>Whether a process with the id runs, by <c>kill -0</c>.</summary>
    private static bool Alive(int pid)
    {
        using var kill = Process.Start(new ProcessStartInfo("kill", ["-0", pid.ToString(System.Globalization.CultureInfo.InvariantCulture)]) { RedirectStandardError = true })!;
        kill.WaitForExit();
        return kill.ExitCode == 0;
    }
}