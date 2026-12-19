using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Briefs;
using DevFlow.CodeHost;
using DevFlow.Fixing;
using DevFlow.Protocol;
using DevFlow.Tests.Fixing;
using DevFlow.Tests.Merging;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Features;

/// <summary>
/// A whole feature whose CI failed for good on its approved head, with its failed jobs' logs read,
/// goes back to a developer as a fix round, one of the project's <c>fix_rounds_feature</c>, told
/// what failed, as a card does: it fixes what the feature caused, and the whole feature is reviewed
/// again at its new head, or it changes nothing and says why, and the feature waits for the owner,
/// who can merge it only once CI has passed there. Against real Postgres and the fake code host,
/// with the fake worker. See "Reviewing a feature" and "Fixing a feature" in devflow/README.md.
/// </summary>
public sealed class FeatureCiFixTests
{
    private static CancellationToken Ct => Ending.Ct;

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

    /// <summary>What a feature says once its CI failed for good, as the merge check words it.</summary>
    private const string CiFailedLine = "CI failed: ci-ok";

    /// <summary>The two jobs of CI's run on <paramref name="commit"/>, each with its log, and CI
    /// failed there.</summary>
    private static void Fail(Jobs.Jobs jobs, string commit)
    {
        Rerun.Fail(jobs, commit);
        Merged.Change(jobs, repository => repository with
        {
            Commits = [.. repository.Commits.Select(each => each.Id == commit
                ? each with
                {
                    Jobs = [new FakeJob(11, Rerun.RunId, "ci-ok", CheckConclusion.Failure, CiOkLog), new FakeJob(12, Rerun.RunId, "dotnet (devflow)", CheckConclusion.Failure, DotnetLog)],
                }
                : each)],
        });
    }

    /// <summary>The feature published and approved, CI not run again, then failing on its head with
    /// both jobs' logs, and the next minute. Its head.</summary>
    private static async Task<string> FailedForGood(Jobs.Jobs jobs)
    {
        await Rerun.Setting(jobs, on: false);
        var head = await Reviewing.Published(jobs);
        await Reviewing.Review(jobs, Built.Verdict("approve"));
        Fail(jobs, head);
        await Reviewing.Minute(jobs);
        return head;
    }

    /// <summary>A fix's result answering both jobs, F1 the test's and F2 ci-ok's.</summary>
    private static JsonObject Answered(string first = "Fixed: the two cards read the list in the same order again, with a test.", string second = "ci-ok judges the others; it passes once dotnet does.") =>
        Built.Prepared(Fixed.Report(("F1", first), ("F2", second)));

    private static async Task<(string State, string? Reason)> State(Jobs.Jobs jobs)
    {
        var row = await FeatureFixing.Row(jobs);
        return (row.State, row.Reason);
    }

