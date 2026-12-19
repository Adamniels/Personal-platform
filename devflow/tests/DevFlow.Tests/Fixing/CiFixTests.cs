using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Fixing;
using DevFlow.Protocol;
using DevFlow.Tests.Merging;
using DevFlow.Tests.PullRequests;

namespace DevFlow.Tests.Fixing;

/// <summary>
/// A card whose CI failed for good on its approved head, with its failed jobs' logs read, goes back
/// to its developer as a fix round, told what failed: it fixes what the card caused, and the fix is
/// reviewed and its CI read afresh, or it changes nothing and says why, and the card waits for the
/// owner, merging only once CI has passed. Against real Postgres and the fake code host. See
/// "Fixing" and "The merge check" in devflow/README.md.
/// </summary>
public sealed class CiFixTests
{
    private static CancellationToken Ct => Jobs.Jobs.Ct;

    private const string DotnetLog = """
        2026-12-06T09:14:02.2234567Z Build succeeded.
        2026-12-06T09:14:05.0000000Z   Failed DevFlow.Tests.Merging.SomeTests.ATest [12 ms]
        2026-12-06T09:14:05.0000001Z   Error Message:
        2026-12-06T09:14:05.0000002Z    Assert.Equal() Failure: Values differ
        2026-12-06T09:14:06.1000000Z ##[error]Process completed with exit code 1.

        """;

    private const string CiOkLog = """
        2026-12-06T09:19:45.0000000Z dotnet: failure
        2026-12-06T09:19:45.1000000Z ##[error]Process completed with exit code 1.

        """;

    /// <summary>What a card says once its CI failed for good, as the merge check words it.</summary>
    private const string CiFailedLine = "CI failed: ci-ok";

    /// <summary>The two jobs of CI's run on <paramref name="commit"/>, each with its log, and CI
    /// failed there, with <paramref name="checkRuns"/> and <paramref name="statuses"/> in place of
    /// the one failed Actions check when given.</summary>
    private static void Fail(Jobs.Jobs jobs, string commit, IReadOnlyList<CheckRun>? checkRuns = null, IReadOnlyList<CommitStatus>? statuses = null)
    {
        Rerun.Fail(jobs, commit);
        Merged.Change(jobs, repository => repository with
        {
            Commits = [.. repository.Commits.Select(each => each.Id == commit
                ? each with
                {
                    CheckRuns = checkRuns ?? each.CheckRuns,
                    Statuses = statuses ?? each.Statuses,
                    Jobs = [new FakeJob(11, Rerun.RunId, "ci-ok", CheckConclusion.Failure, CiOkLog), new FakeJob(12, Rerun.RunId, "dotnet (devflow)", CheckConclusion.Failure, DotnetLog)],
                }
                : each)],
        });
    }

    /// <summary>The card built and approved, CI not run again, then failing on its head with both
    /// jobs' logs, and the merge check run. Its head.</summary>
    private static async Task<string> FailedForGood(Jobs.Jobs jobs, IReadOnlyList<CheckRun>? checkRuns = null, IReadOnlyList<CommitStatus>? statuses = null)
    {
        await Rerun.Setting(jobs, on: false);
        var head = (string)(await Merged.Approved(jobs, green: false))["head_commit"]!;
        Fail(jobs, head, checkRuns, statuses);
        await Merged.Check(jobs);
        return head;
    }

    /// <summary>A fix's result answering both jobs, F1 the test's and F2 ci-ok's.</summary>
    private static JsonObject Answered(string first = "Fixed: the list is sorted by date again, with a test.", string second = "ci-ok judges the others; it passes once dotnet does.") =>
        Built.Prepared(Fixed.Report(("F1", first), ("F2", second)));

