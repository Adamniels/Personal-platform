using System.Text.Json.Nodes;

using DevFlow.Worker.Agents;
using DevFlow.Worker.Tests.Build;

using static DevFlow.Worker.Tests.Support;

namespace DevFlow.Worker.Tests.Checks;

using Jobs = DevFlow.Tests.Jobs.Jobs;

/// <summary>
/// What a project's check may rely on besides its clean clone: <c>DEVFLOW_BASE_COMMIT</c>, the commit
/// the job's branch was made from, in the clone, so a check can scope itself to what the card
/// changed; and <c>DEVFLOW_CACHE_DIR</c>, a folder of the agent's that outlives the job on its
/// worker, so a check can keep its build caches. See "The worker" in devflow/README.md.
/// </summary>
public sealed class CheckEnvironmentTests
{
    /// <summary>A check that writes the base it was given where the test reads it, and fails
    /// unless that commit is in its clone.</summary>
    private static readonly string BaseCheck =
        $"printf '%s\\n' \"${{DEVFLOW_BASE_COMMIT-unset}}\" > '{Bench.Out}' && {{ [ -z \"${{DEVFLOW_BASE_COMMIT+set}}\" ] || git cat-file -e \"$DEVFLOW_BASE_COMMIT^{{commit}}\"; }}";

    /// <summary>The check the job of <paramref name="jobId"/> ran, the one <c>sh</c> the agent
    /// user started in that job's clean copy.</summary>
    private static Started CheckOf(Bench bench, Guid jobId) =>
        Assert.Single(bench.AsAgent.Started, started => started.Spec.FileName == "sh" && started.Spec.WorkingDirectory == bench.Folders.For(jobId).Check);

    [Fact]
    public async Task TheCheckKnowsItsBase()
    {
        // A build: its branch is made from main's head when the card is handed out, and the agent
        // commits twice on it, so the base is neither the head nor its parent.
        await using (var bench = await Bench.Start(check: BaseCheck))
        {
            var main = (await bench.RemoteHead("main"))!;
            var job = await bench.RunJob(new ScriptedAgent(async (run, _) =>
            {
                await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting");
                await ScriptedAgent.Commit(run, "farewell.txt", "Goodbye\n", "Add the farewell");
            }));

            Assert.Equal(main, (await File.ReadAllTextAsync(bench.OutFile, Ct)).Trim());
            Assert.Equal(main, CheckOf(bench, job.GetProperty("job_id").GetGuid()).Spec.Environment["DEVFLOW_BASE_COMMIT"]);
            // git cat-file -e found it in the check's clone.
            Assert.Equal(0, (await bench.Run()).CheckExitCode);
        }

        // A recheck: the base is the commit Dev flow brought in, even once main has moved past it.
        await using (var bench = await Bench.Start(cards: [Jobs.Card(1, Bench.Title), Jobs.Card(2)]))
        {
            await bench.PushAsSomeoneElse(Bench.Branch, "main", "The card's work", ("card.txt", "card\n"));
            var broughtIn = await bench.PushAsSomeoneElse("main", "main", "Main moves on", ("main.txt", "main\n"));
            var merge = await CheckWorkerTests.MergeOnRemote(bench, Bench.Branch, "main");
            await bench.PushAsSomeoneElse("main", "main", "Main moves again", ("later.txt", "later\n"));
            var recheck = await CheckWorkerTests.RecheckJob(bench, merge, BaseCheck.Replace(Bench.Out, bench.OutFile, StringComparison.Ordinal));

            await bench.Build(new ScriptedAgent((_, _) => Task.CompletedTask)).Run(recheck, Ct);

            Assert.Equal(broughtIn, (await File.ReadAllTextAsync(bench.OutFile, Ct)).Trim());
            Assert.Equal(0, (int)bench.SentResult(recheck.GetProperty("job_id").GetGuid())["check"]!["exit_code"]!);

            // A check of the project's recipe is no card's: it has no base, so a scoped check checks
            // everything.
            var check = await CheckWorkerTests.CheckJob(bench, (await bench.RemoteHead("main"))!, BaseCheck.Replace(Bench.Out, bench.OutFile, StringComparison.Ordinal), start: "", url: "");

            await bench.Build(new ScriptedAgent((_, _) => Task.CompletedTask)).Run(check, Ct);

            Assert.Equal("unset", (await File.ReadAllTextAsync(bench.OutFile, Ct)).Trim());
            Assert.False(CheckOf(bench, check.GetProperty("job_id").GetGuid()).Spec.Environment.ContainsKey("DEVFLOW_BASE_COMMIT"));
            Assert.Equal(0, (int)bench.SentResult(check.GetProperty("job_id").GetGuid())["check"]!["exit_code"]!);
        }
    }

    [Fact]
    public async Task TheCheckHasACacheThatSurvives()
    {
        // Each check lists the cache and leaves a file of its own there.
        await using var bench = await Bench.Start(
            check: $"printf '%s\\n' \"$DEVFLOW_CACHE_DIR\" > '{Bench.Out}' && ls -A \"$DEVFLOW_CACHE_DIR\" >> '{Bench.Out}' && echo warm > \"$DEVFLOW_CACHE_DIR/$(git rev-parse HEAD)\"",
            cards: [Jobs.Card(1, Bench.Title), Jobs.Card(2)]);
        var cache = Path.Combine(bench.User.Home, ".cache", "devflow");

        var first = await bench.RunJob(new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "greeting.txt", "Hello\n", "Add the greeting")));

        // The first check had the agent's folder, made by the agent and empty.
        Assert.Equal([cache], await File.ReadAllLinesAsync(bench.OutFile, Ct));
        Assert.Equal(cache, CheckOf(bench, first.GetProperty("job_id").GetGuid()).Spec.Environment["DEVFLOW_CACHE_DIR"]);
        Assert.Contains(bench.AsAgent.Started, started => started.Spec.FileName == "mkdir" && started.Spec.Arguments.SequenceEqual(["-p", cache]));
        Assert.DoesNotContain(bench.AsRoot.Started, started => started.Spec.Arguments.Contains(cache));
        var firstHead = (await bench.RemoteHead())!;

        // The job's folders are gone, and the cache is not.
        Assert.Empty(Directory.EnumerateFileSystemEntries(bench.Folders.Work));
        Assert.True(File.Exists(Path.Combine(cache, firstHead)));

        // The next check on the same worker finds what the first left there.
        var second = await bench.RunJob(new ScriptedAgent(async (run, _) => await ScriptedAgent.Commit(run, "other.txt", "Other\n", "Add the other")));

        Assert.Equal(2, (int)JsonNode.Parse(second.GetRawText())!["card"]!["number"]!);
        Assert.Equal([cache, firstHead], await File.ReadAllLinesAsync(bench.OutFile, Ct));
    }
}