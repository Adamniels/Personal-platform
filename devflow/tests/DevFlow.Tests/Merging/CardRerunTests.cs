using System.Text.Json.Nodes;

using DevFlow.CodeHost;
using DevFlow.Merging;
using DevFlow.Protocol;
using DevFlow.Tests.Features;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Merging;

/// <summary>
/// CI that failed on the head of a card's pull request is run again once before the card waits for
/// the owner: its failed workflow runs run again as the app, recorded in <c>ci_reruns</c> first,
/// once per head, also when two checks run at once. Against real Postgres and the fake code host.
/// See "Failed CI is run again once" in devflow/README.md.
/// </summary>
public sealed class CardRerunTests
{
    private static CancellationToken Ct => Jobs.Jobs.Ct;

    private static async Task<(string State, string? Reason)> State(Jobs.Jobs jobs)
    {
        var card = await Built.Card(jobs, Merged.Card);
        return (card.State, card.Reason);
    }

    /// <summary>The card built and approved while CI has not reported, then CI failed on its head.
    /// Its head.</summary>
    private static async Task<string> Failed(Jobs.Jobs jobs)
    {
        var built = await Merged.Approved(jobs, green: false);
        var head = (string)built["head_commit"]!;
        Rerun.Fail(jobs, head);
        return head;
    }

    [Fact]
    public async Task AFailedCardIsRunAgainOnce()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var head = await Failed(jobs);

        await Merged.Check(jobs);

        // Its failed run is run again by the app, with the key for that alone, and recorded first.
        var posted = Assert.Single(Rerun.Posted(jobs));
        Assert.Equal((Rerun.RunId, FakeCodeHost.AppLogin, "rerun_ci"), (posted.Run, posted.By, posted.Purpose));
        var row = Assert.Single(await Rerun.Rows(jobs));
        Assert.Equal((Jobs.Jobs.User, head, Rerun.RunId, Rerun.Check, "running"), (row.UserId, row.HeadCommit, Assert.Single(row.RunIds), Assert.Single(row.Checks), row.Outcome));
        Assert.Null(row.DecidedAt);