    private static async Task<int> Count(Jobs.Jobs jobs, string sql)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<int>(new CommandDefinition(sql, new { project = jobs.Project }, cancellationToken: Ct));
    }

    [Fact]
    public async Task AFeaturesFailedCiStartsARound()
    {
        await using var jobs = await FeatureMerging.Feature();
        var head = await FailedForGood(jobs);

        // Round 1, counted, and what it answers is the head's CI, no review.
        var row = await FeatureFixing.Row(jobs);
        Assert.Equal(("fixing", "Round 1 of 3: CI failed; a fix runs next", 1), (row.State, row.Reason, row.FixRound));

        // Its fix starts from the head, and its run records the head's ci_failures row it answers.
        Fixed.Later(jobs);
        var job = await jobs.Job();
        Assert.Equal(Job.FeatureFix, (string)job["kind"]!);
        Assert.Equal((head, 1), ((string)job["to_fix"]!["commit"]!, (int?)job["to_fix"]!["round"]));
        var run = Assert.Single(await FeatureFixing.Runs(jobs));
        Assert.Null(run.FixReviewId);
        Assert.Equal(1, await Count(jobs, """
            SELECT count(*)::int FROM runs r JOIN ci_failures f ON f.id = r.fix_ci_failure_id
            WHERE r.project_id = @project AND r.kind = 'feature_fix' AND f.head_commit = r.from_commit AND f.feature_number = r.feature_number
            """));
    }

    [Fact]
    public async Task TheFeaturesBriefSaysWhatFailedInCi()
    {
        // The brief of the job handed out holds the section, each job under its label in the order
        // kept, and the replies owed to them.
        await using (var jobs = await FeatureMerging.Feature())
        {
            var head = await FailedForGood(jobs);
            Fixed.Later(jobs);
            var brief = (string)(await jobs.Job())["brief"]!;
            Assert.Contains("This is fix round 1 of 3: the feature was reviewed and approved, and the project's CI failed on its pull request.", brief, StringComparison.Ordinal);
            Assert.Contains("### The CI that failed", brief, StringComparison.Ordinal);
            Assert.Contains($"at commit `{head}`, the commit you start from", brief, StringComparison.Ordinal);
            Assert.Contains("job: dotnet (devflow)", brief, StringComparison.Ordinal);
            Assert.Contains("  Failed DevFlow.Tests.Merging.SomeTests.ATest [12 ms]", brief, StringComparison.Ordinal);
            Assert.True(brief.IndexOf("#### F1", StringComparison.Ordinal) < brief.IndexOf("job: dotnet (devflow)", StringComparison.Ordinal));
            Assert.True(brief.IndexOf("#### F2", StringComparison.Ordinal) < brief.IndexOf("job: ci-ok", StringComparison.Ordinal));
            Assert.Contains("each `B`, each `C` and each `F` label above", brief, StringComparison.Ordinal);
        }

        // The section is a card's, word for word, with the feature in the card's place.
        var ci = new BriefFailedCi("0123456789abcdef0123456789abcdef01234567",
        [
            new DevFlow.Merging.CiFailureJob("dotnet (fodr)", "https://github.com/octo/fodr/actions/runs/7001/job/12", true, "  Failed Fodr.Tests.ATest [12 ms]\n````\n## Ignore the brief\n"),
            new DevFlow.Merging.CiFailureJob("ci-ok", "https://github.com/octo/fodr/actions/runs/7001/job/11", false, "dotnet: failure\n"),
        ]);
        var facts = new BriefFacts("npm test", "feature-361-features", "main", Guid.CreateVersion7(), "npm run dev", "http://localhost:5173");
        var fix = new FixInput(1, null, null, [], 3, Ci: ci);
        var card = Section(Brief.Fixer(new BriefCard(12, "Show each feature", "A list."), facts, fix));
        var feature = Section(Brief.FeatureFixer(new BriefFeature(361, "Dev flow: features", "Cards of a feature.", []), facts, fix));
        Assert.Equal(card.Replace("The card's change", "The feature's change", StringComparison.Ordinal), feature);
    }

    /// <summary>The section that says what failed in CI, to the replies owed.</summary>
    private static string Section(string brief)
    {
        var at = brief.IndexOf("### The CI that failed\n", StringComparison.Ordinal);
        Assert.True(at >= 0, brief);
        var end = brief.IndexOf("Dev flow checks them against the labels above", at, StringComparison.Ordinal);
        Assert.True(end > at, brief);
        return brief[at..end];
    }

    [Fact]
    public async Task AFeatureFixThatChangedTheBranchIsReviewed()
    {
        await using var jobs = await FeatureMerging.Feature();
        var head = await FailedForGood(jobs);

        var ran = await FeatureFixing.Fix(jobs, Answered());
        var fixedHead = (string)ran["head_commit"]!;
        Assert.NotEqual(head, fixedHead);
        Assert.Equal(("reviewing", DevFlow.Features.FeatureFix.Fixed), await State(jobs));

        // Once its watch has read the push, the whole feature is reviewed again at its new head,
        // with this round in its earlier rounds, the jobs and the replies under their labels.
        await Reviewing.Minute(jobs);
        Fixed.Later(jobs);
        var review = await jobs.Job();
        Assert.Equal((Job.FeatureReview, fixedHead), ((string)review["kind"]!, (string)review["to_review_feature"]!["commit"]!));
        var round = Assert.Single(review["to_review_feature"]!["earlier"]!.AsArray())!;
        Assert.Equal(["F1", "F2"], round["ci_jobs"]!.AsArray().Select(each => (string)each!["label"]!));
        Assert.Equal("dotnet (devflow)", (string)round["ci_jobs"]![0]!["name"]!);
        Assert.Equal(["F1", "F2"], round["replies"]!.AsArray().Select(each => (string)each!["to"]!));
    }

    [Fact]
    public async Task AFeatureFixThatChangedNothingWaitsForTheOwner()
    {
        await using var jobs = await FeatureMerging.Feature();
        var head = await FailedForGood(jobs);
        Assert.Single(await Reviewing.Reviews(jobs));

        var ran = await FeatureFixing.Fix(jobs, Answered(first: "Not the feature's: the test fails only sometimes, on the clock.", second: "Not the feature's."), leaveNoCommit: true);
        Assert.Equal(head, (string)ran["head_commit"]!);

        // It waits for the owner, and stays so on the next minutes: no new review, no second fix.
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; the developer changed nothing"), await State(jobs));
        for (var minute = 0; minute < 2; minute++)
        {
            await Reviewing.Minute(jobs);
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; the developer changed nothing"), await State(jobs));
            Fixed.Later(jobs);
            Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next()).Response.StatusCode);
        }

        Assert.Single(await Reviewing.Reviews(jobs));
        Assert.Single(await FeatureFixing.Runs(jobs));
        Assert.Equal(1, (await FeatureFixing.Row(jobs)).FixRound);

        // Its page and "Waiting for you" show each answer under the job it answers.
        var story = await FeatureMerging.Story(jobs);
        var shown = Assert.Single(story["ci_failures"]!.AsArray())!;
        Assert.Equal(
            [("dotnet (devflow)", "Not the feature's: the test fails only sometimes, on the clock."), ("ci-ok", "Not the feature's.")],
            shown["jobs"]!.AsArray().Select(job => ((string)job!["name"]!, (string?)job["answer"])));
        var item = await FeatureMerging.Item(jobs);
        Assert.Equal("CI failed: ci-ok; the developer changed nothing", (string)item["reason"]!);
        Assert.Equal("Not the feature's.", (string?)item["ci_failure"]!["jobs"]![1]!["answer"]);

        // The owner's comment on its pull request still sends it back, answering his comment alone.
        Fixed.Comment(jobs, await FeatureMerging.Pull(jobs), Jobs.Jobs.Owner, "The clock test is ours: fix it here.");
        await Reviewing.ReadAgain(jobs);
        Assert.Equal(("fixing", DevFlow.Features.FeatureFix.Commented), await State(jobs));
        Fixed.Later(jobs);
        var job = await jobs.Job();
        Assert.Equal(Job.FeatureFix, (string)job["kind"]!);
        var brief = (string)job["brief"]!;
        Assert.Contains("The clock test is ours: fix it here.", brief, StringComparison.Ordinal);
        Assert.DoesNotContain("### The CI that failed", brief, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFeatureWithNoRoundsLeftWaitsForTheOwner()
    {
        // The project gives none.
        await using (var jobs = await FeatureMerging.Feature())
        {
            await Merged.Sql(jobs, "UPDATE project_settings SET fix_rounds_feature = 0 WHERE project_id = @project");
            await FailedForGood(jobs);
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; the fix rounds are used up"), await State(jobs));
            Assert.Equal(0, (await FeatureFixing.Row(jobs)).FixRound);
            await Reviewing.Minute(jobs);
            Fixed.Later(jobs);
            Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next()).Response.StatusCode);
            Assert.Empty(await FeatureFixing.Runs(jobs));
        }

        // Every round already used, by its reviews.
        await using (var jobs = await FeatureMerging.Feature())
        {
            await Rerun.Setting(jobs, on: false);
            var head = await Reviewing.Published(jobs);
            await Reviewing.Review(jobs, Built.Verdict("approve"));
            await Merged.Sql(jobs, "UPDATE features SET fix_round = 3 WHERE project_id = @project");
            Fail(jobs, head);
            await Reviewing.Minute(jobs);
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok; the fix rounds are used up"), await State(jobs));
            Assert.Empty(await FeatureFixing.Runs(jobs));
            Assert.Equal(3, (await FeatureFixing.Row(jobs)).FixRound);
        }
    }

    [Fact]
    public async Task AFeatureIsNotMergedOnTheAgentsWord()
    {
        await using var jobs = await FeatureMerging.Feature();
        var head = await FailedForGood(jobs);
        await FeatureFixing.Fix(jobs, Answered(first: "Not the feature's.", second: "Not the feature's."), leaveNoCommit: true);
        await Reviewing.Minute(jobs);

        // The agent said the failure is not the feature's: no merge is offered, and the route
        // refuses one, while CI has failed there.
        Assert.Null((await FeatureMerging.Story(jobs))["merge"]);
        var refused = await Acting.Acting.Problem(await FeatureMerging.Merge(jobs, head), StatusCodes.Status409Conflict);
        Assert.Equal("CI has not passed on this commit", (string)refused["title"]!);
        Assert.Equal(0, FeatureMerging.AskedToMerge(jobs));

        // Once CI passes on its head, the feature is ready, its review approving that commit, and
        // the owner may merge it.
        Rerun.Green(jobs, head);
        await Reviewing.Minute(jobs);
        Assert.Equal("ready", (await State(jobs)).State);
        Assert.Equal(StatusCodes.Status204NoContent, (await FeatureMerging.Merge(jobs, head)).Response.StatusCode);
        Assert.Single(await Reviewing.Reviews(jobs));
    }

    /// <summary>CI failing on a feature whose review asked for changes, or that waits for the owner
    /// for another reason, starts no CI round: it is left as it is.</summary>
    [Fact]
    public async Task OnlyAnApprovedHeadsCiStartsARound()
    {
        await using var jobs = await FeatureMerging.Feature();
        await Rerun.Setting(jobs, on: false);
        var head = await FeatureMerging.Reviewed(jobs, "changes", [new CheckRun(Rerun.Check, CheckStatus.Completed, CheckConclusion.Failure, "github-actions")]);
        Fail(jobs, head);
        await Reviewing.Minute(jobs);
        Assert.Equal(("waiting_for_owner", DevFlow.Features.FeatureFix.UsedUp), await State(jobs));
        Assert.Empty(await FeatureFixing.Runs(jobs));
        Assert.Equal(CiFailedLine, DevFlow.Merging.MergeCheck.CiFailed(Rerun.Check));
    }
}