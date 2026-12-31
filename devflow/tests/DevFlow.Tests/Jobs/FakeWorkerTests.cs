using System.Diagnostics;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Tests.Workers;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Jobs;

/// <summary>
/// The fake worker, in the fake mode only: one call takes a project's next job and completes it
/// with a prepared result through the same code a real worker's result goes through, after a commit
/// on the job's branch in the fake code host, so an acceptance test drives handing out, the result
/// and what follows without a container. See "Jobs" in devflow/README.md.
/// </summary>
public sealed class FakeWorkerTests
{
    private const string Path = "/devflow/api/fake/worker/run";

    private static Task<HttpContext> Run(Jobs jobs, JsonObject result, Guid? project = null) =>
        jobs.Routes.App.SendJson("POST", Path, Contract.Token, new JsonObject
        {
            ["project_id"] = project ?? jobs.Project,
            ["result"] = result,
        }.ToJsonString());

    /// <summary>A prepared result: what a worker sends but its id, branch and head commit, which
    /// the fake worker fills.</summary>
    private static JsonObject Prepared(JsonNode? report = null)
    {
        var result = Jobs.Result(Guid.Empty, "");
        result.Remove("worker_id");
        result.Remove("branch");
        result.Remove("head_commit");
        if (report is not null)
        {
            result["report"] = report;
        }

        return result;
    }

