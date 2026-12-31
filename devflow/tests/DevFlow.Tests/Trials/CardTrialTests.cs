using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Fixing;
using DevFlow.Jobs;
using DevFlow.Merging;
using DevFlow.Protocol;
using DevFlow.Tests.Features;
using DevFlow.Tests.Fixing;
using DevFlow.Tests.Merging;
using DevFlow.Tests.PullRequests;
using DevFlow.Trials;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using SetupRunTests = DevFlow.Tests.Setup.SetupRunTests;

namespace DevFlow.Tests.Trials;

/// <summary>
/// A card whose change touches <c>.devflow/</c> is checked on a worker built from its own recipe: the
/// project's normal worker still builds it, but its check is a trial of its head, and the trial's
/// result is the card's check. Any other card is checked as before. Against real Postgres and the
/// fake code host, with real commits in its git repository so the card's diff against its base is
/// what GitHub would compare. See "The worker" and "The merge check" in devflow/README.md.
/// </summary>
public sealed class CardTrialTests
{
    private static CancellationToken Ct => Jobs.Jobs.Ct;

    private static readonly DevFlow.CodeHost.Repository Repo = Jobs.FeatureJobs.Repo;

    /// <summary>A recipe a card's agent wrote.</summary>
    internal const string Recipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get install -y postgresql-client\n";

    /// <summary>The worker the project's normal slot runs, saying its own check failed: a check on the
    /// default branch's recipe, which a card changing the recipe is not judged by.</summary>
    private const string OldRecipeFailed = "sh: 1: psql: not found";

    [Fact]
    public async Task ACardChangingTheRecipeIsCheckedOnItsOwn()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var job = await jobs.Job();
        Assert.Equal(Job.Build, (string)job["kind"]!);
        var head = await Changes(jobs, job, ".devflow/Dockerfile", Recipe);

