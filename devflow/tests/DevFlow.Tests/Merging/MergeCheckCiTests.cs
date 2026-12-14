using DevFlow.CodeHost;
using DevFlow.Merging;

namespace DevFlow.Tests.Merging;

/// <summary>
/// The merge check and CI: running checks waited for, none at all waited for until it is silent,
/// and a failure named; and a read that does not answer is no merge, tried again on the next
/// minute. Against real Postgres and the fake code host. See <see cref="MergeCheckTests"/> and "The
/// merge check" in devflow/README.md.
/// </summary>
public sealed class MergeCheckCiTests
{
    [Theory]
    [InlineData("PullRequest", "its pull request")]
    [InlineData("Statuses", "CI on its commit")]
    [InlineData("CheckRuns", "CI on its commit")]
    [InlineData("LabelledIssues", "the card")]
    [InlineData("Edits", "the card")]
    public async Task WhatCannotBeReadIsNoMerge(string read, string what)
    {
        await using var jobs = await Jobs.Jobs.Start();
        var built = await Merged.Approved(jobs, green: false);
        Merged.Ci(jobs, (string)built["head_commit"]!, Merged.GreenRuns, Merged.GreenStatuses);

        // One read of the check does not answer: nothing is merged, and it is tried again.
        jobs.Routes.Host.Unavailable[read] = true;
        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", MergeCheck.CouldNotRead(what)), await Merged.State(jobs));
        Assert.Empty(Merged.AppMerges(jobs));

        // The next minute it answers, and the card merges.
        jobs.Routes.Host.Unavailable.Clear();
        await Merged.Check(jobs);
        Assert.Single(Merged.AppMerges(jobs));
        Assert.Equal("done", (await Merged.State(jobs)).State);
    }

    [Fact]
    public async Task NothingAnsweringIsNoMerge()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var built = await Merged.Approved(jobs, green: false);
        Merged.Ci(jobs, (string)built["head_commit"]!, Merged.GreenRuns, Merged.GreenStatuses);

        jobs.Fake.SetUnavailable(Jobs.Jobs.User, true);
        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", MergeCheck.CouldNotRead("its pull request")), await Merged.State(jobs));

        jobs.Fake.SetUnavailable(Jobs.Jobs.User, false);
        await Merged.Check(jobs);
        Assert.Single(Merged.AppMerges(jobs));
    }

    [Fact]
    public async Task CiIsWaitedFor()
    {
        // Checks still running wait, and once all completed and succeeded the card merges.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            var built = await Merged.Approved(jobs, green: false);
            var commit = (string)built["head_commit"]!;
            Merged.Ci(jobs, commit, [new("test", CheckStatus.InProgress, null, "github-actions")], [new("deploy/preview", StatusState.Pending, null)]);
            jobs.Routes.Time.Advance(TimeSpan.FromMinutes(45));
            await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
            await Merged.Check(jobs);
            Assert.Equal(("waiting_for_owner", MergeCheck.CiRunning), await Merged.State(jobs));
            Assert.Empty(Merged.AppMerges(jobs));

            Merged.Ci(jobs, commit, Merged.GreenRuns, Merged.GreenStatuses);
            await Merged.Check(jobs);
            Assert.Single(Merged.AppMerges(jobs));
        }

        // None at all: waited for until 30 minutes after the push, and then the owner's.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            await Merged.Approved(jobs, green: false);
            Assert.Equal(("waiting_for_owner", MergeCheck.CiNotYet), await Merged.State(jobs));
            // The build's branch was pushed as its result came back, a minute before the review;
            // 27 more is 28 after the push, and 2 after that is 30.
            jobs.Routes.Time.Advance(TimeSpan.FromMinutes(27));
            await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
            await Merged.Check(jobs);
            Assert.Equal(("waiting_for_owner", MergeCheck.CiNotYet), await Merged.State(jobs));

            jobs.Routes.Time.Advance(TimeSpan.FromMinutes(2));
            await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
            await Merged.Check(jobs);
            Assert.Equal(("waiting_for_owner", MergeCheck.CiSilent), await Merged.State(jobs));
            Assert.Empty(Merged.AppMerges(jobs));
        }

        // Only skipped or neutral jobs: CI ran nothing, and the card is mine.
        foreach (var conclusion in new[] { CheckConclusion.Neutral, CheckConclusion.Skipped })
        {
            await using var jobs = await Jobs.Jobs.Start();
            var built = await Merged.Approved(jobs, green: false);
            Merged.Ci(jobs, (string)built["head_commit"]!, [new("lint", CheckStatus.Completed, conclusion, "github-actions")], []);
            await Merged.Check(jobs);
            Assert.Equal(("waiting_for_owner", MergeCheck.CiRanNothing), await Merged.State(jobs));
            Assert.Empty(Merged.AppMerges(jobs));
        }

        // Any other conclusion, or a status that failed, refuses with its name.
        foreach (var (runs, statuses, name) in new (IReadOnlyList<CheckRun>, IReadOnlyList<CommitStatus>, string)[]
        {
            ([new("e2e", CheckStatus.Completed, CheckConclusion.TimedOut, "github-actions")], [], "e2e"),
            (Merged.GreenRuns, [new("deploy/preview", StatusState.Error, "It broke")], "deploy/preview"),
            (Merged.GreenRuns, [new("coverage", StatusState.Failure, null)], "coverage"),
        })
        {
            await using var jobs = await Jobs.Jobs.Start();
            var built = await Merged.Approved(jobs, green: false);
            Merged.Ci(jobs, (string)built["head_commit"]!, runs, statuses);
            await Merged.Check(jobs);
            Assert.Equal(("waiting_for_owner", MergeCheck.CiFailed(name)), await Merged.State(jobs));
            Assert.Empty(Merged.AppMerges(jobs));
        }
    }
}