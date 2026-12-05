using System.Globalization;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Protocol;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Setup;

using static DevFlow.Tests.Setup.SetupRunTests;

using Jobs = DevFlow.Tests.Jobs.Jobs;
using PullRequestSupport = DevFlow.Tests.PullRequests.Built;

/// <summary>
/// The setup run tried before review: once what a setup pushed is valid, a trial of its head runs
/// the project's check on a worker built from that commit's recipe, and only a head that passed is
/// reviewed and reaches the owner; a failed trial is a fix round with the check's output. See
/// "Setting up a project" in devflow/README.md.
/// </summary>
public sealed class SetupTrialTests
{
    private static CancellationToken Ct => Jobs.Ct;

    /// <summary>The setup's first run, valid, pushed; its head.</summary>
    private static async Task<string> Written(Jobs jobs)
    {
        var job = await Next(jobs);
        Stage(jobs, (".devflow/Dockerfile", "devflow/setup", GoodRecipe), (".devflow/project.json", "devflow/setup", Jobs.ProjectFile()));
        var head = await Push(jobs);
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, Result(head))).Response.StatusCode);
        await Wanted(jobs);
        return head;
    }

    /// <summary>The project's trials, oldest first.</summary>
    private static async Task<List<(string Commit, string State)>> TrialRows(Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<(string, string)>(new CommandDefinition(
            "SELECT commit, state FROM recipe_trials WHERE project_id = @project ORDER BY asked",
            new { project = jobs.Project },
            cancellationToken: Ct))];
    }

    [Fact]
    public async Task AValidSetupIsTriedBeforeReview()
    {
        await using var jobs = await Unset();
        var head = await Written(jobs);

        // Valid: a trial of the head it pushed is asked for, and the setup waits for it.
        Assert.Equal([(head, "wanted")], await TrialRows(jobs));
        var setup = await Setup(jobs);
        Assert.Equal(("trying", (int?)null), (setup.State, setup.PullRequest));
        Assert.Equal(DevFlow.Setup.SetupRunStore.Trying, setup.Reason);

        // Untried, no pull request opens and no review job is made: the setup worker gets nothing.
        await Tend(jobs);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request");
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next(SetupWorker)).Response.StatusCode);

        // While its check runs, still nothing.
        var key = await TrialKey(jobs);
        var worker = Guid.CreateVersion7();
        var asked = await TrialAsks(jobs, key, worker, head);
        Assert.Equal(StatusCodes.Status200OK, asked.Response.StatusCode);
        var check = (await Workers.Workers.Json(asked)).AsObject();
        Assert.Equal((Job.RecipeCheck, head), ((string)check["kind"]!, (string)check["to_check"]!["commit"]!));
        await Wanted(jobs);
        await Tend(jobs);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request");
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next(SetupWorker)).Response.StatusCode);
        Assert.Equal("trying", (await Setup(jobs)).State);

        // It passed: the pull request opens, and the head is reviewed.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(3));
        await TrialEnds(jobs, key, worker, check, 0, TrialPassed);
        await Wanted(jobs);
        Assert.Equal([(head, "passed")], await TrialRows(jobs));
        Assert.Equal("checking", (await Setup(jobs)).State);
        await Tend(jobs);
        Assert.Single(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request");
        Assert.Equal("reviewing", (await Setup(jobs)).State);
        var review = await Next(jobs);
        Assert.Equal((Job.Review, head), ((string)review["kind"]!, (string)review["to_review"]!["commit"]!));
    }

    [Fact]
    public async Task AFailedTrialIsAFixRound()
    {
        await using var jobs = await Unset();
        await Merging.Merged.Sql(jobs, "UPDATE project_settings SET fix_rounds_card = 1 WHERE project_id = @project");
        var head = await Written(jobs);

        // The check fails, printing more than 200 lines.
        var output = string.Join('\n', Enumerable.Range(1, 250).Select(line => string.Create(CultureInfo.InvariantCulture, $"check line {line:D3}")));
        await Tried(jobs, exit: 2, output: output);

        // A fix round, counted against the project's rounds, and no pull request.
        var setup = await Setup(jobs);
        Assert.Equal(("fixing", 1, (int?)null), (setup.State, setup.FixRounds, setup.PullRequest));
        Assert.Equal("Round 1 of 1: the trial of its recipe failed; a fix runs next", setup.Reason);
        await Tend(jobs);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request");

        // The fix is a setup job from the head, in round 1, whose brief carries the check's exit code
        // and its last 200 lines under "What to fix".
        var fix = await Next(jobs);
        Assert.Equal(Job.Setup, (string)fix["kind"]!);
        Assert.Equal((head, 1), ((string)fix["to_fix"]!["commit"]!, (int)fix["to_fix"]!["round"]!));
        var brief = (string)fix["brief"]!;
        var whatToFix = brief[brief.IndexOf("## What to fix", StringComparison.Ordinal)..];
        Assert.Contains("This is fix round 1 of 1: the trial of the recipe failed.", whatToFix, StringComparison.Ordinal);
        Assert.Contains("### The trial that failed", whatToFix, StringComparison.Ordinal);
        Assert.Contains($"`{head}`", whatToFix, StringComparison.Ordinal);
        Assert.Contains("ended with exit code 2", whatToFix, StringComparison.Ordinal);
        Assert.Contains("check line 051", whatToFix, StringComparison.Ordinal);
        Assert.Contains("check line 250", whatToFix, StringComparison.Ordinal);
        Assert.DoesNotContain("check line 050", brief, StringComparison.Ordinal);

        // The fix moves the branch, and its trial fails too: the project's one round is used up,
        // and the setup stops as a card's does.
        var second = await Push(jobs, from: "devflow/setup");
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, fix, Result(second, Report("Installs the test runner too.")))).Response.StatusCode);
        await Wanted(jobs);
        Assert.Equal("trying", (await Setup(jobs)).State);
        Assert.Equal(second, await Tried(jobs, exit: 1, output: "still failing"));
        setup = await Setup(jobs);
        Assert.Equal(("stopped", 1), (setup.State, setup.FixRounds));
        Assert.Equal(DevFlow.Fixing.FixRounds.UsedUp, setup.Reason);
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next(SetupWorker)).Response.StatusCode);
        await Tend(jobs);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request");
    }

    /// <summary>A lost trial is no verdict on the recipe: the head is tried again once, and the
    /// second lost in a row stops the setup, as a failure in its run does.</summary>
    [Fact]
    public async Task ALostTrialIsTriedAgainOnce()
    {
        await using var jobs = await Unset();
        var head = await Written(jobs);

        // Its machine took the slot's key, but its worker never took the check within the hour:
        // the read that finds it ends it lost, and the same head is asked for again.
        await TrialKey(jobs);
        jobs.Routes.Time.Advance(DevFlow.Trials.TrialStore.BuildingLimit + TimeSpan.FromMinutes(1));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        Assert.Equal([(head, "lost"), (head, "wanted")], await TrialRows(jobs));
        var setup = await Setup(jobs);
        Assert.Equal(("trying", 1), (setup.State, setup.Failures));
        Assert.Equal(DevFlow.Setup.SetupRunStore.TrialLostOnce(DevFlow.Trials.TrialStore.NeverTaken), setup.Reason);

        // Lost again: it stops, with why, and no pull request opens.
        await TrialKey(jobs);
        jobs.Routes.Time.Advance(DevFlow.Trials.TrialStore.BuildingLimit + TimeSpan.FromMinutes(1));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        setup = await Setup(jobs);
        Assert.Equal(("stopped", (int?)null), (setup.State, setup.PullRequest));
        Assert.Equal(DevFlow.Setup.SetupRunStore.TrialLostTwice(DevFlow.Trials.TrialStore.NeverTaken), setup.Reason);
        Assert.Equal(2, await Trials(jobs));
        await Tend(jobs);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request");
    }

    [Fact]
    public async Task AFixIsTriedAgain()
    {
        await using var jobs = await Unset();
        var first = await Written(jobs);
        await Tried(jobs);
        await Tend(jobs);
        var review = await Next(jobs);
        var changes = Jobs.Result(SetupWorker, "devflow/setup", PullRequestSupport.Verdict("changes"), checkExit: null);
        changes["head_commit"] = first;
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, review, changes)).Response.StatusCode);
        var fix = await Next(jobs);

        // The fix moves the branch: its new head is tried before it is reviewed again, and the body
        // is not written from it until then.
        var second = await Push(jobs, from: "devflow/setup");
        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, fix, Result(second, Answering("Installs the client only.", ("B1", "Fixed."))))).Response.StatusCode);
        await Wanted(jobs);
        Assert.Equal("trying", (await Setup(jobs)).State);
        Assert.Equal([(first, "passed"), (second, "wanted")], await TrialRows(jobs));
        await Tend(jobs);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request_edited");
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next(SetupWorker)).Response.StatusCode);

        // It passed: reviewed again, of the new head, with the body written from the fix.
        await Tried(jobs);
        Assert.Equal("reviewing", (await Setup(jobs)).State);
        await Tend(jobs);
        Assert.Single(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request_edited");
        var again = await Next(jobs);
        Assert.Equal((Job.Review, second), ((string)again["kind"]!, (string)again["to_review"]!["commit"]!));
    }

    [Fact]
    public async Task TheTrialIsInTheSetupsText()
    {
        await using var jobs = await Unset();
        var head = await Written(jobs);

        // Asked for, the setup route answers the trial waiting, of the head.
        var trial = (await Steps(jobs))["setup"]!["trial"]!;
        Assert.Equal(("wanted", head), ((string)trial["state"]!, (string)trial["commit"]!));
        Assert.Null(trial["worker"]);

        // Its machine builds its worker, which takes the check: checking, on that worker, since then.
        // The project is read first, as on each minute, so its default branch is watched throughout.
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        var key = await TrialKey(jobs);
        Assert.Equal("building", (string)(await Steps(jobs))["setup"]!["trial"]!["state"]!);
        var started = jobs.Routes.Time.GetUtcNow();
        var worker = Guid.CreateVersion7();
        var asked = await TrialAsks(jobs, key, worker, head);
        var check = (await Workers.Workers.Json(asked)).AsObject();
        await Wanted(jobs);
        trial = (await Steps(jobs))["setup"]!["trial"]!;
        Assert.Equal(("checking", TrialWorkerName), ((string)trial["state"]!, (string?)trial["worker"]));
        Assert.Equal(started, DateTimeOffset.Parse((string)trial["started_at"]!, CultureInfo.InvariantCulture), TimeSpan.FromSeconds(1));
        Assert.Null(trial["minutes"]);

        // It passed, four minutes after it began.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(4));
        await TrialEnds(jobs, key, worker, check, 0, TrialPassed);
        await Wanted(jobs);
        trial = (await Steps(jobs))["setup"]!["trial"]!;
        Assert.Equal(("passed", 0, 4), ((string)trial["state"]!, (int)trial["exit_code"]!, (int)trial["minutes"]!));
        Assert.Equal(TrialPassed, (string)trial["output"]!);
        Assert.NotNull(trial["ended_at"]);

        // The pull request opens at that head, saying so.
        await Tend(jobs);
        var opened = Assert.Single(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request");
        Assert.Contains($"Tried on {TrialWorkerName}: passed in 4 min.", opened.Body, StringComparison.Ordinal);
        Assert.Contains($"a worker built from the recipe at {head[..7]}", opened.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot run the project's check", opened.Body, StringComparison.Ordinal);
    }
}