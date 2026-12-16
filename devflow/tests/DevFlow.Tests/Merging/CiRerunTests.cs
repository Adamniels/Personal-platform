using DevFlow.CodeHost;
using DevFlow.Merging;

namespace DevFlow.Tests.Merging;

/// <summary>
/// <see cref="CiRerun.Decide"/>, pure: which of a head's workflow runs are run again, and why none
/// when none is. See "Failed CI is run again once" in devflow/README.md.
/// </summary>
public sealed class CiRerunTests
{
    private static WorkflowRun Run(long id, CheckConclusion? conclusion, int attempt = 1, CheckStatus status = CheckStatus.Completed) =>
        new(id, "CI", status, conclusion, attempt);

    /// <summary>Everything holds: the setting on, Actions granted, no re-run recorded, and a
    /// workflow run failed on its first attempt.</summary>
    private static readonly RerunFacts Good = new(["ci-ok"], SettingOn: true, RunAgainAlready: false, Granted: true, Runs: [Run(7, CheckConclusion.Failure)]);

    /// <summary>Each case by its name, with what it decides.</summary>
    private static readonly Dictionary<string, (RerunFacts Facts, RerunDecision Expected)> Table = new()
    {
        ["one failed"] = (Good, new RerunDecision.Rerun([7])),
        ["timed out"] = (Good with { Runs = [Run(7, CheckConclusion.TimedOut)] }, new RerunDecision.Rerun([7])),
        ["only the failed, on attempt 1, by id"] = (
            Good with
            {
                Runs =
                [
                    Run(30, CheckConclusion.Failure), Run(10, CheckConclusion.Success), Run(20, CheckConclusion.TimedOut),
                    Run(40, CheckConclusion.Failure, attempt: 2), Run(50, null, status: CheckStatus.InProgress), Run(60, CheckConclusion.Cancelled),
                ],
            },
            new RerunDecision.Rerun([20, 30])),
        ["nothing failed"] = (Good with { Failed = [] }, new RerunDecision.None(NoRerun.NothingFailed)),
        ["setting off"] = (Good with { SettingOn = false, Granted = null, Runs = null }, new RerunDecision.None(NoRerun.SettingOff)),
        ["setting off, granted read"] = (Good with { SettingOn = false }, new RerunDecision.None(NoRerun.SettingOff)),
        ["not granted"] = (Good with { Granted = false, Runs = null }, new RerunDecision.None(NoRerun.NotGranted)),
        ["run again already"] = (Good with { RunAgainAlready = true, Granted = null, Runs = null }, new RerunDecision.None(NoRerun.RunAgainAlready)),
        ["no workflow run at all, a status failed"] = (Good with { Failed = ["deploy/preview"], Runs = [] }, new RerunDecision.None(NoRerun.NoWorkflowFailed)),
        ["another app's check run failed, CI passed"] = (Good with { Failed = ["codecov"], Runs = [Run(7, CheckConclusion.Success)] }, new RerunDecision.None(NoRerun.NoWorkflowFailed)),
        ["cancelled is not failed"] = (Good with { Runs = [Run(7, CheckConclusion.Cancelled)] }, new RerunDecision.None(NoRerun.NoWorkflowFailed)),
        ["a run going again is not failed"] = (Good with { Runs = [Run(7, null, attempt: 2, status: CheckStatus.InProgress)] }, new RerunDecision.None(NoRerun.NoWorkflowFailed)),
        ["past its first attempt"] = (Good with { Runs = [Run(7, CheckConclusion.Failure, attempt: 2)] }, new RerunDecision.None(NoRerun.PastFirstAttempt)),
        ["every one past it"] = (Good with { Runs = [Run(7, CheckConclusion.Failure, attempt: 2), Run(8, CheckConclusion.TimedOut, attempt: 3)] }, new RerunDecision.None(NoRerun.PastFirstAttempt)),
    };

    public static TheoryData<string> Cases() => [.. Table.Keys];