    private static async Task<int> Count(Jobs.Jobs jobs, string sql)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<int>(new CommandDefinition(sql, new { project = jobs.Project }, cancellationToken: Ct));
    }

    private static Task<int> Runs(Jobs.Jobs jobs, string kind) =>
        Count(jobs, $"SELECT count(*)::int FROM runs WHERE project_id = @project AND kind = '{kind}'");

    [Fact]
    public async Task FailedCiStartsARound()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var head = await FailedForGood(jobs);

        Assert.Equal(("fixing", "Round 1 of 3: CI failed; a fix runs next"), await Merged.State(jobs));
        Assert.Equal(1, await Fixed.RoundsUsed(jobs, Merged.Card));
        Assert.False(await Merged.Due(jobs));

        // Its fix is handed the jobs, and its run records the head's ci_failures row it answers.
        Fixed.Later(jobs);
        var job = await jobs.Job();
        Assert.Equal(Job.Fix, (string)job["kind"]!);
        Assert.Equal(1, (int)job["to_fix"]!["round"]!);
        Assert.Equal(head, (string)job["to_fix"]!["commit"]!);
        var brief = (string)job["brief"]!;
        Assert.Contains("### The CI that failed", brief, StringComparison.Ordinal);
        Assert.Contains("job: dotnet (devflow)", brief, StringComparison.Ordinal);
        Assert.Contains("  Failed DevFlow.Tests.Merging.SomeTests.ATest [12 ms]", brief, StringComparison.Ordinal);
        Assert.True(brief.IndexOf("#### F1", StringComparison.Ordinal) < brief.IndexOf("job: dotnet (devflow)", StringComparison.Ordinal));
        Assert.Equal(1, await Count(jobs, """
            SELECT count(*)::int FROM runs r JOIN ci_failures f ON f.id = r.fix_ci_failure_id
            WHERE r.project_id = @project AND r.kind = 'fix' AND f.head_commit = r.from_commit
            """));
    }

    [Fact]
    public async Task AFixThatChangedTheBranchIsReviewed()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var head = await FailedForGood(jobs);

        var ran = await Fixed.Fix(jobs, Answered());
        var fixedHead = (string)ran["head_commit"]!;
        Assert.NotEqual(head, fixedHead);
        Assert.Equal("reviewing", (await Merged.State(jobs)).State);

        // Its new commit is reviewed, with this round in its earlier rounds, the jobs and the
        // replies under their labels.
        Fixed.Later(jobs);
        var review = await jobs.Job();
        Assert.Equal(Job.Review, (string)review["kind"]!);
        Assert.Equal(fixedHead, (string)review["to_review"]!["commit"]!);
        var round = Assert.Single(review["to_review"]!["earlier"]!.AsArray())!;
        Assert.Equal(["F1", "F2"], round["ci_jobs"]!.AsArray().Select(each => (string)each!["label"]!));
        Assert.Equal("dotnet (devflow)", (string)round["ci_jobs"]![0]!["name"]!);
        Assert.Equal(["F1", "F2"], round["replies"]!.AsArray().Select(each => (string)each!["to"]!));
        var verdict = Jobs.Jobs.Result(Jobs.Jobs.FirstWorker, (string)review["branch"]!, Built.Verdict("approve"), checkExit: null);
        verdict["head_commit"] = fixedHead;
        await jobs.Post(WorkerApi.ResultPath((Guid)review["job_id"]!), verdict);

        // CI is read afresh there: nothing merges until it reports, then it merges as it passes.
        await Merged.Check(jobs);
        Assert.Empty(Merged.AppMerges(jobs));
        Merged.Ci(jobs, fixedHead, Merged.GreenRuns, Merged.GreenStatuses);
        await Merged.Check(jobs);
        Assert.Equal(fixedHead, Assert.Single(Merged.AppMerges(jobs)).Commit);
    }

    [Fact]
    public async Task AFixThatChangedNothingWaitsForTheOwner()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var head = await FailedForGood(jobs);

        var ran = await Fixed.Fix(jobs, Answered(first: "Not the card's: the test fails only sometimes, on the clock.", second: "Not the card's."), leaveNoCommit: true);
        Assert.Equal(head, (string)ran["head_commit"]!);

        // It waits for the owner, with no new review.
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; the developer changed nothing"), await Merged.State(jobs));
        Assert.False(await Merged.Due(jobs));
        await Merged.Check(jobs);
        Assert.Equal(1, await Runs(jobs, "review"));
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; the developer changed nothing"), await Merged.State(jobs));

        // Its page and "Waiting for you" show the answer under the job it answers.
        var (_, story) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/{Merged.Card}");
        var shown = Assert.Single(story!["ci_failures"]!.AsArray())!;
        Assert.Equal(
            [("dotnet (devflow)", "Not the card's: the test fails only sometimes, on the clock."), ("ci-ok", "Not the card's.")],
            shown["jobs"]!.AsArray().Select(job => ((string)job!["name"]!, (string?)job["answer"])));
        var waiting = Assert.Single(await CardMergeOfferTests.Waiting(jobs));
        Assert.Equal("Not the card's.", (string?)waiting["ci_failure"]!["jobs"]![1]!["answer"]);

        // CI run again at that commit, by the owner on GitHub, failing again: it is not handed to an
        // agent again, and the card waits as CI failing does.
        Rerun.Running(jobs, head);
        await Merged.Check(jobs);
        Assert.True(await Merged.Due(jobs));
        Fail(jobs, head);
        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", CiFailedLine), await Merged.State(jobs));
        Assert.Equal(1, await Runs(jobs, "fix"));
        Assert.Equal(1, await Fixed.RoundsUsed(jobs, Merged.Card));
    }

    [Fact]
    public async Task NothingMergesOnTheAgentsWord()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var head = await FailedForGood(jobs);
        await Fixed.Fix(jobs, Answered(first: "Not the card's.", second: "Not the card's."), leaveNoCommit: true);

        // The agent said the failure is not the card's: nothing merges while CI has failed there.
        await Merged.Check(jobs);
        Fixed.Later(jobs);
        await Merged.Check(jobs);
        Assert.Empty(Merged.AppMerges(jobs));

        // Once CI passes on its head, it merges, the review approving that commit.
        Rerun.Green(jobs, head);
        await Merged.Check(jobs);
        await Merged.Check(jobs);
        Assert.Equal(head, Assert.Single(Merged.AppMerges(jobs)).Commit);
    }

    [Fact]
    public async Task WithNoRoundsLeftItWaitsForTheOwner()
    {
        // The project gives none.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            await Merged.Sql(jobs, "UPDATE project_settings SET fix_rounds_card = 0 WHERE project_id = @project");
            await FailedForGood(jobs);
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; the fix rounds are used up"), await Merged.State(jobs));
            Assert.False(await Merged.Due(jobs));
            Assert.Equal(0, await Runs(jobs, "fix"));
            Assert.Equal(0, await Fixed.RoundsUsed(jobs, Merged.Card));
        }

        // Every round already used, by its reviews.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            await Rerun.Setting(jobs, on: false);
            var head = (string)(await Merged.Approved(jobs, green: false))["head_commit"]!;
            await Merged.Sql(jobs, "UPDATE cards SET fix_rounds = 3 WHERE project_id = @project");
            Fail(jobs, head);
            await Merged.Check(jobs);
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; the fix rounds are used up"), await Merged.State(jobs));
            Assert.Equal(0, await Runs(jobs, "fix"));
            Assert.Equal(3, await Fixed.RoundsUsed(jobs, Merged.Card));
        }
    }

    [Fact]
    public async Task AFailureNoLogExplainsIsTheOwners()
    {
        // A status that failed beside the Actions job.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            await FailedForGood(jobs, statuses: [new CommitStatus("deploy/preview", StatusState.Failure, "Broke")]);
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await Merged.State(jobs));
            Assert.Equal(0, await Fixed.RoundsUsed(jobs, Merged.Card));
        }

        // Another app's check that failed beside it.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            await FailedForGood(jobs, checkRuns: [new CheckRun(Rerun.Check, CheckStatus.Completed, CheckConclusion.Failure, "github-actions"), new CheckRun("lint", CheckStatus.Completed, CheckConclusion.Failure, "circleci")]);
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await Merged.State(jobs));
            Assert.Equal(0, await Fixed.RoundsUsed(jobs, Merged.Card));
        }

        // Logs that could not be read: the app may not read Actions.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            Rerun.Grant(jobs, FakeInstallation.Read);
            await FailedForGood(jobs);
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await Merged.State(jobs));
            Assert.Equal(0, await Fixed.RoundsUsed(jobs, Merged.Card));
        }

        // Logs that could not be read for ten minutes.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            jobs.Routes.Host.Unavailable["FailedJobs"] = true;
            await FailedForGood(jobs);
            for (var minute = 0; minute < 11; minute++)
            {
                jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
                await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
                await Merged.Check(jobs);
            }

            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await Merged.State(jobs));
            Assert.Equal(0, await Fixed.RoundsUsed(jobs, Merged.Card));
        }
    }

    [Fact]
    public async Task TheOwnerCanStillSendItBack()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await FailedForGood(jobs);
        await Fixed.Fix(jobs, Answered(first: "Not the card's.", second: "Not the card's."), leaveNoCommit: true);
        Assert.Equal("waiting_for_owner", (await Merged.State(jobs)).State);

        // His comment on the card waiting so starts a fix, as it does today: it answers his comment,
        // and no CI.
        Fixed.Later(jobs);
        Fixed.Comment(jobs, await Merged.PullNumber(jobs), Jobs.Jobs.Owner, "The clock test is ours: fix it here.");
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        Assert.Equal(("fixing", FixRounds.Commented), await Merged.State(jobs));

        Fixed.Later(jobs);
        var job = await jobs.Job();
        Assert.Equal(Job.Fix, (string)job["kind"]!);
        Assert.Null(job["to_fix"]!["round"]);
        var brief = (string)job["brief"]!;
        Assert.Contains("The clock test is ours: fix it here.", brief, StringComparison.Ordinal);
        Assert.DoesNotContain("### The CI that failed", brief, StringComparison.Ordinal);
    }
}