        // The normal worker built it and ran the check on the default branch's recipe, which failed:
        // that is not the card's check. A trial of its head is asked for, and the card waits for it.
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 1, output: OldRecipeFailed)).Response.StatusCode);
        Assert.Equal(head, await SetupRunTests.Trying(jobs));
        var card = await jobs.Card(1);
        Assert.Equal(("checking", CardTrials.Trying), (card.State, card.Reason));
        var run = Assert.Single(await jobs.Runs());
        Assert.Equal(("trying", (int?)null, head), (run.Result, run.CheckExitCode, run.HeadCommit));

        // Untried, no pull request opens.
        await Open(jobs);
        Assert.Empty(Built.Opened(jobs));

        // The trial's worker, built from the head's own recipe, is handed the head's check, which
        // passes: that is the card's check, and its pull request opens.
        Assert.Equal(head, await SetupRunTests.Tried(jobs, exit: 0, output: SetupRunTests.TrialPassed));
        run = Assert.Single(await jobs.Runs(), each => each.Kind == Job.Build);
        Assert.Equal(("succeeded", (int?)0, SetupRunTests.TrialPassed), (run.Result, run.CheckExitCode, run.CheckOutput));
        card = await jobs.Card(1);
        Assert.Equal(("checking", RunStore.Built), (card.State, card.Reason));
        await Open(jobs);
        Assert.Single(Built.Opened(jobs));
        Assert.Equal("reviewing", (await jobs.Card(1)).State);
    }

    [Fact]
    public async Task ACardNotChangingTheRecipeIsCheckedAsToday()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var job = await jobs.Job();

        // A folder named .devflow deeper down is not the recipe: only a first folder .devflow is.
        var head = await Changes(jobs, job, "docs/.devflow/notes.md", "Notes, not a recipe.\n");
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);

        // Judged by the worker's own check, as before: no trial, and its pull request opens.
        Assert.Equal(0, await SetupRunTests.Trials(jobs));
        var run = Assert.Single(await jobs.Runs());
        Assert.Equal(("succeeded", (int?)0, "Tests: 12 passed"), (run.Result, run.CheckExitCode, run.CheckOutput));
        Assert.Equal(("checking", RunStore.Built), ((await jobs.Card(1)).State, (await jobs.Card(1)).Reason));
        await Open(jobs);
        var opened = Assert.Single(Built.Opened(jobs));
        Assert.DoesNotContain(CardTrials.OwnRecipe, opened.Body, StringComparison.Ordinal);
        var story = (await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/1")).Body!;
        Assert.False((bool)story["runs"]![0]!["check"]!["own_recipe"]!);
    }

    [Fact]
    public async Task AFailedTrialIsTheCardsFailedCheck()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var job = await jobs.Job();
        var head = await Changes(jobs, job, ".devflow/Dockerfile", Recipe);

        // The normal worker's check passed on the old recipe, but the trial's fails: the card's check
        // failed, with the trial's exit code and output, and the build runs again once, as today.
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);
        const string failed = "FAIL tests/db.test.ts\nTests: 1 failed, 11 passed";
        Assert.Equal(head, await SetupRunTests.Tried(jobs, exit: 2, output: failed));
        var run = Assert.Single(await jobs.Runs(), each => each.Kind == Job.Build);
        Assert.Equal(("check_failed", "The check failed with exit code 2", (int?)2, failed), (run.Result, run.Reason, run.CheckExitCode, run.CheckOutput));
        // Queued to run again; the project's read after the trial gives a queued card its line.
        Assert.Equal("queued", (await jobs.Card(1)).State);
        await Open(jobs);
        Assert.Empty(Built.Opened(jobs));

        // Its next build is told why the earlier try failed, and pushes another commit whose recipe
        // does not build: that is a failed check of the card too.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        var again = await jobs.Job();
        Assert.Equal((Job.Build, (string)job["branch"]!), ((string)again["kind"]!, (string)again["branch"]!));
        Assert.Contains("The check failed with exit code 2", (string)again["brief"]!, StringComparison.Ordinal);
        var second = await Changes(jobs, again, ".devflow/Dockerfile", Recipe + "RUN false\n", from: (string)job["branch"]!);
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, again, second, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);
        Assert.Equal(second, await SetupRunTests.Trying(jobs));
        await NotBuilt(jobs, "#6 [2/2] RUN false\nERROR: process \"/bin/sh -c false\" did not complete successfully: exit code: 1");
        run = (await jobs.Runs()).Last(each => each.Kind == Job.Build);
        Assert.Equal(("check_failed", CardTrials.NotBuilt, (int?)null), (run.Result, run.Reason, run.CheckExitCode));
        Assert.Contains("did not complete successfully", run.CheckOutput, StringComparison.Ordinal);
        var card = await jobs.Card(1);
        Assert.Equal(("queued", RunStore.Again(CardTrials.NotBuilt)), (card.State, card.Reason));
    }

    /// <summary>A card already approved, whose base Dev flow brought in, is checked again on its own
    /// recipe when the merge still changes <c>.devflow/</c>; a failed trial gives it a fix round,
    /// as a failed recheck does today.</summary>
    [Fact]
    public async Task ARecheckChangingTheRecipeIsTriedAgain()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Ending.MoveMain(jobs, "Main before the card");
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        var job = await jobs.Job();
        var head = await Changes(jobs, job, ".devflow/Dockerfile", Recipe);
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);
        await SetupRunTests.Tried(jobs);
        await Open(jobs);
        await Built.Review(jobs, Built.Verdict("approve"));

        // Main moves on, and Dev flow brings it into the card's branch cleanly.
        await Ending.MoveMain(jobs, "Main moves on");
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        var merge = Assert.Single(Ending.BringIns(jobs)).Commit!;

        // The recheck goes to the normal worker as before, but its check is not the card's: the merge
        // still changes .devflow/, so a trial of the merge is asked for and the card keeps waiting.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        var recheck = await jobs.Job();
        Assert.Equal((Job.Recheck, merge), ((string)recheck["kind"]!, (string)recheck["to_recheck"]!["commit"]!));
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, recheck, null, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);
        Assert.Equal(merge, await SetupRunTests.Trying(jobs));
        var card = await jobs.Card(1);
        Assert.Equal(("waiting_for_owner", CardTrials.Trying), (card.State, card.Reason));
        Assert.False(await Merged.Due(jobs));
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next()).Response.StatusCode);

        // The trial fails: a fix round of the card, from the merge, whose brief carries the trial.
        Assert.Equal(merge, await SetupRunTests.Tried(jobs, exit: 3, output: "FAIL after the merge"));
        card = await jobs.Card(1);
        Assert.Equal(("fixing", FixRounds.CheckFailed(1, 3)), (card.State, card.Reason));
        var run = Assert.Single(await jobs.Runs(), each => each.Kind == Job.Recheck);
        Assert.Equal(("check_failed", (int?)3, merge), (run.Result, run.CheckExitCode, run.HeadCommit));
        Fixed.Later(jobs);
        var fix = await jobs.Job();
        Assert.Equal((Job.Fix, merge), ((string)fix["kind"]!, (string)fix["to_fix"]!["commit"]!));
        Assert.Contains("FAIL after the merge", (string)fix["brief"]!, StringComparison.Ordinal);
        Assert.Contains("exit code 3", (string)fix["brief"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCardSaysItsRecipeWasTried()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var job = await jobs.Job();
        var head = await Changes(jobs, job, ".devflow/project.json", Jobs.Jobs.ProjectFile(check: "make check"));
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);
        await SetupRunTests.Tried(jobs);
        await Open(jobs);

        // The card's page: its build's check is the trial's, run on its own recipe.
        var story = (await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/1")).Body!;
        var check = story["runs"]![0]!["check"]!;
        Assert.Equal((0, SetupRunTests.TrialPassed, true), ((int)check["exit_code"]!, (string)check["output"]!, (bool)check["own_recipe"]!));

        // Its pull request says so, beside the check the trial ran, its head's own.
        var body = Assert.Single(Built.Opened(jobs)).Body;
        Assert.Contains(CardTrials.OwnRecipe, body, StringComparison.Ordinal);
        Assert.Contains($"Dev flow ran `make check` on {head[..7]}: exit 0.", body, StringComparison.Ordinal);
    }

    /// <summary>A lost trial is no verdict on the recipe and lies outside the card: the same head is
    /// asked for again once, the card still held, and nothing counts against it. The second lost in
    /// a row stops the card, as #552 stops a setup, so a recipe whose worker never takes its check
    /// costs two builds and ends with the owner, who runs it again as any stopped card.</summary>
    [Fact]
    public async Task ALostTrialOfACardIsTriedAgainOnce()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var job = await jobs.Job();
        var head = await Changes(jobs, job, ".devflow/Dockerfile", Recipe);
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);

        // Its machine took the key, but its worker never took the check within the hour.
        await NeverTaken(jobs);
        Assert.Equal(head, await SetupRunTests.Trying(jobs));
        Assert.Equal(2, await SetupRunTests.Trials(jobs));
        var card = await jobs.Card(1);
        Assert.Equal(("checking", CardTrials.LostAgain(TrialStore.NeverTaken)), (card.State, card.Reason));
        var run = await CardRun(jobs);
        Assert.Equal("trying", run.Result);

        // Lost again: the card stops, with why, its run ends lost, and nothing is asked again.
        await NeverTaken(jobs);
        Assert.Null(await SetupRunTests.Trying(jobs));
        Assert.Equal(2, await SetupRunTests.Trials(jobs));
        card = await jobs.Card(1);
        Assert.Equal(("stopped", CardTrials.LostTwice(TrialStore.NeverTaken)), (card.State, card.Reason));
        Assert.Equal("lost", (await CardRun(jobs)).Result);
        await Open(jobs);
        Assert.Empty(Built.Opened(jobs));
    }

    /// <summary>A trial asked again passes: the card goes on as one tried the first time.</summary>
    [Fact]
    public async Task ATrialAskedAgainThatPassesIsTheCardsCheck()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var job = await jobs.Job();
        var head = await Changes(jobs, job, ".devflow/Dockerfile", Recipe);
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);

        await NeverTaken(jobs);
        await SetupRunTests.Tried(jobs);
        Assert.Equal(("checking", RunStore.Built), ((await jobs.Card(1)).State, (await jobs.Card(1)).Reason));
        Assert.Equal("succeeded", (await CardRun(jobs)).Result);
    }

    /// <summary>A trial is the check of a card that waits for it, and only while it does: once the
    /// card has moved on, its pull request closed or merged, its label taken off or the owner
    /// stopping it, a lost trial is not asked again and the trial's end moves nothing.</summary>
    [Theory]
    [InlineData("lost")]
    [InlineData("passed")]
    public async Task ATrialOfACardThatMovedOnMovesNothing(string ending)
    {
        await using var jobs = await Jobs.Jobs.Start();
        var job = await jobs.Job();
        var head = await Changes(jobs, job, ".devflow/Dockerfile", Recipe);
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);
        Assert.Equal(head, await SetupRunTests.Trying(jobs));

        // The card moves on while its trial waits: stopped, say, with a reason of its own.
        const string Moved = "Moved on while its trial waited";
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE cards SET state = 'stopped', reason = @reason WHERE project_id = @project AND number = 1",
                new { project = jobs.Project, reason = Moved },
                cancellationToken: Ct));
        }

        if (ending == "lost")
        {
            await NeverTaken(jobs);
            Assert.Equal("lost", (await CardRun(jobs)).Result);
        }
        else
        {
            await SetupRunTests.Tried(jobs);
            Assert.Equal("succeeded", (await CardRun(jobs)).Result);
        }

        Assert.Null(await SetupRunTests.Trying(jobs));
        Assert.Equal(1, await SetupRunTests.Trials(jobs));
        var card = await jobs.Card(1);
        Assert.Equal(("stopped", Moved), (card.State, card.Reason));
    }

    /// <summary>Whether the card's change touches .devflow/ decides what checks it, so GitHub not
    /// answering is no verdict: nothing is stored, and the worker sends the result again.</summary>
    [Fact]
    public async Task ADiffNotReadIsSentAgain()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var job = await jobs.Job();
        var head = await Changes(jobs, job, ".devflow/Dockerfile", Recipe);

        jobs.Fake.SetUnavailable(Jobs.Jobs.User, true);
        var refused = await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed");
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, refused.Response.StatusCode);
        Assert.Null((await CardRun(jobs)).FinishedAt);
        Assert.Equal(0, await SetupRunTests.Trials(jobs));

        jobs.Fake.SetUnavailable(Jobs.Jobs.User, false);
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, head, exit: 0, output: "Tests: 12 passed")).Response.StatusCode);
        Assert.Equal(head, await SetupRunTests.Trying(jobs));
    }

    /// <summary>
    /// The worker's work for <paramref name="job"/>, a commit on its branch that writes
    /// <paramref name="text"/> to <paramref name="path"/>, made in the fake's git repository on top
    /// of <paramref name="from"/>, the job's base unless given, as the worker's push leaves it; with
    /// the default branch's project file staged on the branch too, so a trial of the commit finds its
    /// check, unless the commit writes that file. The commit.
    /// </summary>
    internal static async Task<string> Changes(Jobs.Jobs jobs, JsonObject job, string path, string text, string? from = null)
    {
        var branch = (string)job["branch"]!;
        var parentBranch = from ?? (string)job["base"]!;
        if (await jobs.Fake.BranchHead(Jobs.Jobs.User, Repo, parentBranch, Ct) is not CodeHostResult<string>.Found { Value: var parent })
        {
            throw new InvalidOperationException($"the fake has no branch {parentBranch}");
        }

        var gitDir = Assert.IsType<CodeHostResult<Uri>.Found>(await jobs.Fake.CloneAddress(Jobs.Jobs.User, Repo, Ct)).Value.LocalPath;
        var folder = Directory.CreateTempSubdirectory("card-trial-");
        try
        {
            var file = Path.Combine(folder.FullName, "content");
            await File.WriteAllTextAsync(file, text, Encoding.UTF8, Ct);
            var index = Path.Combine(folder.FullName, "index");
            var blob = await Git(gitDir, null, "hash-object", "-w", file);
            await Git(gitDir, index, "read-tree", parent);
            await Git(gitDir, index, "update-index", "--add", "--cacheinfo", $"100644,{blob},{path}");
            var tree = await Git(gitDir, index, "write-tree");
            var commit = await Git(gitDir, null, "-c", "user.name=devflow[bot]", "-c", "user.email=devflow@example.com", "commit-tree", tree, "-p", parent, "-m", $"Change {path}");
            await Git(gitDir, null, "update-ref", $"refs/heads/{branch}", commit);
            if (path != ".devflow/project.json")
            {
                Assert.True(jobs.Fake.PutFile(Jobs.Jobs.User, Repo, ".devflow/project.json", branch, Encoding.UTF8.GetBytes(Jobs.Jobs.ProjectFile())));
            }
            else
            {
                Assert.True(jobs.Fake.PutFile(Jobs.Jobs.User, Repo, path, branch, Encoding.UTF8.GetBytes(text)));
            }

            return commit;
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>The worker's result for <paramref name="job"/>: succeeded, its check exiting with
    /// <paramref name="exit"/>, naming <paramref name="head"/>, or no commit for a recheck.</summary>
    internal static Task<HttpContext> Send(Jobs.Jobs jobs, JsonObject job, string? head, int exit, string output)
    {
        var recheck = (string)job["kind"]! == Job.Recheck;
        var result = Jobs.Jobs.Result(Jobs.Jobs.FirstWorker, (string)job["branch"]!, recheck ? null : Built.Report(), exit);
        result["check"] = new JsonObject { ["exit_code"] = exit, ["output"] = output };
        result["head_commit"] = head;
        if (recheck)
        {
            result["report"] = null;
            result["auth_method"] = null;
            result["usage"] = new JsonObject();
        }

        return jobs.Post(WorkerApi.ResultPath((Guid)job["job_id"]!), result);
    }

    /// <summary>The project's trial under way does not build: its machine takes the slot's key and
    /// reports the build's output.</summary>
    internal static async Task NotBuilt(Jobs.Jobs jobs, string output)
    {
        await SetupRunTests.TrialKey(jobs);
        Guid trial;
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            trial = await admin.QuerySingleAsync<Guid>(new CommandDefinition(
                "SELECT id FROM recipe_trials WHERE project_id = @project AND ended_at IS NULL ORDER BY asked LIMIT 1",
                new { project = jobs.Project },
                cancellationToken: Ct));
        }

        var reported = await Workers.Workers.AsWorker(jobs.Routes.App, MachineApi.TrialBuildFailedPath(trial), new JsonObject { ["output"] = output }.ToJsonString(), null, Machines.Machines.Bearer(jobs.MachineKey));
        Assert.Equal(StatusCodes.Status204NoContent, reported.Response.StatusCode);
        await SetupRunTests.Wanted(jobs);
    }

    /// <summary>The project's built cards' pull requests opened, as on the minute.</summary>
    /// <summary>The card's own run, the one build: the project's runs but the trials'.</summary>
    private static async Task<Jobs.Jobs.RunRow> CardRun(Jobs.Jobs jobs) =>
        Assert.Single(await jobs.Runs(), run => run.Kind != TrialStore.RunKind);

    /// <summary>The project's trial under way ends lost: its machine took the slot's key, but its
    /// worker never took the check within the hour, and the read that finds it ends it. The
    /// harness's worker slot is wanted again after, see <see cref="SetupRunTests.Wanted"/>.</summary>
    private static async Task NeverTaken(Jobs.Jobs jobs)
    {
        await SetupRunTests.TrialKey(jobs);
        jobs.Routes.Time.Advance(TrialStore.BuildingLimit + TimeSpan.FromMinutes(1));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User));
        await SetupRunTests.Wanted(jobs);
    }

    private static Task Open(Jobs.Jobs jobs) =>
        jobs.Routes.App.Services.GetRequiredService<DevFlow.PullRequests.PullRequestOpener>().OpenPending(jobs.Project, Jobs.Jobs.User, Ct);

    /// <summary>What git printed, trimmed, run on <paramref name="gitDir"/> with
    /// <paramref name="index"/> as its index when given; fails the test when it fails.</summary>
    private static async Task<string> Git(string gitDir, string? index, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("--git-dir");
        start.ArgumentList.Add(gitDir);
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (index is not null)
        {
            start.Environment["GIT_INDEX_FILE"] = index;
        }

        using var git = Process.Start(start)!;
        var output = await git.StandardOutput.ReadToEndAsync(Ct);
        var error = await git.StandardError.ReadToEndAsync(Ct);
        await git.WaitForExitAsync(Ct);
        Assert.True(git.ExitCode == 0, error);
        return output.Trim();
    }
}