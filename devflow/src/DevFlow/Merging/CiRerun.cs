using DevFlow.CodeHost;

namespace DevFlow.Merging;

/// <summary>Why CI that failed on a head is not run again. A closed set.</summary>
public enum NoRerun
{
    /// <summary>Nothing in CI failed: there is nothing to run again.</summary>
    NothingFailed,

    /// <summary>The project's <c>rerun_failed_ci</c> is off.</summary>
    SettingOff,

    /// <summary>The head was run again already: once per head.</summary>
    RunAgainAlready,

    /// <summary>The project's installation has not granted the app <c>actions: write</c>.</summary>
    NotGranted,

    /// <summary>No GitHub Actions workflow run on the head failed: what failed is a status or
    /// another app's check run, which Dev flow does not run again.</summary>
    NoWorkflowFailed,

    /// <summary>Every workflow run that failed is past its first attempt: someone ran it again
    /// already.</summary>
    PastFirstAttempt,
}

/// <summary>What <see cref="CiRerun.Decide"/> answers. A closed set.</summary>
public abstract record RerunDecision
{
    private RerunDecision()
    {
    }

    /// <summary>Run the failed jobs of each of <paramref name="RunIds"/> again, in order.</summary>
    public sealed record Rerun(IReadOnlyList<long> RunIds) : RerunDecision;

    /// <summary>Run nothing again, for <paramref name="Why"/>.</summary>
    public sealed record None(NoRerun Why) : RerunDecision;
}

/// <summary>Whose head a re-run is, recorded with it so a card's page and a feature's page list
/// their own: the card whose merge check ran it again, or the feature whose readiness did. A head
/// alone does not say, since a card's head may be Dev flow's bringing in of its base and a feature's
/// a push by the owner, which no run left.</summary>
public sealed record CiRerunOf
{
    private CiRerunOf(int? card, int? feature)
    {
        CardNumber = card;
        FeatureNumber = feature;
    }

    /// <summary>The card's number, null for a feature's head.</summary>
    public int? CardNumber { get; }

    /// <summary>The feature's number, null for a card's head.</summary>
    public int? FeatureNumber { get; }

    /// <summary>The head of the card with <paramref name="number"/>.</summary>
    public static CiRerunOf Card(int number) => new(number, null);

    /// <summary>The head of the feature with <paramref name="number"/>, its own and none of its
    /// cards'.</summary>
    public static CiRerunOf Feature(int number) => new(null, number);
}

/// <summary>
/// What <see cref="CiRerun.Decide"/> decides on, as its caller read it. Each later fact is read only
/// when the earlier ones leave a re-run possible, and is null when it was not read.
/// </summary>
/// <param name="Failed">The names of the checks and statuses that failed on the head, as
/// <see cref="MergeCheck.FailedChecks"/> reads them, in its order.</param>
/// <param name="SettingOn">The project's <c>rerun_failed_ci</c>.</param>
/// <param name="RunAgainAlready">Whether a <c>ci_reruns</c> row exists for the project and the
/// head.</param>
/// <param name="Granted">Whether the installation has granted the app <c>actions: write</c>; read
/// once the setting is on and the head was not run again.</param>
/// <param name="Runs">The workflow runs on the head, each with its latest attempt; read once Actions
/// is granted.</param>
public sealed record RerunFacts(IReadOnlyList<string> Failed, bool SettingOn, bool RunAgainAlready, bool? Granted = null, IReadOnlyList<WorkflowRun>? Runs = null);

/// <summary>
/// Whether CI that failed on the head of a card's pull request or a feature's is run again, decided
/// by one pure function over what was read, with no database, network or clock in it, as the merge
/// check's is; and the reasons a card or a feature waits with while it is, and after. Its one caller,
/// <see cref="CiReruns"/>, reads, records and posts. See "Failed CI is run again once" in
/// devflow/README.md and "The merge check" in devflow/docs/devflow-architecture.md.
/// </summary>
public static class CiRerun
{
    /// <summary>A workflow run's first attempt, the only one Dev flow runs again.</summary>
    public const int FirstAttempt = 1;

