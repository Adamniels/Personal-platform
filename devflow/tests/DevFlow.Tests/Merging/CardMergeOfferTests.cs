using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Merging;
using DevFlow.Protocol;
using DevFlow.Settings;
using DevFlow.Tests.Features;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

using PlatformData;

namespace DevFlow.Tests.Merging;

/// <summary>
/// A card comes to the owner only when Dev flow has nothing left to do with it, and its Merge is
/// offered, on "Waiting for you", on the board and by the merge route alike, only when everything
/// that must pass, CI among it, has passed on exactly the commit it names, by
/// <see cref="CardMergeOffers"/>. Against real Postgres and the fake code host. See "The merge
/// check" and "What waits" in devflow/README.md.
/// </summary>
public sealed class CardMergeOfferTests
{
    private static CancellationToken Ct => Jobs.Jobs.Ct;

    /// <summary>The cards on "Waiting for you".</summary>
    internal static async Task<List<JsonObject>> Waiting(Jobs.Jobs jobs) =>
        [.. (await Built.Get(jobs, "/devflow/api/waiting")).Body!["cards"]!.AsArray().Select(card => card!.AsObject())];

    /// <summary>The owner's merge of the card from the list, naming <paramref name="head"/>.</summary>
    internal static async Task<(int StatusCode, JsonObject? Body)> MergeRoute(Jobs.Jobs jobs, string head)
    {
        var response = await Built.Merge(jobs, Merged.Card, head);
        var body = await Harness.Body(response);
        return (response.Response.StatusCode, body.Length == 0 ? null : JsonNode.Parse(body)!.AsObject());
    }

