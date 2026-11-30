using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Protocol;
using DevFlow.Worker.Agents;
using DevFlow.Worker.Build;
using DevFlow.Worker.Pages;

using static DevFlow.Worker.Tests.Support;

namespace DevFlow.Worker.Tests.Build;

/// <summary>
/// The parts of a build job a whole run does not reach: the branch names refused before anything
/// runs, the result sent again while Dev flow is away, the tail of an output, and the fetch from the
/// agent's copy as the image runs it, with a user of its own. See "The worker" in devflow/README.md.
/// </summary>
public sealed class BuildPartsTests
{
    private static readonly Guid JobId = Guid.Parse("0190a8f0-0000-7000-8000-0000000000b1");

    [Fact]
    public void AWorkflowIsAPathUnderGithubWorkflows()
    {
        // git diff --name-status -z: a status then its path, or for a rename or a copy its two.
        Assert.Equal(
            ["README.md", ".github/workflows/ci.yml", "ci/old.yml", "a.txt", "b.txt", ".github/dependabot.yml"],
            BuildJob.ChangedPaths("M\0README.md\0R087\0.github/workflows/ci.yml\0ci/old.yml\0C100\0a.txt\0b.txt\0D\0.github/dependabot.yml\0"));
        Assert.Empty(BuildJob.ChangedPaths(""));

        Assert.True(BuildJob.IsWorkflow(".github/workflows/ci.yml"));
        Assert.True(BuildJob.IsWorkflow(".GitHub/WORKFLOWS/nested/ci.yml"));
        Assert.False(BuildJob.IsWorkflow(".github/workflows"));
        Assert.False(BuildJob.IsWorkflow(".github/workflows-old/ci.yml"));
        Assert.False(BuildJob.IsWorkflow("docs/.github/workflows/ci.yml"));
        Assert.False(BuildJob.IsWorkflow(".github/actions/x/action.yml"));
    }

    [Fact]
    public void AJobThatSaysNothingKnownOfCiIsAProtocolError()
    {
        var job = Job("devflow/1-add-the-greeting");
        Assert.Null(WorkerJob.ProtocolError(job));
        Assert.NotNull(WorkerJob.ProtocolError(job with { CiChanges = "maybe" }));
        Assert.NotNull(WorkerJob.ProtocolError(job with { CiChanges = null! }));
    }

