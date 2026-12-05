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

}