    /// <summary>The card as the board places it.</summary>
    private static async Task<JsonObject> OnTheBoard(Jobs.Jobs jobs) =>
        (await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/board")).Body!["lanes"]!.AsArray()
            .SelectMany(lane => lane!["cards"]!.AsArray())
            .Single(card => (int)card!["number"]! == Merged.Card)!.AsObject();

    /// <summary>The project's cards, counted as its summary counts them.</summary>
    private static async Task<JsonNode> Summary(Jobs.Jobs jobs) =>
        (await Built.Get(jobs, "/devflow/api/projects")).Body!["projects"]!.AsArray()
            .Single(project => Guid.Parse((string)project!["id"]!) == jobs.Project)!["summary"]!["cards"]!;

    private static async Task<string?> Mergeable(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<string?>(new CommandDefinition(
            "SELECT mergeable_commit FROM cards WHERE project_id = @project AND number = @number",
            new { project = jobs.Project, number = Merged.Card },
            cancellationToken: Ct));
    }

    /// <summary>The card behind main as <see cref="CardCurrentTests.Behind"/> leaves it, on
    /// <c>always</c>.</summary>
    private static async Task<(JsonObject Built, string Tip)> Behind(Jobs.Jobs jobs)
    {
        await Merged.Waits(jobs, "always");
        return await CardCurrentTests.Behind(jobs);
    }

    private static readonly IReadOnlyList<CheckRun> Failing = [new("lint", CheckStatus.Completed, CheckConclusion.Failure, "another-app")];

    private static readonly IReadOnlyList<CheckRun> Running = [new("lint", CheckStatus.InProgress, null, "another-app")];

    private static readonly IReadOnlyList<CheckRun> Skipped = [new("lint", CheckStatus.Completed, CheckConclusion.Skipped, "another-app")];

    /// <summary>The card built and approved on <c>always</c> while CI has not reported, the merge
    /// check run after the approve as the fake worker runs it. Its head.</summary>
    private static async Task<string> Approved(Jobs.Jobs jobs)
    {
        await Merged.Waits(jobs, "always");
        var built = await Merged.Approved(jobs, green: false);
        return (string)built["head_commit"]!;
    }

    public static TheoryData<string> NotPassed() =>
    [
        "CI failed", "CI running", "CI silent", "CI ran nothing", "check failed", "not approved", "behind its base", "rechecking", "conflict",
    ];

    /// <summary>For each way a card's head has not passed, the route refuses with the card's reason
    /// before the code host is asked, the list offers no Merge, and nothing merged.</summary>
    [Theory]
    [MemberData(nameof(NotPassed))]
    public async Task ACardIsMergedOnlyOnTheCommitThatPassed(string how)
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        string head;
        switch (how)
        {
            case "CI failed":
                head = await Approved(jobs);
                Merged.Ci(jobs, head, Failing);
                await Merged.Check(jobs);
                break;
            case "CI running":
                head = await Approved(jobs);
                Merged.Ci(jobs, head, Running);
                await Merged.Check(jobs);
                break;
            case "CI silent":
                head = await Approved(jobs);
                await PushedLongAgo(jobs);
                await Merged.Check(jobs);
                break;
            case "CI ran nothing":
                head = await Approved(jobs);
                Merged.Ci(jobs, head, Skipped);
                await Merged.Check(jobs);
                break;
            case "check failed":
                head = await Approved(jobs);
                Merged.Ci(jobs, head, Merged.GreenRuns, Merged.GreenStatuses);
                await Merged.Check(jobs);
                await Merged.Sql(jobs, "UPDATE runs SET check_exit_code = 1 WHERE project_id = @project; UPDATE cards SET merge_check_due = true WHERE project_id = @project");
                await Merged.Check(jobs);
                break;
            case "not approved":
                head = await Approved(jobs);
                Merged.Ci(jobs, head, Merged.GreenRuns, Merged.GreenStatuses);
                await Merged.Check(jobs);
                await Merged.Sql(jobs, $"UPDATE reviews SET reviewed_commit = '{new string('f', 40)}' WHERE project_id = @project; UPDATE cards SET merge_check_due = true WHERE project_id = @project");
                await Merged.Check(jobs);
                break;
            case "behind its base":
                head = (string)(await Behind(jobs)).Built["head_commit"]!;
                Merged.Ci(jobs, head, Merged.GreenRuns, Merged.GreenStatuses);
                jobs.Routes.Host.BringInAnswer = new BringInResult.Refused(StatusCodes.Status403Forbidden, "Resource not accessible by integration");
                await Merged.Check(jobs);
                break;
            case "rechecking":
                head = (string)(await Behind(jobs)).Built["head_commit"]!;
                Merged.Ci(jobs, head, Merged.GreenRuns, Merged.GreenStatuses);
                await Merged.Check(jobs);
                break;
            case "conflict":
                var (built, _) = await Behind(jobs);
                head = (string)built["head_commit"]!;
                Merged.Ci(jobs, head, Merged.GreenRuns, Merged.GreenStatuses);
                Merged.Change(jobs, repository => repository with { Conflicts = [(string)built["branch"]!] });
                await Merged.Check(jobs);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(how), how, "not a way");
        }

        var card = await Built.Card(jobs, Merged.Card);
        Assert.Equal("waiting_for_owner", card.State);
        Assert.Null(await Mergeable(jobs));