    [Theory]
    [MemberData(nameof(Cases))]
    public void TheRerunDecision(string name)
    {
        var (facts, expected) = Table[name];
        var decided = CiRerun.Decide(facts);
        if (expected is RerunDecision.Rerun { RunIds: var ids })
        {
            Assert.Equal(ids, Assert.IsType<RerunDecision.Rerun>(decided).RunIds);
        }
        else
        {
            Assert.Equal(expected, decided);
        }
    }

    /// <summary>A fact needed and not read is the caller's bug, never a decision.</summary>
    [Fact]
    public void AFactNeededAndNotReadThrows()
    {
        Assert.Throws<ArgumentException>(() => CiRerun.Decide(Good with { Granted = null }));
        Assert.Throws<ArgumentException>(() => CiRerun.Decide(Good with { Runs = null }));
    }

    /// <summary>The failed checks are read as the merge check reads them: check runs failed, then
    /// statuses failed or errored, by name.</summary>
    [Fact]
    public void TheFailedChecksAreTheMergeChecks()
    {
        IReadOnlyList<CheckRun> runs =
        [
            new("lint", CheckStatus.Completed, CheckConclusion.Failure, "github-actions"),
            new("ci-ok", CheckStatus.Completed, CheckConclusion.TimedOut, "github-actions"),
            new("test", CheckStatus.Completed, CheckConclusion.Success, "github-actions"),
            new("e2e", CheckStatus.InProgress, null, "github-actions"),
            new("skipped", CheckStatus.Completed, CheckConclusion.Skipped, "github-actions"),
        ];
        IReadOnlyList<CommitStatus> statuses = [new("deploy/preview", StatusState.Error, null), new("coverage", StatusState.Success, null)];

        Assert.Equal(["ci-ok", "deploy/preview", "lint"], MergeCheck.FailedChecks(runs, statuses));
        Assert.Equal(
            MergeCheck.CiFailed("ci-ok"),
            MergeCheck.Ci(new CodeHostResult<IReadOnlyList<CheckRun>>.Found(runs), new CodeHostResult<IReadOnlyList<CommitStatus>>.Found(statuses), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)!.Reason);
    }

    /// <summary>Each case of whether a re-run of runs 7 and 8 is over and CI that failed on its head
    /// its own failure, by its name, with the head's workflow runs read after its row was
    /// found.</summary>
    private static readonly Dictionary<string, (IReadOnlyList<WorkflowRun> Runs, bool Expected)> Ended = new()
    {
        ["one failed again"] = ([Run(7, CheckConclusion.Failure, attempt: 2), Run(8, null, attempt: 2, status: CheckStatus.InProgress)], true),
        ["one timed out again"] = ([Run(7, CheckConclusion.TimedOut, attempt: 3), Run(8, CheckConclusion.Failure)], true),
        ["both passed, something else failed"] = ([Run(7, CheckConclusion.Success, attempt: 2), Run(8, CheckConclusion.Success, attempt: 2)], true),
        ["both running again"] = ([Run(7, null, attempt: 2, status: CheckStatus.InProgress), Run(8, null, attempt: 2, status: CheckStatus.Queued)], false),
        ["one passed, one running"] = ([Run(7, CheckConclusion.Success, attempt: 2), Run(8, null, attempt: 2, status: CheckStatus.InProgress)], false),
        ["the failure from before the re-run"] = ([Run(7, CheckConclusion.Failure), Run(8, CheckConclusion.Failure)], false),
        ["one passed, one not seen again yet"] = ([Run(7, CheckConclusion.Success, attempt: 2), Run(8, CheckConclusion.Failure)], false),
        ["a run it did not name failed again"] = ([Run(9, CheckConclusion.Failure, attempt: 2), Run(7, null, attempt: 2, status: CheckStatus.InProgress)], false),
        ["one it named is gone"] = ([Run(7, CheckConclusion.Success, attempt: 2)], false),
        ["no runs"] = ([], false),
    };

    public static TheoryData<string> EndedCases() => [.. Ended.Keys];

    [Theory]
    [MemberData(nameof(EndedCases))]
    public void WhetherTheRerunFailed(string name)
    {
        var (runs, expected) = Ended[name];
        Assert.Equal(expected, CiRerun.RerunFailed([7, 8], runs));
    }
}