    [Fact]
    public async Task TheFakeWorkerRunsAJobWithAPreparedReport()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(4, "Add the empty state")]);

        var response = await Run(jobs, Prepared());

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        var answer = await Workers.Workers.Json(response);
        Assert.Equal(4, (int)answer["card"]!);
        Assert.Equal("devflow/4-add-the-empty-state", (string)answer["branch"]!);
        var head = (string)answer["head_commit"]!;
        Assert.Matches("^[0-9a-f]{40}$", head);

        // The run was handed out and completed through the same code as a real result.
        var run = Assert.Single(await jobs.Runs());
        Assert.Equal((Guid)answer["job_id"]!, run.Id);
        Assert.Equal("succeeded", run.Result);
        Assert.Equal(head, run.HeadCommit);
        Assert.Equal("devflow/4-add-the-empty-state", run.Branch);
        // And its pull request was opened before the fake worker answered, so the card is
        // reviewed next.
        Assert.Equal("reviewing", (await jobs.Card(4)).State);

        // The commit is on the branch in the fake's git repository, on top of a first commit of
        // the base, which the fake's empty git did not have.
        var platform = new DevFlow.CodeHost.Repository(Reading.Reading.Installation, Reading.Reading.RepositoryId, "Adamniels", "Personal-platform");
        var clone = Assert.IsType<CodeHostResult<Uri>.Found>(await jobs.Fake.CloneAddress(Jobs.User, platform, Jobs.Ct)).Value;
        Assert.Equal(head, await Git(clone.LocalPath, "rev-parse", "refs/heads/devflow/4-add-the-empty-state"));
        Assert.Equal(await Git(clone.LocalPath, "rev-parse", "refs/heads/main"), await Git(clone.LocalPath, "rev-parse", $"{head}^"));

        // The fake worker is one of the project's workers, on the image the app expects.
        var workers = (await Workers.Workers.List(jobs.Routes, jobs.Project))["workers"]!.AsArray();
        Assert.Contains(workers, worker => (string)worker!["name"]! == "devflow-fake-worker" && worker["rebuild"] is null);

        // Its review comes next: the fake worker reads the commit it is handed, names it, and
        // makes no commit of its own.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        var reviewed = await Run(jobs, PullRequests.Built.PreparedVerdict());
        Assert.Equal(StatusCodes.Status200OK, reviewed.Response.StatusCode);
        var review = await Workers.Workers.Json(reviewed);
        Assert.Equal("review", (string)review["kind"]!);
        Assert.Equal(head, (string)review["head_commit"]!);
        Assert.Equal(head, await Git(clone.LocalPath, "rev-parse", "refs/heads/devflow/4-add-the-empty-state"));
        Assert.Equal("waiting_for_owner", (await jobs.Card(4)).State);

        // Nothing left to take.
        Assert.Equal(StatusCodes.Status204NoContent, (await Run(jobs, Prepared())).Response.StatusCode);
    }

    /// <summary>A build given changes writes them in its commit, so a test stages a card whose
    /// change touches <c>.devflow/</c>, which is then checked on its own recipe.</summary>
    [Fact]
    public async Task ABuildGivenChangesWritesThemInItsCommit()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(4, "Add the empty state")]);
        const string Recipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get install -y redis-server\n";

        var response = await jobs.Routes.App.SendJson("POST", Path, Contract.Token, new JsonObject
        {
            ["project_id"] = jobs.Project,
            ["result"] = Prepared(),
            ["changes"] = new JsonObject { [".devflow/Dockerfile"] = Recipe },
        }.ToJsonString());

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        var head = (string)(await Workers.Workers.Json(response))["head_commit"]!;
        var platform = new DevFlow.CodeHost.Repository(Reading.Reading.Installation, Reading.Reading.RepositoryId, "Adamniels", "Personal-platform");
        var clone = Assert.IsType<CodeHostResult<Uri>.Found>(await jobs.Fake.CloneAddress(Jobs.User, platform, Jobs.Ct)).Value;
        Assert.Equal(".devflow/Dockerfile", await Git(clone.LocalPath, "diff", "--name-only", $"{head}^", head));
        Assert.Equal(Recipe.TrimEnd(), await Git(clone.LocalPath, "show", $"{head}:.devflow/Dockerfile"));
        // Its check runs next on its own recipe.
        Assert.Equal(("trying", "checking"), (Assert.Single(await jobs.Runs()).Result, (await jobs.Card(4)).State));
    }

    [Fact]
    public async Task AMachineTheUserNamedLikeTheFakesIsNotTaken()
    {
        await using var jobs = await Jobs.Start();
        var (real, _) = await Machines.Slots.Machine(jobs.Routes, Jobs.User, DevFlow.Jobs.FakeWorkerEndpoints.MachineName);

        Assert.Equal(StatusCodes.Status200OK, (await Run(jobs, Prepared())).Response.StatusCode);

        // The fake made a machine of its own, and its slot is there, not on the user's machine.
        await using var admin = await jobs.Routes.Database.OpenAdmin(Jobs.Ct);
        var machines = (await admin.QueryAsync<Guid>(new CommandDefinition(
            "SELECT id FROM machines WHERE name = @name ORDER BY id",
            new { name = DevFlow.Jobs.FakeWorkerEndpoints.MachineName },
            cancellationToken: Jobs.Ct))).ToList();
        Assert.Equal(2, machines.Count);
        Assert.Equal(0, await admin.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT count(*)::int FROM worker_slots WHERE machine_id = @real",
            new { real },
            cancellationToken: Jobs.Ct)));
    }

    [Fact]
    public async Task ACommitItPushedHasNothingFromCiOnIt()
    {
        await using var jobs = await Jobs.Start();
        var ran = await Workers.Workers.Json(await Run(jobs, Prepared()));
        var commit = (string)ran["head_commit"]!;
        var repository = new CodeHost.Repository(Reading.Reading.Installation, Reading.Reading.RepositoryId, "Adamniels", "Personal-platform");
        var ct = TestContext.Current.CancellationToken;

        // As GitHub answers for a commit nothing was posted on, rather than not found.
        Assert.Equal([], Assert.IsType<CodeHostResult<IReadOnlyList<CommitStatus>>.Found>(await jobs.Fake.Statuses(Jobs.User, repository, commit, ct)).Value);
        Assert.Equal([], Assert.IsType<CodeHostResult<IReadOnlyList<CheckRun>>.Found>(await jobs.Fake.CheckRuns(Jobs.User, repository, commit, ct)).Value);

        // A commit neither listed nor in its git, or anything that is not a commit id, is not found.
        Assert.IsType<CodeHostResult<IReadOnlyList<CommitStatus>>.NotFound>(await jobs.Fake.Statuses(Jobs.User, repository, new string('9', 40), ct));
        Assert.IsType<CodeHostResult<IReadOnlyList<CheckRun>>.NotFound>(await jobs.Fake.CheckRuns(Jobs.User, repository, "--output=/tmp/x", ct));
    }

    [Fact]
    public async Task APreparedStopStopsTheCard()
    {
        await using var jobs = await Jobs.Start();

        var response = await Run(jobs, Prepared(Jobs.GoodReport("stopped", "the card contradicts itself")));

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        var card = await jobs.Card(1);
        Assert.Equal("stopped", card.State);
        Assert.Equal("The agent stopped: the card contradicts itself", card.Reason);
    }

    [Fact]
    public async Task AJobKeptRunningSendsNothingBack()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(4, "Add the empty state"), Jobs.Card(5)]);

        // No result is needed: the job is taken and stays under way, its card building.
        var response = await jobs.Routes.App.SendJson("POST", Path, Contract.Token, new JsonObject
        {
            ["project_id"] = jobs.Project,
            ["keep_running"] = true,
        }.ToJsonString());

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        var answer = await Workers.Workers.Json(response);
        Assert.Equal(4, (int)answer["card"]!);
        Assert.Null(answer["head_commit"]);
        var run = Assert.Single(await jobs.Runs());
        Assert.Null(run.FinishedAt);
        Assert.Null(run.HeadCommit);
        Assert.Equal("building", (await jobs.Card(4)).State);

        // Its log holds its first lines, posted as a worker posts them, so a page showing a running
        // card has lines to show.
        var lines = await RunLogTests.Stored(jobs, run.Id);
        Assert.Equal([(1L, "system"), (2L, "text"), (3L, "tool")], lines.Select(line => (line.Seq, line.Kind)));
        Assert.StartsWith("Cloning Adamniels/Personal-platform", lines[0].Text, StringComparison.Ordinal);

        // Without it, a result is still required.
        var missing = await jobs.Routes.App.SendJson("POST", Path, Contract.Token, new JsonObject { ["project_id"] = jobs.Project }.ToJsonString());
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, missing.Response.StatusCode);
        Assert.Single(await jobs.Runs());
    }

    [Fact]
    public async Task ACheckKeptRunningSendsNothingBack()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(1)], read: false, checkedRecipe: false);

        // With for_check, the check it is handed is taken and stays under way, as a worker at it.
        var response = await jobs.Routes.App.SendJson("POST", Path, Contract.Token, new JsonObject
        {
            ["project_id"] = jobs.Project,
            ["keep_running"] = true,
            ["for_check"] = true,
        }.ToJsonString());

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal(DevFlow.Protocol.Job.RecipeCheck, (string)(await Workers.Workers.Json(response))["kind"]!);
        var run = Assert.Single(await jobs.Runs());
        Assert.Null(run.FinishedAt);
        var setup = JsonNode.Parse(await Harness.Body(await jobs.Routes.App.Get($"/devflow/api/projects/{jobs.Project}/setup", Contract.Token)))!;
        Assert.True((bool)setup["checking"]!);
        Assert.Equal(DevFlow.Jobs.FakeWorkerEndpoints.Name, (string)setup["check_worker"]!);
    }

    [Fact]
    public async Task AJobWhoseRowIsLockedIsWaitedFor()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(4, "Add the empty state")]);
        Assert.Equal(StatusCodes.Status200OK, (await Run(jobs, Prepared())).Response.StatusCode);
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));

        // Another transaction holds the card due for review, as one of Dev flow's own loops does
        // for a moment, so the claim skips it.
        await using var admin = await jobs.Routes.Database.OpenAdmin(Jobs.Ct);
        await using var holding = await admin.BeginTransactionAsync(Jobs.Ct);
        await admin.ExecuteAsync(new CommandDefinition(
            "SELECT 1 FROM cards WHERE project_id = @project AND number = 4 FOR UPDATE",
            new { project = jobs.Project },
            holding,
            cancellationToken: Jobs.Ct));

        var asked = Run(jobs, PullRequests.Built.PreparedVerdict());

        // The fake answers at once, or waits for the lock: let it go once someone waits for it.
        await using (var watch = await jobs.Routes.Database.OpenAdmin(Jobs.Ct))
        {
            var until = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (!asked.IsCompleted && DateTime.UtcNow < until
                && await watch.QuerySingleAsync<int>(new CommandDefinition("SELECT count(*)::int FROM pg_locks WHERE NOT granted", cancellationToken: Jobs.Ct)) == 0)
            {
                await Task.Delay(20, Jobs.Ct);
            }
        }

        await holding.CommitAsync(Jobs.Ct);
        var response = await asked;

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal("review", (string)(await Workers.Workers.Json(response))["kind"]!);
    }

    [Fact]
    public async Task WithNoJobDueItAnswersNoJob()
    {
        await using var jobs = await Jobs.Start([]);
        var before = jobs.Routes.Time.GetUtcNow();

        var response = await Run(jobs, Prepared());

        Assert.Equal(StatusCodes.Status204NoContent, response.Response.StatusCode);
        Assert.Equal(before, jobs.Routes.Time.GetUtcNow());
        Assert.Empty(await jobs.Runs());
    }

    [Fact]
    public async Task AnotherUsersProjectIsNotFound()
    {
        await using var jobs = await Jobs.Start();
        var bobs = await jobs.Routes.Project(Workers.Workers.Bob, repository: 9002, name: "bobs");

        Assert.Equal(StatusCodes.Status404NotFound, (await Run(jobs, Prepared(), bobs)).Response.StatusCode);
    }

    private static async Task<string> Git(string gitDir, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add("--git-dir");
        start.ArgumentList.Add(gitDir);
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var git = Process.Start(start)!;
        var output = await git.StandardOutput.ReadToEndAsync(Jobs.Ct);
        await git.WaitForExitAsync(Jobs.Ct);
        return output.Trim();
    }
}