        // It waits saying so, and stays due, so it is checked again each minute.
        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));
        Assert.True(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));

        // While it runs, CI is still running, as it says today.
        Rerun.Running(jobs, head);
        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", MergeCheck.CiRunning), await State(jobs));
        Assert.True(await Merged.Due(jobs));

        // It passes, and the card merges; the re-run passed, and nothing more was run again.
        Rerun.Green(jobs, head);
        await Merged.Check(jobs);
        Assert.Equal(head, Assert.Single(Merged.AppMerges(jobs)).Commit);
        Assert.Equal("done", (await State(jobs)).State);
        row = Assert.Single(await Rerun.Rows(jobs));
        Assert.Equal("passed", row.Outcome);
        Assert.NotNull(row.DecidedAt);
        Assert.Single(Rerun.Posted(jobs));
    }

    /// <summary>A card that changes .github/ has its failed CI run again once, as any card: CI
    /// decides before the .github/ rule. Passing, it waits with the .github/ reason and can be
    /// merged; failing again, it says so and cannot.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWorkflowChangesFailedCiIsRunAgain(bool passes)
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        var built = await Built.Run(jobs, Built.Prepared(Built.Report()));
        var head = (string)built["head_commit"]!;
        Merged.Files(jobs, await Merged.PullNumber(jobs), [new ChangedFile(".github/workflows/ci.yml", null)]);
        Rerun.Fail(jobs, head);
        await Built.Review(jobs, Built.Verdict("approve"));

        var posted = Assert.Single(Rerun.Posted(jobs));
        Assert.Equal(Rerun.RunId, posted.Run);
        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));
        Assert.True(await Merged.Due(jobs));

        if (passes)
        {
            Rerun.Green(jobs, head);
        }
        else
        {
            Rerun.Fail(jobs, head, attempt: 2);
        }

        await Merged.Check(jobs);
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
        Assert.Single(Rerun.Posted(jobs));
        var waiting = Assert.Single(await CardMergeOfferTests.Waiting(jobs));
        if (passes)
        {
            Assert.Equal(("waiting_for_owner", MergeCheck.UnderDotGithub(".github/workflows/ci.yml")), await State(jobs));
            Assert.Equal("passed", Assert.Single(await Rerun.Rows(jobs)).Outcome);
            Assert.True((bool)waiting["can_merge"]!);
            Assert.Equal(head, (string)waiting["head_commit"]!);
            Assert.Equal(StatusCodes.Status204NoContent, (await CardMergeOfferTests.MergeRoute(jobs, head)).StatusCode);
        }
        else
        {
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok, again after Dev flow ran its failed jobs again"), await State(jobs));
            Assert.False((bool)waiting["can_merge"]!);
            var refused = await CardMergeOfferTests.MergeRoute(jobs, head);
            Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
            Assert.Equal("This card cannot be merged yet", (string)refused.Body!["title"]!);
        }
    }

    [Fact]
    public async Task ACardFailingAgainWaitsForTheOwner()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var head = await Failed(jobs);
        await Merged.Check(jobs);
        Assert.Single(Rerun.Posted(jobs));

        // Failing again on the same head: the owner's, recorded failed.
        Rerun.Fail(jobs, head, attempt: 2);
        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok, again after Dev flow ran its failed jobs again"), await State(jobs));
        Assert.False(await Merged.Due(jobs));
        var row = Assert.Single(await Rerun.Rows(jobs));
        Assert.Equal("failed", row.Outcome);
        Assert.NotNull(row.DecidedAt);

        // And nothing is run a second time, however often it is checked, even with its run back on
        // its first attempt.
        Rerun.Fail(jobs, head);
        await Merged.Sql(jobs, "UPDATE cards SET merge_check_due = true WHERE project_id = @project");
        await Merged.Check(jobs);
        Assert.Single(Rerun.Posted(jobs));
        Assert.Equal(1, Rerun.Asked(jobs));
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok, again after Dev flow ran its failed jobs again"), await State(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    /// <summary>A re-run that passed while a status it does not run still fails has ended, and the
    /// card is the owner's rather than waiting on a re-run that is over.</summary>
    [Fact]
    public async Task ARerunThatPassedBesideAFailedStatusIsOver()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var head = await Failed(jobs);
        CommitStatus preview = new("deploy/preview", StatusState.Failure, null);
        Merged.Change(jobs, repository => repository with
        {
            Commits = [.. repository.Commits.Select(each => each.Id == head ? each with { Statuses = [preview] } : each)],
        });
        await Merged.Check(jobs);
        Assert.Single(Rerun.Posted(jobs));

        Merged.Change(jobs, repository => repository with
        {
            Commits =
            [
                .. repository.Commits.Where(each => each.Id != head),
                new FakeCommit(head, [preview], [new CheckRun(Rerun.Check, CheckStatus.Completed, CheckConclusion.Success, "github-actions")], [new WorkflowRun(Rerun.RunId, "CI", CheckStatus.Completed, CheckConclusion.Success, 2)]),
            ],
        });
        await Merged.Check(jobs);

        Assert.Equal(("waiting_for_owner", CiRerun.FailedAgain("deploy/preview")), await State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Equal("failed", Assert.Single(await Rerun.Rows(jobs)).Outcome);
        Assert.Single(Rerun.Posted(jobs));
    }

    /// <summary>A new head is run again on its own: here Dev flow's bringing in of main, which the
    /// slice names beside a fix, whatever its earlier head had.</summary>
    [Fact]
    public async Task ANewHeadIsRunAgainOnItsOwn()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var first = await Failed(jobs);
        await Merged.Check(jobs);
        Rerun.Fail(jobs, first, attempt: 2);
        await Merged.Check(jobs);
        Assert.Equal("failed", Assert.Single(await Rerun.Rows(jobs)).Outcome);

        // Main moves on: the card waiting for me is brought up to date, and a worker checks the merge.
        await Ending.MoveMain(jobs, "Main moves on");
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        var merge = Assert.Single(Ending.BringIns(jobs)).Commit!;
        var job = await jobs.Job();
        Assert.Equal(Job.Recheck, (string)job["kind"]!);
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Post(WorkerApi.ResultPath((Guid)job["job_id"]!), Rechecked((string)job["branch"]!))).Response.StatusCode);
        Assert.True(await Merged.Due(jobs));

        // CI fails on the new head: it is run again, its own row beside the first head's.
        Rerun.Fail(jobs, merge, runId: Rerun.RunId + 1);
        await Merged.Check(jobs);
        Assert.Equal([Rerun.RunId, Rerun.RunId + 1], Rerun.Posted(jobs).Select(write => write.Run));
        var rows = await Rerun.Rows(jobs);
        Assert.Equal([(first, "failed"), (merge, "running")], rows.Select(row => (row.HeadCommit, row.Outcome)));
        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));
        Assert.True(await Merged.Due(jobs));
    }

    /// <summary>A card's story answers each re-run of its heads, oldest first, with its commit, its
    /// checks, its outcome and when it was asked for; none before one. See "A card's page" in
    /// devflow/README.md.</summary>
    [Fact]
    public async Task TheCardStoryListsItsReruns()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var story = $"/devflow/api/projects/{jobs.Project}/cards/{Merged.Card}";
        var first = await Failed(jobs);
        Assert.Empty(await Rerun.Story(jobs, story));

        // Its first head is run again, and fails again.
        var askedFirst = jobs.Routes.Time.GetUtcNow();
        await Merged.Check(jobs);
        var shown = Assert.Single(await Rerun.Story(jobs, story));
        Assert.Equal((first, Rerun.Check, "running"), (shown.Commit, Assert.Single(shown.Checks), shown.Outcome));
        Assert.Equal(askedFirst, shown.RequestedAt, TimeSpan.FromMilliseconds(1));
        Rerun.Fail(jobs, first, attempt: 2);
        await Merged.Check(jobs);

        // Main is brought in: the new head is run again, and passes, so the card merges.
        await Ending.MoveMain(jobs, "Main moves on");
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(5));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        var merge = Assert.Single(Ending.BringIns(jobs)).Commit!;
        var job = await jobs.Job();
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Post(WorkerApi.ResultPath((Guid)job["job_id"]!), Rechecked((string)job["branch"]!))).Response.StatusCode);
        Rerun.Fail(jobs, merge, runId: Rerun.RunId + 1);
        var askedSecond = jobs.Routes.Time.GetUtcNow();
        await Merged.Check(jobs);
        Rerun.Green(jobs, merge, runId: Rerun.RunId + 1);
        await Merged.Check(jobs);
        Assert.Equal("done", (await State(jobs)).State);

        var both = await Rerun.Story(jobs, story);
        Assert.Equal([(first, "failed"), (merge, "passed")], both.Select(each => (each.Commit, each.Outcome)));
        Assert.All(both, each => Assert.Equal([Rerun.Check], each.Checks));
        Assert.Equal(askedSecond, both[1].RequestedAt, TimeSpan.FromMilliseconds(1));
        Assert.True(both[0].RequestedAt < both[1].RequestedAt);
    }

    [Fact]
    public async Task TwoChecksAtOnceRunItAgainOnce()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Failed(jobs);

        // Both checks read the workflow runs, so both decided to run it again, before either goes on.
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        jobs.Routes.Host.OnWorkflowRuns = async () =>
        {
            if (Interlocked.Increment(ref arrived) == 2)
            {
                both.SetResult();
            }

            await both.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        };
        await Task.WhenAll(Merged.Check(jobs), Merged.Check(jobs));

        Assert.Equal(2, arrived);
        Assert.Single(Rerun.Posted(jobs));
        Assert.Equal(1, Rerun.Asked(jobs));
        Assert.Equal("running", Assert.Single(await Rerun.Rows(jobs)).Outcome);
        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));
        Assert.True(await Merged.Due(jobs));
    }

    /// <summary>Both checks find no re-run of the head, and the second reads the workflow runs only
    /// once the first has posted its re-run and recorded the card: they are running again, on
    /// their second attempt, so nothing is to be run again, and the second answers by the re-run
    /// under way rather than by CI that failed for good.</summary>
    [Fact]
    public async Task ACheckThatReadsTheRunsAfterTheRerunWaitsForIt()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Failed(jobs);

        // Each reads the grant once it has found no row: the first goes on once both have, and the
        // second once the first has ended.
        var arrived = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<Task[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        jobs.Routes.Host.OnActionsGranted = async () =>
        {
            switch (Interlocked.Increment(ref arrived))
            {
                case 1:
                    await both.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
                    break;
                case 2:
                    both.SetResult();
                    var pair = await started.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
                    await Task.WhenAny(pair).WaitAsync(TimeSpan.FromSeconds(30), Ct);
                    break;
            }
        };
        Task[] checks = [Merged.Check(jobs), Merged.Check(jobs)];
        started.SetResult(checks);
        await Task.WhenAll(checks);

        Assert.Equal(2, arrived);
        Assert.Single(Rerun.Posted(jobs));
        Assert.Equal(1, Rerun.Asked(jobs));
        Assert.Equal("running", Assert.Single(await Rerun.Rows(jobs)).Outcome);
        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));
        Assert.True(await Merged.Due(jobs));
    }

    /// <summary>The second check reads CI as failed before the first posts its re-run, and finds the
    /// re-run's row only after: the failure it read is from before the re-run, whose workflow run is
    /// still on its second attempt, so the row stays running and the card waits for it.</summary>
    [Fact]
    public async Task AFailureReadBeforeTheRerunIsNotItsFailure()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Failed(jobs);

        // The first to read CI goes on only once the other check has ended.
        var arrived = 0;
        var started = new TaskCompletionSource<Task[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        jobs.Routes.Host.OnCheckRuns = async () =>
        {
            if (Interlocked.Increment(ref arrived) == 1)
            {
                var pair = await started.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
                await Task.WhenAny(pair).WaitAsync(TimeSpan.FromSeconds(30), Ct);
            }
        };
        Task[] checks = [Merged.Check(jobs), Merged.Check(jobs)];
        started.SetResult(checks);
        await Task.WhenAll(checks);

        Assert.Equal(2, arrived);
        Assert.Single(Rerun.Posted(jobs));
        Assert.Equal(1, Rerun.Asked(jobs));
        var row = Assert.Single(await Rerun.Rows(jobs));
        Assert.Equal("running", row.Outcome);
        Assert.Null(row.DecidedAt);
        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));
        Assert.True(await Merged.Due(jobs));
    }

    [Theory]
    [InlineData("setting off")]
    [InlineData("actions read")]
    [InlineData("actions none")]
    public async Task NothingIsRunAgainWithoutTheSettingOrTheGrant(string without)
    {
        await using var jobs = await Jobs.Jobs.Start();
        switch (without)
        {
            case "setting off":
                await Rerun.Setting(jobs, on: false);
                break;
            case "actions read":
                Rerun.Grant(jobs, FakeInstallation.Read);
                break;
            default:
                Rerun.Grant(jobs, FakeInstallation.None);
                break;
        }

        await Failed(jobs);
        await Merged.Check(jobs);

        Assert.Equal(("waiting_for_owner", MergeCheck.CiFailed(Rerun.Check)), await State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Rerun.Posted(jobs));
        Assert.Equal(0, Rerun.Asked(jobs));
        Assert.Empty(await Rerun.Rows(jobs));
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("unanswered")]
    public async Task ARerunGitHubRefusesWaitsForTheOwner(string answer)
    {
        await using var jobs = await Jobs.Jobs.Start();
        jobs.Routes.Host.RerunAnswer = answer == "refused"
            ? new WriteResult<long>.Refused(StatusCodes.Status403Forbidden, "Resource not accessible by integration")
            : new WriteResult<long>.Unavailable(RetryAt: null);
        var head = await Failed(jobs);

        await Merged.Check(jobs);

        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; Dev flow could not run it again"), await State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Equal(1, Rerun.Asked(jobs));
        var row = Assert.Single(await Rerun.Rows(jobs));
        Assert.Equal((head, "not_run"), (row.HeadCommit, row.Outcome));
        Assert.NotNull(row.DecidedAt);
    }

    /// <summary>With the grant or the workflow runs not read, nothing is run again yet, and the card
    /// stays due, as a read that failed is everywhere in the merge check; once the read answers, its
    /// failed run is run again, so GitHub failing for a minute does not cost the head its
    /// re-run.</summary>
    [Theory]
    [InlineData("ActionsGranted")]
    [InlineData("WorkflowRuns")]
    public async Task AReadThatFailedIsTriedAgain(string unread)
    {
        await using var jobs = await Jobs.Jobs.Start();
        jobs.Routes.Host.Unavailable[unread] = true;
        var head = await Failed(jobs);

        await Merged.Check(jobs);

        Assert.Equal(("waiting_for_owner", CiRerun.Unread), await State(jobs));
        Assert.True(await Merged.Due(jobs));
        Assert.Equal(0, Rerun.Asked(jobs));
        Assert.Empty(await Rerun.Rows(jobs));

        jobs.Routes.Host.Unavailable.Clear();
        await Merged.Check(jobs);

        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));
        Assert.Equal(Rerun.RunId, Assert.Single(Rerun.Posted(jobs)).Run);
        Assert.Equal((head, "running"), (Assert.Single(await Rerun.Rows(jobs)).HeadCommit, Assert.Single(await Rerun.Rows(jobs)).Outcome));
    }

    /// <summary>A recheck that passed, as its worker sends it.</summary>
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