using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Merging;
using DevFlow.Protocol;
using DevFlow.Tests.Features;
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