        var calls = jobs.Routes.Host.Calls.Count;
        var (status, body) = await MergeRoute(jobs, head);
        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal(CardMergeOffers.NotYet, (string)body!["title"]!);
        Assert.Equal(card.Reason, (string)body["detail"]!);
        Assert.Equal(calls, jobs.Routes.Host.Calls.Count);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.Jobs.User), write => write.Kind == "merge");

        // Not on the list with a Merge, nor on the board.
        Assert.All(await Waiting(jobs), waiting => Assert.False((bool)waiting["can_merge"]!));
        var placed = await OnTheBoard(jobs);
        Assert.DoesNotContain("merge", placed["actions"]!.AsArray().Select(action => (string)action!));
        Assert.Null(placed["merge"]);
    }

    /// <summary>After a clean bring in whose recheck and CI passed, the list, the board and the
    /// route all name the merge commit, and it merges.</summary>
    [Fact]
    public async Task ABroughtInCardIsMergedAtItsNewHead()
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        var (built, _) = await Behind(jobs);
        var old = (string)built["head_commit"]!;
        Merged.Ci(jobs, old, Merged.GreenRuns, Merged.GreenStatuses);
        await Merged.Check(jobs);
        var merge = Assert.Single(Ending.BringIns(jobs)).Commit!;

        var job = await jobs.Job();
        Assert.Equal(Job.Recheck, (string)job["kind"]!);
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Post(WorkerApi.ResultPath((Guid)job["job_id"]!), Rechecked((string)job["branch"]!))).Response.StatusCode);
        Merged.Ci(jobs, merge, Merged.GreenRuns, Merged.GreenStatuses);
        await Merged.Check(jobs);
        Assert.Equal(merge, await Mergeable(jobs));

        var waiting = Assert.Single(await Waiting(jobs));
        Assert.Equal(merge, (string)waiting["head_commit"]!);
        Assert.True((bool)waiting["can_merge"]!);
        Assert.True((bool)waiting["ci_passed"]!);
        var placed = await OnTheBoard(jobs);
        Assert.Equal(merge, (string)placed["merge"]!["head_commit"]!);

        // The commit it was built at is no longer the one offered.
        Assert.Equal(StatusCodes.Status409Conflict, (await MergeRoute(jobs, old)).StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await MergeRoute(jobs, merge)).StatusCode);
        Assert.Equal(merge, Assert.Single(jobs.Fake.Writes(Jobs.Jobs.User), write => write.Kind == "merge").Commit);
    }

    public static TheoryData<string> DevFlowsTurns() => ["check due", "recheck waits", "recheck runs", "conflict"];

    /// <summary>While Dev flow works on a waiting card it is not the owner's: in none of what says
    /// something needs him, and in progress on the board and in the project's summary.</summary>
    [Theory]
    [MemberData(nameof(DevFlowsTurns))]
    public async Task ACardDevFlowIsWorkingOnIsNotTheOwners(string how)
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        switch (how)
        {
            case "check due":
                await Approved(jobs);
                Assert.True(await Merged.Due(jobs));
                break;
            case "recheck waits":
            case "recheck runs":
                var (built, _) = await Behind(jobs);
                Merged.Ci(jobs, (string)built["head_commit"]!, Merged.GreenRuns, Merged.GreenStatuses);
                await Merged.Check(jobs);
                Assert.Equal(MergeCheck.Rechecking("main"), (await Built.Card(jobs, Merged.Card)).Reason);
                if (how == "recheck runs")
                {
                    Assert.Equal(Job.Recheck, (string)(await jobs.Job())["kind"]!);
                }

                break;
            case "conflict":
                var (conflicting, _) = await Behind(jobs);
                Merged.Ci(jobs, (string)conflicting["head_commit"]!, Merged.GreenRuns, Merged.GreenStatuses);
                Merged.Change(jobs, repository => repository with { Conflicts = [(string)conflicting["branch"]!] });
                await Merged.Check(jobs);
                Assert.Equal(MergeCheck.Conflicts("main"), (await Built.Card(jobs, Merged.Card)).Reason);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(how), how, "not a way");
        }

        var card = await Built.Card(jobs, Merged.Card);
        Assert.Equal("waiting_for_owner", card.State);
        var (_, list) = await Built.Get(jobs, "/devflow/api/waiting");
        Assert.Empty(list!["cards"]!.AsArray());
        Assert.Equal(0, (int)list["count"]!);
        Assert.False((bool)(await Built.Get(jobs, "/devflow/api/attention")).Body!["attention"]!);
        Assert.Equal(0, (int)(await Built.Get(jobs, "/devflow/api/display")).Body!["waiting"]!);

        var placed = await OnTheBoard(jobs);
        Assert.Equal("in_progress", (string)placed["column"]!);
        Assert.Equal(card.Reason, (string)placed["line"]!);
        Assert.Null(placed["merge"]);
        var summary = await Summary(jobs);
        Assert.Equal(0, (int)summary["needs_you"]!);
        Assert.Equal(1, (int)summary["in_progress"]!);
    }

    /// <summary>A card waiting with failed or silent CI is due again once CI on that commit runs or
    /// has passed, as when the owner runs it again on GitHub, and is not run again by Dev flow;
    /// while nothing changes, its reason and when it came to wait stay.</summary>
    [Theory]
    [InlineData("failed", "runs")]
    [InlineData("failed", "passed")]
    [InlineData("silent", "runs")]
    [InlineData("silent", "passed")]
    public async Task CiThatPassesLaterMakesTheCardDueAgain(string first, string then)
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        var head = await Approved(jobs);
        if (first == "failed")
        {
            Rerun.Fail(jobs, head);
            await Merged.Check(jobs);
            Assert.Single(Rerun.Posted(jobs));
            Rerun.Fail(jobs, head, attempt: 2);
        }
        else
        {
            await PushedLongAgo(jobs);
        }

        await Merged.Check(jobs);
        var waited = await Built.Card(jobs, Merged.Card);
        Assert.Equal(first == "failed" ? "CI failed: ci-ok, again after Dev flow ran its failed jobs again" : MergeCheck.CiSilent, waited.Reason);
        Assert.False(await Merged.Due(jobs));
        Assert.Single(await Waiting(jobs));
        var changed = await ChangedAt(jobs);

        // Nothing changed: read again, nothing moves.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        await Merged.Check(jobs);
        Assert.False(await Merged.Due(jobs));
        Assert.Equal(waited.Reason, (await Built.Card(jobs, Merged.Card)).Reason);
        Assert.Equal(changed, await ChangedAt(jobs));

        // The owner runs it again on GitHub.
        if (then == "runs")
        {
            Rerun.Running(jobs, head);
        }
        else
        {
            Rerun.Green(jobs, head);
        }

        await Merged.Check(jobs);
        Assert.True(await Merged.Due(jobs));
        Assert.Empty(await Waiting(jobs));

        await Merged.Check(jobs);
        if (then == "runs")
        {
            Assert.Equal(MergeCheck.CiRunning, (await Built.Card(jobs, Merged.Card)).Reason);
            Assert.True(await Merged.Due(jobs));
            Rerun.Green(jobs, head);
            await Merged.Check(jobs);
        }

        Assert.Equal(MergeCheck.Always, (await Built.Card(jobs, Merged.Card)).Reason);
        Assert.Equal(head, await Mergeable(jobs));
        Assert.True((bool)Assert.Single(await Waiting(jobs))["can_merge"]!);
        Assert.Equal(first == "failed" ? 1 : 0, Rerun.Posted(jobs).Count);
    }

    /// <summary>A card that met the stopped project is due again after the resume, and gets its
    /// Merge.</summary>
    [Fact]
    public async Task ResumingAProjectChecksItsWaitingCardsAgain()
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        var head = await Approved(jobs);
        await Merged.Stop(jobs);
        Merged.Ci(jobs, head, Merged.GreenRuns, Merged.GreenStatuses);
        await Merged.Check(jobs);
        Assert.Equal(MergeCheck.Stopped, (await Built.Card(jobs, Merged.Card)).Reason);
        Assert.False(await Merged.Due(jobs));
        Assert.Null(await Mergeable(jobs));

        var resumed = await jobs.Routes.App.SendJson("POST", $"/devflow/api/projects/{jobs.Project}/resume", Contract.Token, $$"""{"commit": "{{new string('e', 40)}}"}""");
        Assert.Equal(StatusCodes.Status204NoContent, resumed.Response.StatusCode);
        Assert.True(await Merged.Due(jobs));

        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        Assert.Equal(MergeCheck.Always, (await Built.Card(jobs, Merged.Card)).Reason);
        Assert.Equal(head, await Mergeable(jobs));
        Assert.True((bool)Assert.Single(await Waiting(jobs))["can_merge"]!);
    }

    /// <summary>Each card waiting with a pull request and no conflict under way, nor a recheck to
    /// come, is due after the migration that brought <c>cards.mergeable_commit</c>.</summary>
    [Fact]
    public async Task CardsWaitingBeforeTheMigrationAreCheckedAgain()
    {
        await using var database = await Databases.DevFlow.Empty(Ct);
        var all = Migrator.Embedded(typeof(Commands).Assembly);
        var migration = Assert.Single(all, each => each.Name == "card_mergeable_commit");
        await using (var owner = await database.OpenOwner(Ct))
        {
            await Migrator.Run(owner, DevFlowSettings.Service, [.. all.Where(each => each.Version < migration.Version)], Ct);
        }

        var project = Guid.CreateVersion7();
        var user = Guid.CreateVersion7();
        await using (var admin = await database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO projects (id, user_id, code_host, installation_id, repository_id, owner, name, created_at)
                VALUES (@project, @user, 'github', 41, 9001, 'Adamniels', 'Personal-platform', now());
                INSERT INTO cards (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at,
                                   picked_body_sha256, picked_title, picked_body, pull_request_number, pull_request_url, merge_check_due, resolving_at)
                SELECT gen_random_uuid(), @project, @user, n, 'Card', 'https://github.com/Adamniels/Personal-platform/issues/' || n, s, 'none', now(), now(), now(),
                       sha256('body'::bytea), 'Card', 'body', p, CASE WHEN p IS NOT NULL THEN 'https://github.com/Adamniels/Personal-platform/pull/' || p END, false, r
                FROM (VALUES (1, 'waiting_for_owner', 11, NULL::text),
                             (2, 'waiting_for_owner', 12, repeat('a', 40)),
                             (3, 'waiting_for_owner', NULL, NULL),
                             (4, 'reviewing', 14, NULL)) AS c(n, s, p, r);
                """,
                new { project, user },
                cancellationToken: Ct));
        }

        await using (var owner = await database.OpenOwner(Ct))
        {
            // Up to it alone, so a later migration does not change what is run here.
            Assert.Equal([migration.Version], (await Migrator.Run(owner, DevFlowSettings.Service, [.. all.Where(each => each.Version <= migration.Version)], Ct)).Select(each => each.Version));
        }

        await using (var admin = await database.OpenAdmin(Ct))
        {
            var due = (await admin.QueryAsync<(int, bool)>(new CommandDefinition(
                "SELECT number, merge_check_due FROM cards WHERE project_id = @project ORDER BY number", new { project }, cancellationToken: Ct))).ToList();
            Assert.Equal([(1, true), (2, false), (3, false), (4, false)], due);
        }
    }

    /// <summary>The card's head pushed 31 minutes ago, so CI that has not reported did not.</summary>
    private static Task PushedLongAgo(Jobs.Jobs jobs) =>
        Merged.Sql(jobs, "UPDATE runs SET finished_at = finished_at - interval '31 minutes' WHERE project_id = @project");

    private static async Task<DateTime> ChangedAt(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<DateTime>(new CommandDefinition(
            "SELECT changed_at FROM cards WHERE project_id = @project AND number = @number",
            new { project = jobs.Project, number = Merged.Card },
            cancellationToken: Ct));
    }

    private static JsonObject Rechecked(string branch) => new()
    {
        ["worker_id"] = Jobs.Jobs.FirstWorker,
        ["outcome"] = "succeeded",
        ["report"] = null,
        ["failure"] = null,
        ["check"] = new JsonObject { ["exit_code"] = 0, ["output"] = "Tests: 12 passed" },
        ["branch"] = branch,
        ["head_commit"] = null,
        ["auth_method"] = null,
        ["usage"] = new JsonObject(),
        ["duration_ms"] = 60000,
        ["stderr"] = "",
    };
}