    /// <summary>
    /// The workflow runs to run again, or why none, the first that holds deciding: nothing failed;
    /// the setting off; the head run again already; Actions not granted; no workflow run on the head
    /// concluded <c>failure</c> or <c>timed_out</c>; or every one that did past its first attempt.
    /// Otherwise each that did on its first attempt, by id. A fact needed and not read is a bug in
    /// the caller, and throws.
    /// </summary>
    public static RerunDecision Decide(RerunFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.Failed.Count == 0)
        {
            return new RerunDecision.None(NoRerun.NothingFailed);
        }

        if (!facts.SettingOn)
        {
            return new RerunDecision.None(NoRerun.SettingOff);
        }

        if (facts.RunAgainAlready)
        {
            return new RerunDecision.None(NoRerun.RunAgainAlready);
        }

        if (facts.Granted is not { } granted)
        {
            throw new ArgumentException("whether Actions is granted was not read", nameof(facts));
        }

        if (!granted)
        {
            return new RerunDecision.None(NoRerun.NotGranted);
        }

        if (facts.Runs is not { } runs)
        {
            throw new ArgumentException("the workflow runs were not read", nameof(facts));
        }

        var failed = runs.Where(run => run.Status == CheckStatus.Completed && run.Conclusion is CheckConclusion.Failure or CheckConclusion.TimedOut).ToList();
        if (failed.Count == 0)
        {
            return new RerunDecision.None(NoRerun.NoWorkflowFailed);
        }

        var first = failed.Where(run => run.Attempt == FirstAttempt).Select(run => run.Id).Order().ToList();
        return first.Count == 0 ? new RerunDecision.None(NoRerun.PastFirstAttempt) : new RerunDecision.Rerun(first);
    }

    /// <summary>
    /// Whether the re-run of <paramref name="runIds"/>, the runs a <c>ci_reruns</c> row names, is
    /// over and CI that failed on its head is its own failure, as <paramref name="runs"/>, the head's
    /// workflow runs read after the row was found, show it: a run it names concluded
    /// <c>failure</c> or <c>timed_out</c> on an attempt after the first, or every run it names
    /// completed on one, the re-run passing and what failed being something it did not run. A run
    /// still on its first attempt, or running, is a re-run not seen yet or under way, and a failure
    /// read before it is not its failure.
    /// </summary>
    public static bool RerunFailed(IReadOnlyList<long> runIds, IReadOnlyList<WorkflowRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runIds);
        ArgumentNullException.ThrowIfNull(runs);
        var again = runs.Where(run => runIds.Contains(run.Id) && run.Attempt > FirstAttempt && run.Status == CheckStatus.Completed).ToList();
        return again.Any(run => run.Conclusion is CheckConclusion.Failure or CheckConclusion.TimedOut)
            || (runIds.Count > 0 && runIds.All(id => again.Any(run => run.Id == id)));
    }

    /// <summary>What a card or a feature says while its failed jobs run again: tried again, so CI
    /// is read again on the next minute.</summary>
    public static string Running(IReadOnlyList<string> failed) => $"CI failed on {string.Join(", ", failed)}{RunningAgain}";

    /// <summary>How <see cref="Running"/> ends, which the board reads as waiting for CI.</summary>
    public const string RunningAgain = "; Dev flow is running its failed jobs again";

    /// <summary>What it says when CI failed again on the head after its re-run: the owner's.</summary>
    public static string FailedAgain(string name) => $"CI failed: {name}, again after Dev flow ran its failed jobs again";

    /// <summary>What it says when GitHub refused a re-run or did not answer it: the owner's.</summary>
    public static string NotRun(string name) => $"CI failed: {name}; Dev flow could not run it again";

    /// <summary>What it says when whether the app may run CI again, or the head's workflow runs,
    /// could not be read: tried again, as a read that failed is everywhere in the merge check, so
    /// the head keeps its re-run.</summary>
    public static readonly string Unread = MergeCheck.CouldNotRead("whether its failed CI can be run again");
}