    [Fact]
    public void TheDefaultBranchIsRefused()
    {
        Assert.Contains("default branch", BuildJob.Refusal(Job("main")), StringComparison.Ordinal);
        Assert.Contains("default branch", BuildJob.Refusal(Job("devflow/1-x", baseBranch: "devflow/1-x")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("--delete")]
    [InlineData("devflow/../main")]
    [InlineData("devflow//1")]
    [InlineData("devflow/1/")]
    [InlineData("devflow/1.")]
    [InlineData("devflow/1.lock")]
    [InlineData("devflow/@{u}")]
    [InlineData("devflow/1 2")]
    [InlineData("devflow/1\n2")]
    [InlineData("+devflow/1")]
    [InlineData("devflow/1:refs/heads/main")]
    [InlineData("")]
    public void ABranchGitCouldReadAsSomethingElseIsRefused(string branch)
    {
        Assert.NotNull(BuildJob.Refusal(Job(branch)));
        Assert.NotNull(BuildJob.Refusal(Job("devflow/1-add-the-greeting", baseBranch: branch)));
    }

    [Fact]
    public void ACardsBranchIsTaken() =>
        Assert.Null(BuildJob.Refusal(Job("devflow/12-show-the-empty_state.v2")));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("--dangerously-skip-permissions")]
    [InlineData("opus --max-turns 9999")]
    [InlineData("Opus")]
    public void AJobWithoutAModelIsAProtocolError(string? model) =>
        Assert.Contains("model", WorkerJob.ProtocolError(Job("devflow/1-x") with { Model = model! }), StringComparison.Ordinal);

    [Theory]
    [InlineData("opus")]
    [InlineData("sonnet")]
    [InlineData("haiku")]
    [InlineData("claude-opus-5-5")]
    public void AJobWithAModelIsTaken(string model) =>
        Assert.Null(WorkerJob.ProtocolError(Job("devflow/1-x") with { Model = model }));

    [Fact]
    public void AJobWithoutACredentialIsAProtocolError()
    {
        // An agent's job always carries one of the two kinds, with its secret; a check carries none
        // and is never judged by this.
        foreach (var credential in new JobCredential?[] { null, new("both", "sk-ant-oat01-a-token"), new(JobCredential.ApiKey, "") })
        {
            Assert.Contains("credential", WorkerJob.ProtocolError(Job("devflow/1-x") with { Credential = credential }), StringComparison.Ordinal);
        }

        Assert.Null(WorkerJob.ProtocolError(Job("devflow/1-x") with { Credential = new(JobCredential.ApiKey, "sk-ant-api03-a-key") }));
    }

    [Fact]
    public async Task AJobWithoutAModelIsRefusedOutsideTheCard()
    {
        // A Dev flow that sends no model: the agent never runs, and the job ends at once as a failure
        // outside the card, which the card is not to blame for.
        var devFlow = new ScriptedDevFlow().Then(WorkerApi.ResultPath(JobId), HttpStatusCode.NoContent);
        var sent = JsonSerializer.SerializeToNode(Job("devflow/1-add-the-greeting"), WorkerApi.Json)!.AsObject();
        Assert.True(sent.Remove("model"));

        await Refused(devFlow, new WatchedClock(), JsonSerializer.SerializeToElement(sent));

        var result = JsonNode.Parse(Assert.Single(devFlow.Calls).Body)!;
        Assert.Equal("failed", (string)result["outcome"]!);
        Assert.False((bool)result["failure"]!["in_card"]!);
        Assert.Contains("model", (string)result["failure"]!["reason"]!, StringComparison.Ordinal);

        // A job refused before anything runs has its log too, and says why in it.
        var logged = devFlow.Logs.SelectMany(call => JsonNode.Parse(call.Body)!["lines"]!.AsArray()).Select(line => (string)line!["text"]!).ToList();
        Assert.Contains(logged, line => line.StartsWith("Refused: ", StringComparison.Ordinal) && line.Contains("model", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheResultIsSentAgainWhileDevFlowIsAway()
    {
        var devFlow = new ScriptedDevFlow()
            .Then(WorkerApi.ResultPath(JobId), HttpStatusCode.ServiceUnavailable)
            .Then(WorkerApi.ResultPath(JobId), () => throw new HttpRequestException("Connection refused"))
            .Then(WorkerApi.ResultPath(JobId), HttpStatusCode.NoContent);
        var clock = new WatchedClock();
        var run = Refused(devFlow, clock);

        await clock.Pass(TimeSpan.FromSeconds(5));
        await clock.Pass(TimeSpan.FromSeconds(10));
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(["503", "HttpRequestException", "204"], devFlow.Calls.Select(call => call.Answer));
        Assert.All(devFlow.Calls, call => Assert.Equal("failed", (string)JsonNode.Parse(call.Body)!["outcome"]!));
    }

    [Fact]
    public async Task ItStopsTryingAfterTenMinutes()
    {
        var devFlow = new ScriptedDevFlow();
        for (var i = 0; i < 30; i++)
        {
            devFlow.Then(WorkerApi.ResultPath(JobId), HttpStatusCode.BadGateway);
        }

        var clock = new WatchedClock();
        var run = Refused(devFlow, clock);
        var waits = new List<TimeSpan>();
        while (!run.IsCompleted)
        {
            var next = clock.NextWait();
            if (await Task.WhenAny(run, next) != next)
            {
                break;
            }

            waits.Add(await next);
            clock.Advance(waits[^1]);
        }

        await run;
        // 5 seconds doubling to 60, as the loop waits, and no wait that would end past ten minutes.
        Assert.Equal([5, 10, 20, 40, 60, 60, 60, 60, 60, 60, 60, 60], waits.Select(wait => (int)wait.TotalSeconds));
        Assert.Equal(waits.Count + 1, devFlow.Calls.Count);
    }

    [Fact]
    public void TheFetchFromTheCopyRunsGitsSideThereAsTheAgent()
    {
        var starter = new RecordingStarter("nobody");
        var git = new WorkerGit(starter, starter, AgentUser.Default);

        // One argument, which git runs through a shell in the copy: setpriv drops to agent, with
        // its groups and an environment reset, before git-upload-pack reads anything there.
        Assert.Equal(["--upload-pack=setpriv --reuid agent --regid agent --init-groups --reset-env git-upload-pack"], git.UploadPack());
        Assert.Empty(new WorkerGit(starter, starter, AgentUser.Default with { Name = null }).UploadPack());
    }

    [Theory]
    [InlineData("", 2, "")]
    [InlineData("one\n", 2, "one\n")]
    [InlineData("one\ntwo\nthree\n", 2, "two\nthree\n")]
    [InlineData("one\ntwo\nthree", 2, "two\nthree")]
    [InlineData("one\ntwo\n", 2, "one\ntwo\n")]
    [InlineData("\n\n\n", 2, "\n\n")]
    public void TheLastLinesAreKept(string text, int lines, string expected) =>
        Assert.Equal(expected, BuildJob.Last(text, lines));

    /// <summary>A job onto the default branch, refused before anything runs, against
    /// <paramref name="devFlow"/>, so only its result is sent.</summary>
    private static Task Refused(ScriptedDevFlow devFlow, TimeProvider clock, JsonElement? job = null)
    {
        var http = DevFlowClient.CreateHttpClient(WorkerSettings.Load(Environment(("DEVFLOW_URL", "http://devflow.test"), ("DEVFLOW_PROJECT_KEY", Key)), out _)!, devFlow);
        var none = new ScriptedAgent((_, _) => throw new InvalidOperationException("the agent must not run"));
        var starter = new RecordingStarter("nobody");
        var folders = new JobFolders("/nonexistent/run", "/nonexistent/handover", "/nonexistent/work");
        var build = new BuildJob(new DevFlowClient(http), Guid.NewGuid(), new JobTools(none, starter, starter, folders, AgentUser.Default, new PageTools(new FakePageStarter(), new FakeProbe(), "/ms-playwright")), clock, new WorkerLog(TextWriter.Null, clock));
        return Run();

        async Task Run()
        {
            using (http)
            {
                await build.Run(job ?? JsonSerializer.SerializeToElement(Job("main"), WorkerApi.Json), Ct);
            }

            Assert.Empty(starter.Started);
        }
    }

    private static Job Job(string branch, string baseBranch = "main") => new(
        JobId,
        DevFlow.Protocol.Job.Build,
        new JobCard(1, "Add the greeting", "Say hello."),
        new JobRepository("Adamniels", "Personal-platform", new Uri("https://github.com/Adamniels/Personal-platform.git"), "main"),
        branch,
        baseBranch,
        "The brief",
        JsonDocument.Parse("{}").RootElement,
        "true",
        new JobCredential(JobCredential.Subscription, "sk-ant-oat01-a-token"),
        "ghs_a_push_key",
        new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.Zero),
        new JobCommitter("devflow[bot]", "1+devflow[bot]@users.noreply.github.com"),
        new JobLimits(200, 25m, 90),
        "opus");
}