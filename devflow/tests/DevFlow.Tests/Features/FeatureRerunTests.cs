using DevFlow.Merging;
using DevFlow.Tests.Merging;
using DevFlow.Tests.PullRequests;

namespace DevFlow.Tests.Features;

/// <summary>
/// CI that failed on the head of a feature's pull request, its review an approve, is run again once
/// before the feature waits for the owner, as a card's is. Against real Postgres and the fake code
/// host. See "Failed CI is run again once" and "Reviewing a feature" in devflow/README.md.
/// </summary>
public sealed class FeatureRerunTests
{
    /// <summary>The feature published, its review an approve, and CI failed on its head. Its
    /// head.</summary>
    private static async Task<string> Failed(Jobs.Jobs jobs)
    {
        var head = await Reviewing.Published(jobs);
        await Reviewing.Review(jobs, Built.Verdict("approve"));
        Rerun.Fail(jobs, head);
        return head;
    }

    private static async Task<(string State, string? Reason)> State(Jobs.Jobs jobs)
    {
        var row = await Ending.Row(jobs);
        return (row.State, row.Reason);
    }

    [Fact]
    public async Task AFailedFeatureIsRunAgainOnce()
    {
        await using var jobs = await Ending.Feature();
        var head = await Failed(jobs);

        await Reviewing.Minute(jobs);

        var posted = Assert.Single(Rerun.Posted(jobs));
        Assert.Equal((Rerun.RunId, "rerun_ci"), (posted.Run, posted.Purpose));
        var row = Assert.Single(await Rerun.Rows(jobs));
        Assert.Equal((head, "running"), (row.HeadCommit, row.Outcome));
        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));

        // While it runs, CI is still running; then it passes, and the feature is ready.
        Rerun.Running(jobs, head);
        await Reviewing.Minute(jobs);
        Assert.Equal(("waiting_for_owner", MergeCheck.CiRunning), await State(jobs));

        Rerun.Green(jobs, head);
        await Reviewing.Minute(jobs);
        Assert.Equal(("ready", (string?)null), await State(jobs));
        Assert.Equal("passed", Assert.Single(await Rerun.Rows(jobs)).Outcome);
        Assert.Single(Rerun.Posted(jobs));
    }

    /// <summary>A feature's story answers each re-run of its own head, as a card's does; its cards'
    /// stories never answer it. See "A feature's page" in devflow/README.md.</summary>
    [Fact]
    public async Task TheFeatureStoryListsItsReruns()
    {
        await using var jobs = await Ending.Feature();
        var story = FeaturePage.PathOf(jobs.Project);
        var card = $"/devflow/api/projects/{jobs.Project}/cards/{Ending.First}";
        var head = await Failed(jobs);
        Assert.Empty(await Rerun.Story(jobs, story));

        var asked = jobs.Routes.Time.GetUtcNow();
        await Reviewing.Minute(jobs);
        var shown = Assert.Single(await Rerun.Story(jobs, story));
        Assert.Equal((head, Rerun.Check, "running"), (shown.Commit, Assert.Single(shown.Checks), shown.Outcome));
        Assert.InRange(shown.RequestedAt, asked, jobs.Routes.Time.GetUtcNow());

        Rerun.Green(jobs, head);
        await Reviewing.Minute(jobs);
        Assert.Equal("passed", Assert.Single(await Rerun.Story(jobs, story)).Outcome);
        Assert.Empty(await Rerun.Story(jobs, card));
    }

    [Fact]
    public async Task AFeatureFailingAgainWaitsForTheOwner()
    {
        await using var jobs = await Ending.Feature();
        var head = await Failed(jobs);
        await Reviewing.Minute(jobs);
        Assert.Single(Rerun.Posted(jobs));

        Rerun.Fail(jobs, head, attempt: 2);
        await Reviewing.Minute(jobs);
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok, again after Dev flow ran its failed jobs again"), await State(jobs));
        Assert.Equal("failed", Assert.Single(await Rerun.Rows(jobs)).Outcome);

        // Read again each minute, as a feature waiting on CI is, it says the same and runs nothing
        // more.
        Rerun.Fail(jobs, head);
        await Reviewing.Minute(jobs);
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok, again after Dev flow ran its failed jobs again"), await State(jobs));
        Assert.Single(Rerun.Posted(jobs));
        Assert.Equal(1, Rerun.Asked(jobs));

        // And once CI passes there anyway, it is ready, as today.
        Rerun.Green(jobs, head);
        await Reviewing.Minute(jobs);
        Assert.Equal("ready", (await State(jobs)).State);
    }

    /// <summary>With the grant or the workflow runs not read, the feature says so and nothing is
    /// run again yet; read again on the next minute, as a feature waiting on CI is, its failed run
    /// is run again once the read answers, as a card's is.</summary>
    [Theory]
    [InlineData("ActionsGranted")]
    [InlineData("WorkflowRuns")]
    public async Task AFeatureWhoseReadFailedIsRunAgainTheNextMinute(string unread)
    {
        await using var jobs = await Ending.Feature();
        jobs.Routes.Host.Unavailable[unread] = true;
        var head = await Failed(jobs);

        await Reviewing.Minute(jobs);

        Assert.Equal(("waiting_for_owner", CiRerun.Unread), await State(jobs));
        Assert.Equal(0, Rerun.Asked(jobs));
        Assert.Empty(await Rerun.Rows(jobs));

        jobs.Routes.Host.Unavailable.Clear();
        await Reviewing.Minute(jobs);

        Assert.Equal(("waiting_for_owner", "CI failed on ci-ok; Dev flow is running its failed jobs again"), await State(jobs));
        Assert.Equal(Rerun.RunId, Assert.Single(Rerun.Posted(jobs)).Run);
        Assert.Equal((head, "running"), (Assert.Single(await Rerun.Rows(jobs)).HeadCommit, Assert.Single(await Rerun.Rows(jobs)).Outcome));
    }

    [Fact]
    public async Task AFeatureWithoutTheSettingWaitsAsToday()
    {
        await using var jobs = await Ending.Feature();
        await Rerun.Setting(jobs, on: false);
        await Failed(jobs);

        await Reviewing.Minute(jobs);

        Assert.Equal(("waiting_for_owner", MergeCheck.CiFailed(Rerun.Check)), await State(jobs));
        Assert.Equal(0, Rerun.Asked(jobs));
        Assert.Empty(await Rerun.Rows(jobs));
    }
}