using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Fixing;
using DevFlow.Merging;
using DevFlow.Protocol;
using DevFlow.Tests.Features;
using DevFlow.Tests.Fixing;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Merging;

/// <summary>
/// A card Dev flow brought up to date with its base is checked again before it merges: once the
/// base is brought into its branch cleanly, a worker runs the project's check on the merge commit
/// without an agent, a recheck; a passed one makes the merge commit the card's checked head, which
/// the reviewer's approval of the commit before it carries over to, and a failed one gives the card a
/// fix round with the check's output. Against real Postgres and the fake code host. See "The merge
/// check" and "Jobs" in devflow/README.md.
/// </summary>
public sealed class RecheckTests
{
    private static CancellationToken Ct => Jobs.Jobs.Ct;

    /// <summary>The project's one card, built and approved, then behind main and brought up to date
    /// cleanly. What the build answered and the merge commit Dev flow made on its branch.</summary>
    private static async Task<(JsonObject Built, string Merge)> BroughtIn(Jobs.Jobs jobs)
    {
        var (built, _) = await CardCurrentTests.Behind(jobs);
        await Merged.Check(jobs);
        var merge = Assert.Single(Ending.BringIns(jobs)).Commit!;
        Assert.Equal(("waiting_for_owner", MergeCheck.Rechecking("main")), await State(jobs));
        return (built, merge);
    }

    /// <summary>A recheck's result as its worker sends one: the check ran with
    /// <paramref name="exit"/> and <paramref name="output"/>, nothing pushed and no pictures.</summary>
    private static JsonObject Rechecked(string branch, int exit, string output = "Tests: 12 passed") => new()
    {
        ["worker_id"] = Jobs.Jobs.FirstWorker,
        ["outcome"] = "succeeded",
        ["report"] = null,
        ["failure"] = null,
        ["check"] = new JsonObject { ["exit_code"] = exit, ["output"] = output },
        ["branch"] = branch,
        ["head_commit"] = null,
        ["auth_method"] = null,
        ["usage"] = new JsonObject(),
        ["duration_ms"] = 60000,
        ["stderr"] = "",
    };

    private static Task<HttpContext> Send(Jobs.Jobs jobs, JsonObject job, JsonObject result) =>
        jobs.Post(WorkerApi.ResultPath((Guid)job["job_id"]!), result);

    [Fact]
    public async Task ABroughtInCardIsCheckedWithoutAnAgent()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var (built, merge) = await BroughtIn(jobs);

        // With no Claude login at all: a recheck runs no agent, so it is handed out all the same.
        await Merged.Sql(jobs, "DELETE FROM claude_logins");
        var job = await jobs.Job();

        Assert.Equal(Job.Recheck, (string)job["kind"]!);
        Assert.Equal(Merged.Card, (int)job["card"]!["number"]!);
        Assert.Equal(((string)built["branch"]!, "main"), ((string)job["branch"]!, (string)job["base"]!));
        Assert.Equal(merge, (string)job["to_recheck"]!["commit"]!);
        // The default branch's project.json's check, on the merge commit, and nothing to start.
        Assert.Equal(Jobs.Jobs.Check, (string)job["check"]!);
        Assert.Equal(("", ""), ((string)job["start"]!, (string)job["url"]!));
        // The project's check minutes, a new project's 30, as its limit and its run's.
        Assert.Equal((30, 30), ((int)job["limits"]!["minutes"]!, (int)job["limits"]!["check_minutes"]!));
        // No agent: no brief, model, credential or report's schema; and a key that only fetches.
        Assert.Equal(("", ""), ((string)job["brief"]!, (string)job["model"]!));
        Assert.Null(job["credential"]);
        Assert.Null(job["report_schema"]);
        Assert.Equal(WritePurpose.Fetch, jobs.Fake.Issued(Jobs.Jobs.User, (string)job["push_key"]!)!.Value.Purpose);

        // Recorded as the card's recheck of the merge commit, and the card waits for it, not handed
        // out twice.
        var run = Assert.Single(await jobs.Runs(), each => each.Kind == Job.Recheck);
        Assert.Equal(((int?)Merged.Card, merge, (string)built["branch"]!, "main"), (run.CardNumber, run.HeadCommit, run.Branch, run.Base));
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next()).Response.StatusCode);
        Assert.Equal("waiting_for_owner", (await State(jobs)).State);
    }

    [Fact]
    public async Task APassedRecheckIsTheCheckedHead()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var (built, merge) = await BroughtIn(jobs);
        var job = await jobs.Job();
        Assert.Equal(Job.Recheck, (string)job["kind"]!);

        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, Rechecked((string)built["branch"]!, 0))).Response.StatusCode);

        // Passed: due for the merge check again, and not handed out again.
        Assert.Equal(("waiting_for_owner", MergeCheck.Checking), await State(jobs));
        Assert.True(await Merged.Due(jobs));
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next()).Response.StatusCode);
        var run = Assert.Single(await jobs.Runs(), each => each.Kind == Job.Recheck);
        Assert.Equal(("succeeded", (int?)0, merge), (run.Result, run.CheckExitCode, run.HeadCommit));

        // The merge commit is the head the worker checked, the build's approval carries over the
        // clean bring in, and with CI green on it the card merges at the merge commit.
        Merged.Ci(jobs, merge, Merged.GreenRuns, Merged.GreenStatuses);
        await Merged.Check(jobs);
        Assert.Equal(merge, Assert.Single(Merged.AppMerges(jobs)).Commit);
        Assert.Equal("done", (await State(jobs)).State);
    }

    [Fact]
    public async Task AFailedRecheckGoesToAFix()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var (built, merge) = await BroughtIn(jobs);
        var job = await jobs.Job();
        const string output = "FAIL web/src/list.test.tsx\nTests: 3 failed, 9 passed";

        Assert.Equal(StatusCodes.Status204NoContent, (await Send(jobs, job, Rechecked((string)built["branch"]!, 2, output))).Response.StatusCode);

        // A check failure of the card: its first fix round, as a review's changes start one, and
        // nothing merged.
        Assert.Equal(("fixing", FixRounds.CheckFailed(1, 3)), await State(jobs));
        var run = Assert.Single(await jobs.Runs(), each => each.Kind == Job.Recheck);
        Assert.Equal(("check_failed", (int?)2), (run.Result, run.CheckExitCode));
        Assert.Empty(Merged.AppMerges(jobs));

        // The fix starts from the merge commit, in round 1, and its brief carries the check's
        // command, exit code and output.
        Fixed.Later(jobs);
        var fix = await jobs.Job();
        Assert.Equal((Job.Fix, (string)built["branch"]!), ((string)fix["kind"]!, (string)fix["branch"]!));
        Assert.Equal((merge, 1), ((string)fix["to_fix"]!["commit"]!, (int)fix["to_fix"]!["round"]!));
        var brief = (string)fix["brief"]!;
        Assert.Contains("Tests: 3 failed, 9 passed", brief, StringComparison.Ordinal);
        Assert.Contains("exit code 2", brief, StringComparison.Ordinal);
        Assert.Contains(Jobs.Jobs.Check, brief, StringComparison.Ordinal);
        Assert.DoesNotContain("the reviewer asked for changes", brief, StringComparison.Ordinal);
    }

    /// <summary>The card's state and its line, read past row level security.</summary>
    private static async Task<(string State, string? Reason)> State(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<(string, string?)>(new CommandDefinition(
            "SELECT state, reason FROM cards WHERE project_id = @project AND number = @number",
            new { project = jobs.Project, number = Merged.Card },
            cancellationToken: Ct));
    }
}