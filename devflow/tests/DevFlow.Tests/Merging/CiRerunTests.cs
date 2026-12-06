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
}