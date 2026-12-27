using System.Globalization;
using System.Text.Json;

using Dapper;

using DevFlow.Fixing;
using DevFlow.Merging;
using DevFlow.Projects;
using DevFlow.Protocol;
using DevFlow.PullRequests;
using DevFlow.Reviews;
using DevFlow.Stops;

using Npgsql;

using PlatformData;

namespace DevFlow.Jobs;

/// <summary>A result a worker sent, its rules checked: what <see cref="RunStore.Record"/> stores
/// and judges.</summary>
/// <param name="Succeeded">Whether the agent answered a report.</param>
/// <param name="Report">The report as it came, on a success.</param>
/// <param name="FailureReason">Why the run failed, on a failure.</param>
/// <param name="FailureInCard">Whether that lies in the card, on a failure.</param>
/// <param name="CheckExitCode">The check's exit code, null when it did not run.</param>
/// <param name="CheckOutput">The last lines of its output, null when it did not run.</param>
/// <param name="PermissionDenials">The actions the agent was refused, an array as Claude Code
/// listed them, null when the worker sent none.</param>
/// <param name="Screenshots">A build's pictures, their names and the worker's note, null when none
/// were tried.</param>
/// <param name="TimedOut">Whether the run reached its time limit, a failure in the card that stops
/// it at once.</param>
/// <param name="ResetsAt">When Claude's usage limit resets, on a failure outside the card whose
/// answer said so.</param>
/// <param name="RemergeDiff">A conflict's remerge diff of the merge commit it pushed, null for any
/// other run.</param>
/// <param name="Pictures">A check's pictures of the project's address, null for any other run and
/// when none were taken.</param>
/// <param name="Stopped">Whether the owner stopped the run, which is judged by nothing it holds:
/// it is <see cref="RunStore.StoppedByOwner"/>.</param>
/// <param name="CheckFailures">The lines of the check's whole output that show what failed, for a
/// check that failed, empty when none were recognised; null when it passed or did not run, and from
/// a worker that sends none. See <see cref="Protocol.CheckFailures"/>.</param>
public sealed record RunResult(
    bool Succeeded,
    JsonElement? Report,
    string? FailureReason,
    bool FailureInCard,
    int? CheckExitCode,
    string? CheckOutput,
    string Branch,
    string? HeadCommit,
    string? AuthMethod,
    JsonElement Usage,
    long DurationMs,
    string Stderr,
    JsonElement? PermissionDenials = null,
    ResultScreenshots? Screenshots = null,
    bool TimedOut = false,
    DateTimeOffset? ResetsAt = null,
    string? RemergeDiff = null,
    IReadOnlyList<ResultPicture>? Pictures = null,
    bool Stopped = false,
    string? CheckFailures = null);

/// <summary>How a run ended and what it does to its card: the run's <c>result</c>, the reason,
/// the state the card moves to, and what the card says there when that is not the run's reason or
/// the state's own line. For a feature's run, the state its feature moves to.</summary>
/// <param name="Retry">Whether it is a failure in the card that, alone, runs the card again: the
/// card moves to <see cref="CardState"/> only when it is the second in a row with no new commit, see
/// <see cref="RunStore.Record"/>. A time limit and a report that stopped are not: either stops the
/// card at once.</param>
public sealed record RunEnding(string Result, string? Reason, string CardState, string? CardReason = null, bool Retry = false);

/// <summary>What asking a run to stop comes to.</summary>
public enum StopAsked
{
    /// <summary>The run is under way and marked to stop, now or before.</summary>
    Marked,

    /// <summary>The run has already ended.</summary>
    Ended,

    /// <summary>The caller has no such run in the project.</summary>
    NoSuchRun,
}

/// <summary>What recording a result comes to.</summary>
public enum Recorded
{
    /// <summary>Stored, and the card moved on.</summary>
    Stored,

    /// <summary>The worker holds no such run under way.</summary>
    NotHeld,

    /// <summary>The result names another branch than its job's.</summary>
    WrongBranch,

    /// <summary>A review's result names another commit than the one it was handed.</summary>
    WrongCommit,

    /// <summary>Whether the card's change touches <c>.devflow/</c> could not be read from the code
    /// host, so nothing was stored and the worker sends the result again.</summary>
    Unread,
}

/// <summary>
/// Runs after they were handed out, through the door as the project's user: the worker saying the
/// check has begun, its result stored as it came and judged, and a run that never returns found
/// lost. Only the worker holding a run under way is heard; a finished run is not reported on
/// again. The report guides and decides nothing; the check's exit code and where a failure lies
/// do. See "Jobs" in devflow/README.md and "Handing out work" in
/// devflow/docs/devflow-architecture.md.
/// </summary>
public static partial class RunStore
{
    /// <summary>What a card that built and passed its check says, until its pull request is
    /// opened.</summary>
    public const string Built = "Built, and its check passed; its pull request opens next";

    /// <summary>A run's result when the owner stopped it, which is never a failure:
    /// <c>stopped</c> already means the agent's report said it stopped.</summary>
    public const string StoppedByOwner = "stopped_by_owner";

    /// <summary>Why a run the owner stopped ended, and what its card or feature says.</summary>
    public const string StoppedByYou = "Stopped by you";

    /// <summary>Why a lost run ended.</summary>
    public const string LostReason = "Its worker sent nothing for 2 minutes";

    /// <summary>The most lines of a check's output or of stderr kept, the last ones.</summary>
    public const int MostLines = 200;

    /// <summary>The most characters of either kept, the last ones, so 200 very long lines are not
    /// stored whole.</summary>
    public const int MostCharacters = 64 * 1024;

    /// <summary>The longest a reason from a worker is kept, so a card's line stays a line.</summary>
    public const int MostReason = 1000;

    /// <summary>How long a run under way may go without its worker posting to its log, or since its
    /// start when it has posted nothing, before it is lost. The worker posts every 15 seconds at
    /// least, so this is eight posts missed.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How a review's result ends its run, in this order: a failure outside the card puts the card
    /// back in <c>reviewing</c>, to be reviewed again; a failure in the card, or a verdict that does
    /// not match its form, which is a failure in the run and never a verdict, stops it with why;
    /// anything else succeeded. Then <c>changes</c> moves the card to <c>fixing</c> for its next
    /// round, or, with <paramref name="roundsUsed"/> already <paramref name="mostRounds"/>, the
    /// project's <c>fix_rounds_card</c> as it is when the verdict is judged, stops it
    /// with <see cref="FixRounds.UsedUp"/>; and <c>approve</c> has it wait for the owner, due for
    /// the merge check, which merges it or says why not.
    /// </summary>
    public static RunEnding JudgeReview(RunResult result, int roundsUsed, int mostRounds)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded)
        {
            var why = Cut(result.FailureReason ?? "");
            return result.FailureInCard
                ? new RunEnding("failed_in_card", Cut($"The review failed: {why}"), "stopped", Retry: !result.TimedOut)
                : new RunEnding("failed_outside_card", why, "reviewing");
        }

        if (!ReviewVerdict.TryRead(result.Report ?? default, out var verdict, out var error))
        {
            return new RunEnding("report_invalid", Cut($"The verdict did not match its form: {error}"), "stopped", Retry: true);
        }

        return verdict.Verdict != ReviewVerdictKind.Changes ? new RunEnding("succeeded", null, "waiting_for_owner")
            : roundsUsed >= mostRounds ? new RunEnding("succeeded", null, "stopped", FixRounds.UsedUp)
            : new RunEnding("succeeded", null, "fixing", FixRounds.Asked(roundsUsed + 1, mostRounds));
    }

    /// <summary>
    /// How a fix's result ends its run, in this order: a failure outside the card puts the card back
    /// in <c>fixing</c>, to be fixed again in the same round; a failure in the card, a report that
    /// does not match its form or that stopped, a branch with no commit named, which is
    /// <see cref="NothingPushed"/>, and a check that did not run or failed each stop it with why;
    /// anything else succeeded, and the card goes back to <c>reviewing</c>, for a fresh review of its
    /// head, whether or not the fix moved it from the commit it was handed: a fix that argued every
    /// finding, or found the work already on its branch, did its job. A report whose replies do not
    /// answer <paramref name="handed"/>, the labels the fix was handed, does not match its form, see
    /// <see cref="RepliesCheck"/>. A fix of a round failed CI started, <paramref name="ciFailed"/>
    /// the CI wait it answers, that names <paramref name="fromCommit"/>, the commit it was handed,
    /// moved nothing: the review already approves that commit, so it is not reviewed again, and the
    /// card waits for the owner with <see cref="FixRounds.CiUnchanged"/>, its replies saying why the
    /// failure is not the card's; it merges only once CI has passed there, see
    /// <see cref="Fixing.CiFixes"/>.
    /// </summary>
    public static RunEnding JudgeFix(RunResult result, FindingLabels handed, string? ciFailed = null, string? fromCommit = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded)
        {
            var why = Cut(result.FailureReason ?? "");
            return result.FailureInCard
                ? new RunEnding("failed_in_card", Cut($"The fix failed: {why}"), "stopped", Retry: !result.TimedOut)
                : new RunEnding("failed_outside_card", why, "fixing");
        }

        var built = Judge(result, handed);
        if (built.Result is "report_invalid" or "stopped")
        {
            return built;
        }

        // A worker names the branch's commit after every push, moved or not; none means nothing was
        // pushed, so there is no head to review.
        if (result.HeadCommit is null)
        {
            return new RunEnding("failed_in_card", NothingPushed, "stopped", Retry: true);
        }

        if (built.Result == "succeeded" && ciFailed is not null && string.Equals(result.HeadCommit, fromCommit, StringComparison.Ordinal))
        {
            return new RunEnding("succeeded", null, "waiting_for_owner", FixRounds.CiUnchanged(ciFailed));
        }

        return built.Result == "succeeded" ? new RunEnding("succeeded", null, "reviewing") : built;
    }

    /// <summary>
    /// How a recheck's result ends its run, in this order: a failure, which lies outside the card
    /// whatever the worker said, since a check cannot fail in what it does not change, or a check that
    /// did not run, leaves the card waiting for the owner as it was, to be handed out again; a check
    /// that passed has the card wait for the owner, due for the merge check, its merge commit now the
    /// head a worker checked; and one that failed is a check failure of the card, handled as a
    /// review's changes are: the card's next fix round, with the check's output in its brief, or, with
    /// <paramref name="roundsUsed"/> already <paramref name="mostRounds"/>, the project's
    /// <c>fix_rounds_card</c> as it is when the result is judged, stopped with
    /// <see cref="FixRounds.UsedUp"/>.
    /// </summary>
    public static RunEnding JudgeRecheck(RunResult result, int roundsUsed, int mostRounds)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded || result.CheckExitCode is not { } exit)
        {
            return new RunEnding("failed_outside_card", Cut(result.FailureReason ?? "The check did not run"), "waiting_for_owner");
        }

        return exit == 0 ? new RunEnding("succeeded", null, "waiting_for_owner", MergeCheck.Checking)
            : roundsUsed >= mostRounds ? new RunEnding("check_failed", RecheckFailed(exit), "stopped", FixRounds.UsedUp)
            : new RunEnding("check_failed", RecheckFailed(exit), "fixing", FixRounds.CheckFailed(roundsUsed + 1, mostRounds));
    }

    /// <summary>Why a recheck that ran failed: the check's exit code on the merge commit.</summary>
    public static string RecheckFailed(int exit) =>
        string.Create(CultureInfo.InvariantCulture, $"The check failed with exit code {exit} once its base was brought in");

    /// <summary>Why a fix that answered a success failed all the same: it named no commit on its
    /// branch, so nothing was pushed.</summary>
    public const string NothingPushed = "Nothing was pushed to the branch";

    /// <summary>
    /// How a conflict's result ends its run, in this order: a failure outside the job leaves its
    /// feature <c>resolving</c>, to be handed out again, counting nothing; a failure in the job, a
    /// report that does not match its form or that stopped, a check that did not run or failed, as
    /// <see cref="Judge"/> words each, and a success that names no commit or the one it was handed,
    /// <see cref="NoMerge"/>, leave the feature <c>waiting_for_owner</c>, since a conflict has no
    /// rounds; anything else succeeded, and the feature goes on <c>bringing_in</c>, its default
    /// branch brought in, as after a clean merge.
    /// </summary>
    public static RunEnding JudgeConflict(RunResult result, string fromCommit)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded)
        {
            var why = Cut(result.FailureReason ?? "");
            return result.FailureInCard
                ? new RunEnding("failed_in_card", Cut($"The run failed: {why}"), "waiting_for_owner")
                : new RunEnding("failed_outside_card", why, "resolving");
        }

        var built = Judge(result);
        if (built.Result != "succeeded")
        {
            return built with { CardState = "waiting_for_owner", CardReason = null, Retry = false };
        }

        return result.HeadCommit is null || string.Equals(result.HeadCommit, fromCommit, StringComparison.Ordinal)
            ? new RunEnding("failed_in_card", NoMerge, "waiting_for_owner")
            : new RunEnding("succeeded", null, "bringing_in");
    }

    /// <summary>Why a conflict that answered a success failed all the same: its branch is where it
    /// was handed.</summary>
    public const string NoMerge = "No merge commit was pushed";

    /// <summary>
    /// How a whole feature's review ends its run, in this order: a failure outside the job leaves the
    /// feature <c>reviewing</c>, to be reviewed again, counting nothing; a failure in the job, or a
    /// verdict that does not match its form, which is a failure in the run and never a verdict,
    /// leaves it <c>waiting_for_owner</c> with why, since the owner reviews a feature anyway and the
    /// same commit is not reviewed again; anything else succeeded, and the feature stays
    /// <c>reviewing</c> until the minute reads whether it is ready.
    /// </summary>
    public static RunEnding JudgeFeatureReview(RunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded)
        {
            var why = Cut(result.FailureReason ?? "");
            return result.FailureInCard
                ? new RunEnding("failed_in_card", Cut($"The run failed: {why}"), "waiting_for_owner")
                : new RunEnding("failed_outside_card", why, "reviewing");
        }

        return ReviewVerdict.TryRead(result.Report ?? default, out _, out var error)
            ? new RunEnding("succeeded", null, "reviewing")
            : new RunEnding("report_invalid", Cut($"The verdict did not match its form: {error}"), "waiting_for_owner");
    }

    /// <summary>
    /// How a whole feature's fix ends its run, in this order: a failure outside the job leaves the
    /// feature <c>fixing</c>, to be fixed again in the same round, counting nothing; a failure in the
    /// job, a report that does not match its form, a check that did not run or failed, which the
    /// worker pushes nothing for, and a success that names no commit, <see cref="NothingPushed"/>,
    /// each run it again once and leave it <c>waiting_for_owner</c> as the second in a row from the
    /// same commit, see <see cref="RunEnding.Retry"/>; a time limit and a report that stopped leave it
    /// waiting at once; anything else succeeded, and the feature goes back to <c>reviewing</c>, for a
    /// fresh review of its head, whether or not the fix moved it. A feature is never stopped by its
    /// fix: the owner reviews it anyway. A report whose replies do not answer
    /// <paramref name="handed"/>, the labels the fix was handed, does not match its form, see
    /// <see cref="RepliesCheck"/>. A fix of a round failed CI started, <paramref name="ciFailed"/>
    /// the CI wait it answers, that names <paramref name="fromCommit"/>, the commit it was handed,
    /// moved nothing: the review already approves that commit, so it is not reviewed again, and the
    /// feature waits for the owner with <see cref="FixRounds.CiUnchanged"/>, its replies saying why
    /// the failure is not the feature's; it is ready only once CI has passed there, as a card's fix
    /// of failed CI is judged by <see cref="JudgeFix"/>.
    /// </summary>
    public static RunEnding JudgeFeatureFix(RunResult result, FindingLabels handed, string? ciFailed = null, string? fromCommit = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded)
        {
            var why = Cut(result.FailureReason ?? "");
            return result.FailureInCard
                ? new RunEnding("failed_in_card", Cut($"The fix failed: {why}"), "waiting_for_owner", Retry: !result.TimedOut)
                : new RunEnding("failed_outside_card", why, "fixing");
        }

        var built = Judge(result, handed);
        if (built.Result != "succeeded")
        {
            // A check that failed is judged before the commit, since the worker pushes nothing then.
            return built with { CardState = "waiting_for_owner", CardReason = null, Retry = built.Result != "stopped" };
        }

        return result.HeadCommit is null
            ? new RunEnding("failed_in_card", NothingPushed, "waiting_for_owner", Retry: true)
            : ciFailed is not null && string.Equals(result.HeadCommit, fromCommit, StringComparison.Ordinal)
            ? new RunEnding("succeeded", null, "waiting_for_owner", FixRounds.CiUnchanged(ciFailed))
            : new RunEnding("succeeded", null, "reviewing");
    }

    /// <summary>
    /// How a reading's result ends its run, in this order: a failure outside the cards puts the
    /// reading back, each card it read <c>queued</c> to be read again, counting nothing; a failure in
    /// the cards, or a reading that does not match its form or names other cards than
    /// <paramref name="cards"/>, the ones it was handed, stops them with why, all but a time limit
    /// only as the second in a row, see <see cref="RunEnding.Retry"/>; anything else succeeded, and
    /// each card moves on by what the reading answered for it, see
    /// <see cref="Readings.ReadingStore.Read"/>.
    /// </summary>
    public static RunEnding JudgeRead(RunResult result, IReadOnlyCollection<int> cards)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(cards);
        if (!result.Succeeded)
        {
            var why = Cut(result.FailureReason ?? "");
            return result.FailureInCard
                ? new RunEnding("failed_in_card", Cut($"The reading failed: {why}"), "stopped", Retry: !result.TimedOut)
                : new RunEnding("failed_outside_card", why, "queued");
        }

        return Protocol.Reading.TryRead(result.Report ?? default, cards, out _, out var error)
            ? new RunEnding("succeeded", null, "queued")
            : new RunEnding("report_invalid", Cut($"The reading did not match its form: {error}"), "stopped", Retry: true);
    }

    /// <summary>
    /// How a build's result ends its run, in this order: a failure outside the card puts the card back in
    /// <c>queued</c>, counting nothing against it; a failure in the card, a report that does not
    /// match its form, a report that stopped, a check that did not run or failed, each stop it with
    /// why, all but a time limit and a report that stopped only as the second in a row, see
    /// <see cref="RunEnding.Retry"/>; anything else succeeded, and the card waits, checked, for its pull request.
    /// For a fix, given <paramref name="handed"/>, the labels it was handed, a report that did not
    /// stop and whose replies do not answer them, by <see cref="RepliesCheck"/>, does not match its
    /// form either; a report that stopped is not held to its replies, since it says why it could not
    /// go on.
    /// </summary>
    public static RunEnding Judge(RunResult result, FindingLabels? handed = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded)
        {
            var why = Cut(result.FailureReason ?? "");
            return result.FailureInCard
                ? new RunEnding("failed_in_card", $"The run failed: {why}", "stopped", Retry: !result.TimedOut)
                : new RunEnding("failed_outside_card", why, "queued");
        }

        if (!Report.TryRead(result.Report ?? default, out var report, out var error))
        {
            return new RunEnding("report_invalid", Cut($"The report did not match its form: {error}"), "stopped", Retry: true);
        }

        if (report.Outcome == ReportOutcome.Stopped)
        {
            return new RunEnding("stopped", Cut($"The agent stopped: {report.StoppedReason.Trim()}"), "stopped");
        }

        if (handed is not null && RepliesCheck.Problem(report.Replies, handed) is { } unanswered)
        {
            return new RunEnding("report_invalid", Cut($"The report did not match its form: {unanswered}"), "stopped", Retry: true);
        }

        return result.CheckExitCode switch
        {
            null => new RunEnding("check_failed", "The check did not run", "stopped", Retry: true),
            0 => new RunEnding("succeeded", null, "checking"),
            var code => new RunEnding("check_failed", string.Create(CultureInfo.InvariantCulture, $"The check failed with exit code {code}"), "stopped", Retry: true),
        };
    }

    /// <summary>The last <see cref="MostLines"/> lines of <paramref name="text"/>, and of those at
    /// most the last <see cref="MostCharacters"/> characters, one fewer where the cut would split a
    /// surrogate pair.</summary>
    public static string Tail(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Split('\n');
        var kept = lines.Length > MostLines ? string.Join('\n', lines[^MostLines..]) : text;
        if (kept.Length <= MostCharacters)
        {
            return kept;
        }

        var start = kept.Length - MostCharacters;
        return kept[(char.IsLowSurrogate(kept[start]) && char.IsHighSurrogate(kept[start - 1]) ? start + 1 : start)..];
    }

    /// <summary>The kind of the run the worker holds under way, or null when it holds no such
    /// run.</summary>
    public static async Task<string?> KindOf(UserDb database, Guid userId, Guid projectId, Guid runId, Guid workerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "SELECT kind FROM runs WHERE id = @runId AND project_id = @projectId AND worker_id = @workerId AND finished_at IS NULL",
            new { runId, projectId, workerId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
    }

    /// <summary>
    /// Marks the project's run <paramref name="runId"/> to stop, as the owner asked: while it is
    /// under way, its <c>stop_requested_at</c> is set to <paramref name="now"/>, or kept when it was
    /// set before, so asking twice changes nothing; its worker's next post to the run's log is
    /// answered stop. Read through the door as <paramref name="userId"/>, so another user's run is
    /// none.
    /// </summary>
    public static async Task<StopAsked> RequestStop(UserDb database, Guid userId, Guid projectId, Guid runId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction(userId, async transaction =>
        {
            var underWay = await transaction.Connection!.QuerySingleOrDefaultAsync<bool?>(new CommandDefinition(
                "SELECT finished_at IS NULL FROM runs WHERE id = @runId AND project_id = @projectId FOR UPDATE",
                new { runId, projectId },
                transaction,
                cancellationToken: cancellationToken));
            if (underWay is not { } running)
            {
                return StopAsked.NoSuchRun;
            }

            if (!running)
            {
                return StopAsked.Ended;
            }

            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE runs SET stop_requested_at = coalesce(stop_requested_at, @now) WHERE id = @runId",
                new { runId, now },
                transaction,
                cancellationToken: cancellationToken));
            return StopAsked.Marked;
        }, cancellationToken);
    }

    /// <summary>Marks the run's check begun and its card <c>checking</c>, a feature's run moving no
    /// card, when the worker holds it under way. False otherwise.</summary>
    public static async Task<bool> Checking(UserDb database, Guid userId, Guid projectId, Guid runId, Guid workerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction(userId, async transaction =>
        {
            var held = await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid Id, int? Card)?>(new CommandDefinition(
                """
                UPDATE runs SET checking_at = coalesce(checking_at, @now)
                WHERE id = @runId AND project_id = @projectId AND worker_id = @workerId AND finished_at IS NULL
                RETURNING id, card_number
                """,
                new { runId, projectId, workerId, now },
                transaction,
                cancellationToken: cancellationToken));
            if (held is not { } run)
            {
                return false;
            }

            // A feature's run has no card to move.
            if (run.Card is not { } number)
            {
                return true;
            }

            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE cards SET state = 'checking', changed_at = @now WHERE project_id = @projectId AND number = @number AND state = 'building'",
                new { projectId, number, now },
                transaction,
                cancellationToken: cancellationToken));
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Stores <paramref name="result"/> on the run, as it came but made <see cref="Storable"/>,
    /// with the figures the usage page reads, judges it by <see cref="Judge"/> for a build,
    /// <see cref="JudgeReview"/> for a review or <see cref="JudgeFix"/> for a fix and moves the card,
    /// with the round a review's changes starts, or by <see cref="JudgeConflict"/> for a conflict,
    /// <see cref="JudgeFeatureReview"/> for a whole feature's review or <see cref="JudgeFeatureFix"/>
    /// for a whole feature's fix, which move its feature, in one transaction; only when the
    /// worker holds the run under way, the result names the job's branch, and for a review the
    /// commit it was handed, or none on a failure. A run on a feature's branch itself records the
    /// commit it names in <c>pushes_made</c>, and the pushes the watch awaited are judged, see
    /// <see cref="Watching.BranchWatch.JudgeAwaited"/>.
    /// </summary>
    public static async Task<Recorded> Record(UserDb database, Guid userId, Guid projectId, Guid runId, Guid workerId, RunResult result, DateTimeOffset now, CancellationToken cancellationToken, Trials.RecipeChange recipe = Trials.RecipeChange.Unchanged)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(result);
        // Judged on what is stored, so a report is read with the same text the owner reads.
        result = Storable.Result(result);
        return await database.InUserTransaction(userId, async transaction =>
        {
            // The project's row first, as the watch and Dev flow's own merges take it, before the
            // run's and its card's, so a run ending on a feature's branch judges what was pushed
            // there in the order every other writer locks in.
            if (!await Watching.BranchWatch.Lock(transaction, projectId, cancellationToken)
                || await RunSettings.Read(transaction, projectId, cancellationToken) is not { } settings)
            {
                return Recorded.NotHeld;
            }

            var run = await transaction.Connection!.QuerySingleOrDefaultAsync<HeldRun>(new CommandDefinition(
                """
                SELECT card_number AS CardNumber, feature_number AS FeatureNumber, branch AS Branch, base AS Base, kind AS Kind,
                       head_commit AS HeadCommit, from_commit AS FromCommit, default_commit AS DefaultCommit, fix_round AS FixRound,
                       coalesce((SELECT c.fix_rounds FROM cards c WHERE c.project_id = runs.project_id AND c.number = runs.card_number),
                                (SELECT s.fix_rounds FROM setups s WHERE s.project_id = runs.project_id AND s.number = runs.setup_number), 0) AS RoundsUsed,
                       recipe_version AS RecipeVersion, setup_number AS SetupNumber, credential AS Credential,
                       fix_review_id AS FixReviewId, owner_comments::text AS OwnerComments, fix_recheck_id AS FixRecheckId,
                       fix_ci_failure_id AS FixCiFailureId,
                       coalesce((SELECT c.fix_ci_wait FROM cards c WHERE c.project_id = runs.project_id AND c.number = runs.card_number),
                                (SELECT f.fix_ci_wait FROM features f WHERE f.project_id = runs.project_id AND f.number = runs.feature_number)) AS CiWait
                FROM runs
                WHERE id = @runId AND project_id = @projectId AND worker_id = @workerId AND finished_at IS NULL
                FOR UPDATE OF runs
                """,
                new { runId, projectId, workerId },
                transaction,
                cancellationToken: cancellationToken));
            if (run is null)
            {
                return Recorded.NotHeld;
            }

            if (!string.Equals(run.Branch, result.Branch, StringComparison.Ordinal))
            {
                return Recorded.WrongBranch;
            }

            // A copy's run ends its copy, if it is still open, and nothing else: no card, no usage, no
            // fix round and no wait for its project.
            if (run.Kind == Job.Try)
            {
                await Copies.CopyStore.RunEnded(transaction, projectId, runId, result.Stopped, result.FailureReason, result.DurationMs, now, cancellationToken);
                return Recorded.Stored;
            }

            var review = run.Kind is Job.Review or Job.FeatureReview or Setup.SetupRunStore.ReviewKind;
            var read = run.Kind == Job.Read;
            var check = run.Kind == Job.RecipeCheck;
            // A trial's check runs as a check does, and ends its trial rather than recording a version.
            var trial = run.Kind == Trials.TrialStore.RunKind;
            // A recheck is a check of a card's merge commit: it runs no agent and pushes nothing.
            var recheck = run.Kind == Job.Recheck;
            // The cards a reading was handed, which its reading must name each exactly once.
            var readCards = read ? await Readings.ReadingStore.CardsOf(transaction, runId, cancellationToken) : [];
            // A review, of a card or of a whole feature, is for the commit it was handed, which the
            // worker checked out: a success names that commit, and a failure that one or none.
            if (review && (result.Succeeded || result.HeadCommit is not null)
                && !string.Equals(run.HeadCommit, result.HeadCommit, StringComparison.Ordinal))
            {
                return Recorded.WrongCommit;
            }

            // What a fix, of a card, a feature or a setup, was handed, as the run recorded it, which its
            // replies must answer; a setup's first run, from no commit, is no fix.
            var handed = run.Kind is Job.Fix or Job.FeatureFix || (run.Kind == Setup.SetupRunStore.SetupKind && run.FromCommit is not null)
                ? await RepliesCheck.Handed(transaction, projectId, run.Kind, run.FixReviewId, run.OwnerComments, run.FixCiFailureId, cancellationToken)
                : null;
            // A stop is judged by nothing the run holds: the owner ended it.
            var ending = result.Stopped ? new RunEnding(StoppedByOwner, StoppedByYou, "stopped") : run.Kind switch
            {
                // The rounds as the project has them now, so a change takes effect at this verdict.
                Job.Review => JudgeReview(result, run.RoundsUsed, settings.FixRoundsCard),
                Job.Fix => JudgeFix(result, handed!, run.FixCiFailureId is null ? null : run.CiWait ?? Merging.MergeCheck.CiFailed("its checks"), run.FromCommit),
                Job.Conflict => JudgeConflict(result, run.FromCommit!),
                Job.FeatureReview => JudgeFeatureReview(result),
                Job.FeatureFix => JudgeFeatureFix(result, handed!, run.FixCiFailureId is null ? null : run.CiWait ?? Merging.MergeCheck.CiFailed("its checks"), run.FromCommit),
                Job.Read => JudgeRead(result, readCards),
                Job.RecipeCheck or Trials.TrialStore.RunKind => Setup.SetupStore.Judge(result),
                // The rounds as the project has them now, as a card's review reads them.
                Job.Recheck => JudgeRecheck(result, run.RoundsUsed, settings.FixRoundsCard),
                // The rounds as the project has them now, as a card's review reads them.
                Setup.SetupRunStore.SetupKind or Setup.SetupRunStore.ReviewKind => Setup.SetupRunStore.Judge(run.Kind, result, run.FromCommit, run.RoundsUsed, settings.FixRoundsCard, handed),
                _ => Judge(result),
            };

            // A card whose change touches .devflow/ is checked on its own recipe: its work is judged
            // as if the worker's check had passed, and when only the check is left to decide, a trial
            // of its head is asked for in its place and the worker's own check is set aside.
            var tried = recipe == Trials.RecipeChange.Changed && !result.Stopped ? await AskTrial(transaction, projectId, run, result, handed, settings, now, cancellationToken) : null;
            if (tried is not null)
            {
                ending = new RunEnding(Trying, Trials.CardTrials.Trying, "checking");
            }

            var usage = result.Usage;
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE runs SET
                    finished_at = @now, result = @result, reason = @reason,
                    report = @report::jsonb, check_exit_code = @checkExitCode, check_output = @checkOutput, check_failures = @checkFailures,
                    head_commit = coalesce(@headCommit, head_commit), auth_method = @authMethod,
                    usage = @usage::jsonb, input_tokens = @inputTokens, output_tokens = @outputTokens,
                    cache_creation_input_tokens = @cacheCreation, cache_read_input_tokens = @cacheRead,
                    cost_usd = @cost, turns = @turns, duration_ms = @durationMs, stderr = @stderr,
                    permission_denials = @permissionDenials::jsonb,
                    screenshots = @screenshots::jsonb, screenshots_note = @screenshotsNote,
                    timed_out = @timedOut, resets_at = @resetsAt, remerge_diff = @remergeDiff,
                    recipe_trial_id = @tried
                WHERE id = @runId
                """,
                new
                {
                    runId,
                    now,
                    result = ending.Result,
                    reason = ending.Reason,
                    report = result.Report?.GetRawText(),
                    // A check a trial takes over is not the card's: the trial's is, once it ends.
                    checkExitCode = tried is null ? result.CheckExitCode : null,
                    checkOutput = tried is null && result.CheckOutput is { } output ? Tail(output) : null,
                    checkFailures = tried is null && result.CheckFailures is { } failures ? Protocol.CheckFailures.Cut(failures) : null,
                    tried,
                    // A reading, a check and a recheck push nothing, so they name no commit whatever
                    // their worker sent; a recheck keeps the one it was handed.
                    headCommit = read || check || recheck || trial ? null : result.HeadCommit,
                    authMethod = result.AuthMethod,
                    usage = usage.GetRawText(),
                    inputTokens = Count(usage, "input_tokens"),
                    outputTokens = Count(usage, "output_tokens"),
                    cacheCreation = Count(usage, "cache_creation_input_tokens"),
                    cacheRead = Count(usage, "cache_read_input_tokens"),
                    cost = usage.TryGetProperty("total_cost_usd", out var cost) && cost.ValueKind == JsonValueKind.Number && cost.TryGetDecimal(out var dollars) ? dollars : (decimal?)null,
                    turns = usage.TryGetProperty("num_turns", out var turns) && turns.ValueKind == JsonValueKind.Number && turns.TryGetInt32(out var n) ? n : (int?)null,
                    durationMs = result.DurationMs,
                    stderr = Tail(result.Stderr),
                    permissionDenials = result.PermissionDenials?.GetRawText(),
                    // A review, a reading and a recheck take none; only a build's are kept.
                    screenshots = !review && !read && !recheck && !trial && result.Screenshots is { Names: { } names } ? JsonSerializer.Serialize(names) : null,
                    screenshotsNote = review || read || recheck || trial ? null : result.Screenshots?.Note,
                    timedOut = !result.Succeeded && result.TimedOut,
                    resetsAt = result.Succeeded ? null : result.ResetsAt,
                    // Only a conflict's, cut as its worker cuts it.
                    remergeDiff = run.Kind == Job.Conflict && result.RemergeDiff is { } diff ? RemergeDiffs.Cut(diff) : null,
                },
                transaction,
                cancellationToken: cancellationToken));
            // A run on a feature's branch itself pushed there, before it sent this: the commit it
            // names is recorded as Dev flow's own push, and what the watch read meanwhile is judged.
            // A review, of a whole feature among them, names the commit it read and pushed nothing,
            // a fix that names the commit it was handed pushed nothing new, and a reading pushes
            // nothing at all.
            if (!read && !check && !recheck && !trial && await transaction.Connection!.ExecuteScalarAsync<bool>(new CommandDefinition(
                    "SELECT EXISTS (SELECT 1 FROM features WHERE project_id = @projectId AND branch = @branch)",
                    new { projectId, branch = run.Branch },
                    transaction,
                    cancellationToken: cancellationToken)))
            {
                if (!review && result.HeadCommit is { } pushed && !string.Equals(pushed, run.FromCommit, StringComparison.Ordinal))
                {
                    await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                        """
                        INSERT INTO pushes_made (project_id, user_id, branch, commit, run_id, recorded_at)
                        VALUES (@projectId, @userId, @branch, @pushed, @runId, @now)
                        ON CONFLICT (project_id, branch, commit) DO NOTHING
                        """,
                        new { projectId, userId, branch = run.Branch, pushed, runId, now },
                        transaction,
                        cancellationToken: cancellationToken));
                }

                await Watching.BranchWatch.JudgeAwaited(transaction, projectId, userId, now, cancellationToken);
            }

            // A failure outside the card, or a feature's job, never counts against it, but makes its
            // project wait; a success ends the wait. One on the subscription at its usage limit, with
            // a reset believed, limits the user's subscription, so every project of theirs on it
            // waits for that reset, not only this one; a check runs no model and finds no limit. A
            // project that continues on the API key counts no wait for it, so its next job goes at
            // once, on the key.
            if (ending.Result == "failed_outside_card")
            {
                var limit = !check && !recheck && !trial && run.Credential == JobCredential.Subscription && ProjectWaits.Believed(result.ResetsAt, now);
                if (limit)
                {
                    await SubscriptionLimits.Record(transaction, userId, result.ResetsAt!.Value, now, cancellationToken);
                }

                if (!limit || settings.RunsOn != RunsOn.SubscriptionThenApiKey)
                {
                    await ProjectWaits.Failed(transaction, projectId, userId, ending.Reason ?? "", result.ResetsAt, now, cancellationToken);
                }
            }
            else if (ending.Result is "succeeded" or Trying || ((check || recheck || trial) && ending.Result == "check_failed"))
            {
                // A check that ran, whatever it found, is a run the machine could do.
                await ProjectWaits.Succeeded(transaction, projectId, cancellationToken);
            }

            // A card's run whose check a trial took over waits for it, and its card with it.
            if (tried is not null)
            {
                await WaitForTrial(transaction, projectId, run.CardNumber!.Value, run.Kind, now, cancellationToken);
                return Recorded.Stored;
            }

            // A trial's check ends its trial, whatever came of it: the exit code and the check's lines
            // when it ran, and lost, with why, when it did not or was stopped. It moves no card.
            if (trial)
            {
                var ran = !result.Stopped && result.Succeeded && result.CheckExitCode is not null;
                await Trials.TrialStore.End(transaction, projectId, runId, ran ? result.CheckExitCode : null,
                    ran ? result.CheckOutput ?? "" : ending.Reason ?? "The check did not run", now, cancellationToken);
                return Recorded.Stored;
            }

            // A stop is no failure and no success: it leaves the project's wait as it was, and moves
            // what the run was for as the owner stopping it does.
            if (result.Stopped)
            {
                await EndStopped(transaction, projectId, runId, run, now, cancellationToken);
                return Recorded.Stored;
            }

            // A check moves no card: what it found is recorded for its version.
            if (check)
            {
                await Setup.SetupStore.Record(transaction, projectId, userId, runId, run.RecipeVersion!, run.FromCommit!, result, now, cancellationToken);
                return Recorded.Stored;
            }

            // A recheck moves its card by what its check found.
            if (recheck)
            {
                await EndRecheck(transaction, projectId, run.CardNumber!.Value, runId, run.RoundsUsed, ending, now, cancellationToken);
                return Recorded.Stored;
            }

            // A setup's run moves its setup, never a card.
            if (run.SetupNumber is { } setup)
            {
                await Setup.SetupRunStore.End(transaction, projectId, setup, runId, run.Kind, run.FromCommit, run.RoundsUsed, ending, now, cancellationToken);
                return Recorded.Stored;
            }

            // A reading moves the cards it read, whether it was a feature's or a card's.
            if (read)
            {
                await EndRead(transaction, projectId, runId, readCards, result, ending, now, cancellationToken);
                return Recorded.Stored;
            }

            // A feature's run moves its feature, never a card. A whole feature's verdict in its form is
            // kept for the commit the worker reviewed, the run's, in the same transaction as its
            // result, as a card's is.
            if (run.FeatureNumber is { } feature)
            {
                if (run.Kind == Job.FeatureReview)
                {
                    if (ending.Result == "succeeded" && ReviewVerdict.TryRead(result.Report!.Value, out var whole, out _))
                    {
                        await FeatureReviewStore.Record(transaction, projectId, userId, feature, runId, run.HeadCommit!, whole, now, cancellationToken);
                    }

                    await EndFeatureReview(transaction, projectId, feature, run.HeadCommit!, ending, now, cancellationToken);
                    return Recorded.Stored;
                }

                if (run.Kind == Job.FeatureFix)
                {
                    await EndFeatureFix(transaction, projectId, feature, run.FromCommit!, run.FixRound, settings.FixRoundsFeature, ending, now, cancellationToken);
                    return Recorded.Stored;
                }

                await EndFeature(transaction, projectId, feature, run.Base, run.DefaultCommit, ending, now, cancellationToken);
                return Recorded.Stored;
            }

            var card = run.CardNumber!.Value;

            // A card's conflict moves its card as a feature's moves its feature, and counts nothing
            // against it in a row, since a conflict has no rounds.
            if (run.Kind == Job.Conflict)
            {
                await EndCardConflict(transaction, projectId, card, run.Base, run.DefaultCommit!, ending, now, cancellationToken);
                return Recorded.Stored;
            }

            // A verdict in its form is kept for the commit the worker reviewed, the run's, in the
            // same transaction as its result, and is the only way Dev flow learns one.
            if (review && ending.Result == "succeeded" && ReviewVerdict.TryRead(result.Report!.Value, out var verdict, out _))
            {
                await ReviewStore.Record(transaction, projectId, userId, card, runId, run.HeadCommit!, verdict, now, cancellationToken);
            }

            var running = run.Kind switch
            {
                Job.Review => UnderReview,
                Job.Fix => Fixing,
                _ => Building,
            };
            var moved = await MoveCard(transaction, projectId, card, run.Kind, run.FixRound, run.FixRecheckId is not null, run.FixCiFailureId is not null, settings.FixRoundsCard, ending, running, now, cancellationToken);

            if (moved && run.Kind == Job.Fix && ending.CardState == "waiting_for_owner" && run.FixCiFailureId is not null)
            {
                // A fix of failed CI that moved nothing: the owner's, waiting on CI at the head it
                // failed on, which the merge check reads each minute and which merges nothing until it
                // has passed there; its CI is not handed to an agent again at that commit.
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE cards SET merge_check_due = false, ci_wait_commit = @head, ci_wait = @ciWait
                    WHERE project_id = @projectId AND number = @number
                    """,
                    new { projectId, number = card, head = run.FromCommit, ciWait = run.CiWait ?? Merging.MergeCheck.CiFailed("its checks") },
                    transaction,
                    cancellationToken: cancellationToken));
            }

            if (moved && review && ending.CardState == "fixing")
            {
                // The round the changes start, and the review its fix answers, with no comment yet.
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE cards SET fix_rounds = @round, fix_round = @round, fix_review_id = @runId, fix_recheck_id = NULL, fix_ci_failure_id = NULL, fix_comments = NULL
                    WHERE project_id = @projectId AND number = @number
                    """,
                    new { projectId, number = card, round = run.RoundsUsed + 1, runId },
                    transaction,
                    cancellationToken: cancellationToken));
            }

            return Recorded.Stored;
        }, cancellationToken);
    }

    /// <summary>
    /// Ends the project's runs whose worker has gone quiet: under way, with nothing posted to their
    /// log for <see cref="Silence"/>, or since their start when they have posted nothing. Their
    /// time limit plays no part, since the worker enforces it itself. Each is recorded lost
    /// and its card put back, counting nothing against it: a build's in <c>queued</c>, a review's in
    /// <c>reviewing</c>, a fix's in <c>fixing</c>, in the same round; and the pushes the watch
    /// awaited of them are judged, with no result to record them. A feature's run lost leaves its
    /// feature where it was, to be handed out again, a fix's in the same round. Called on each read of the project, as its
    /// user. The runs found lost, which may be none.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> SweepLost(UserDb database, Guid userId, Guid projectId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction<IReadOnlyList<Guid>>(userId, async transaction =>
        {
            // The project's row first, as Record takes it, since a lost run ends as a result does.
            if (!await Watching.BranchWatch.Lock(transaction, projectId, cancellationToken)
                || await RunSettings.Read(transaction, projectId, cancellationToken) is not { } settings)
            {
                return [];
            }

            var lost = (await transaction.Connection!.QueryAsync<(Guid, int?, string, int?, int?, bool, bool)>(new CommandDefinition(
                """
                UPDATE runs r SET finished_at = @now, result = 'lost', reason = @reason
                WHERE r.project_id = @projectId AND r.finished_at IS NULL
                  AND coalesce(r.last_heard_at, r.started_at) <= @heardBefore
                RETURNING r.id, r.card_number, r.kind, r.fix_round, r.feature_number, r.fix_recheck_id IS NOT NULL, r.fix_ci_failure_id IS NOT NULL
                """,
                new { projectId, now, reason = LostReason, heardBefore = now - Silence },
                transaction,
                cancellationToken: cancellationToken))).ToList();
            foreach (var (id, card, kind, round, feature, checkFailed, ciFailed) in lost)
            {
                if (kind == Job.Try)
                {
                    // A copy's run lost ends its copy, which gives its place back; it is no work, so
                    // its project does not wait for it.
                    await Copies.CopyStore.RunLost(transaction, projectId, id, now, cancellationToken);
                    continue;
                }

                // A lost run lies outside the card: it never counts against it, and its project waits.
                await ProjectWaits.Failed(transaction, projectId, userId, LostReason, null, now, cancellationToken);
                if (kind == Trials.TrialStore.RunKind)
                {
                    // A trial's check lost ends its trial lost: it is not handed out again.
                    await Trials.TrialStore.End(transaction, projectId, id, null, LostReason, now, cancellationToken);
                    continue;
                }

                if (kind == Job.Read)
                {
                    // A reading, of a feature or of a card, is put back: its cards are read again.
                    await Readings.ReadingStore.PutBack(transaction, projectId, id, _ => Task.FromResult(("queued", (string?)null)), now, cancellationToken);
                    continue;
                }

                if (card is not { } number)
                {
                    // A feature's: it stays where its run left it, resolving or reviewing, and is
                    // handed out again; a review no longer under way says so.
                    if (kind == Job.FeatureReview && feature is { } parent)
                    {
                        await EndFeatureReview(transaction, projectId, parent, null, new RunEnding("lost", LostReason, "reviewing"), now, cancellationToken);
                    }
                    else if (kind == Job.FeatureFix && feature is { } fixedOne)
                    {
                        await EndFeatureFix(transaction, projectId, fixedOne, null, round, settings.FixRoundsFeature, new RunEnding("lost", LostReason, "fixing"), now, cancellationToken);
                    }

                    continue;
                }

                if (kind is Job.Conflict or Job.Recheck)
                {
                    // A card's conflict lost leaves it resolving, and a recheck lost leaves its card
                    // waiting for it, each to be handed out again.
                    continue;
                }

                var (running, state, reason) = kind switch
                {
                    Job.Review => (UnderReview, "reviewing", PullRequestOpener.ToReview),
                    Job.Fix => (Fixing, "fixing", FixRounds.Waiting(round, settings.FixRoundsCard, checkFailed, ciFailed)),
                    _ => (Building, "queued", (string?)null),
                };
                await EndCard(transaction, projectId, number, running, state, reason, now, cancellationToken);
            }

            // A push a lost run made has no result to record it, so what the watch awaited of it
            // stops the project.
            if (lost.Count > 0)
            {
                await Watching.BranchWatch.JudgeAwaited(transaction, projectId, userId, now, cancellationToken);
            }

            return lost.Select(run => run.Item1).ToList();
        }, cancellationToken);
    }

    /// <summary>
    /// What a run the owner stopped leaves, inside the transaction that records it, counting nothing
    /// against anything: a check, a card's recheck or a setup's run is put back as
    /// <see cref="SweepLost"/> puts a lost one back, by its run having ended, and a reading's cards are queued to be read again, none of
    /// it making the project wait; a feature's own run, a review, a fix or a conflict, holds its
    /// feature where it is, <see cref="StoppedByYou"/>, with <c>stopped_by_owner_at</c>, so none of
    /// its jobs is handed out and its readiness is not decided; and a card's build, review or fix
    /// stops the card, <see cref="StoppedByYou"/>, marked stopped by the owner with the kind and the
    /// fix round of its run, its failures in a row, the commit they remember and its rounds
    /// untouched. See "Stops" in devflow/README.md.
    /// </summary>
    private static async Task EndStopped(NpgsqlTransaction transaction, Guid projectId, Guid runId, HeldRun run, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (run.Kind is Job.RecipeCheck or Job.Recheck || run.SetupNumber is not null)
        {
            return;
        }

        if (run.Kind == Job.Read)
        {
            await Readings.ReadingStore.PutBack(transaction, projectId, runId, _ => Task.FromResult(("queued", (string?)null)), now, cancellationToken);
            return;
        }

        if (run.FeatureNumber is { } feature)
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE features SET reason = @reason, stopped_by_owner_at = @now, changed_at = @now WHERE project_id = @projectId AND number = @feature",
                new { projectId, feature, reason = StoppedByYou, now },
                transaction,
                cancellationToken: cancellationToken));
            return;
        }

        var card = run.CardNumber!.Value;
        if (run.Kind == Job.Conflict)
        {
            // A card's conflict the owner stopped waits for him, as one its agent could not
            // resolve, and is not tried again until its base moves.
            await EndCardConflict(transaction, projectId, card, run.Base, run.DefaultCommit!, new RunEnding(StoppedByOwner, StoppedByYou, "waiting_for_owner", CardReason: StoppedByYou), now, cancellationToken);
            return;
        }

        var running = run.Kind switch
        {
            Job.Review => UnderReview,
            Job.Fix => Fixing,
            _ => Building,
        };
        if (await EndCard(transaction, projectId, card, running, "stopped", StoppedByYou, now, cancellationToken))
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE cards SET stopped_by_owner = true, stopped_kind = @kind, stopped_round = @round WHERE project_id = @projectId AND number = @card",
                new { projectId, card, kind = run.Kind, round = run.Kind == Job.Fix ? run.FixRound : null },
                transaction,
                cancellationToken: cancellationToken));
        }
    }

    /// <summary>
    /// Moves the cards a reading read, inside the transaction that records its result: by what it
    /// answered, when it came back in its form; otherwise each card still reading goes back as
    /// <paramref name="ending"/> says, <c>queued</c> for a failure outside the cards, stopped at once
    /// for a time limit, and for any other failure in them once more <c>queued</c>, the second in a
    /// row stopped, each counted per card as a build's failure is, see <see cref="InARow"/>.
    /// </summary>
    private static async Task EndRead(NpgsqlTransaction transaction, Guid projectId, Guid runId, IReadOnlyList<int> cards, RunResult result, RunEnding ending, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (ending.Result == "succeeded" && Protocol.Reading.TryRead(result.Report!.Value, cards, out var reading, out _))
        {
            await Readings.ReadingStore.Read(transaction, projectId, runId, reading, now, cancellationToken);
            return;
        }

        await Readings.ReadingStore.PutBack(transaction, projectId, runId, async number =>
        {
            if (ending.Result == "failed_outside_card")
            {
                return ("queued", null);
            }

            if (!ending.Retry)
            {
                return (ending.CardState, ending.Reason);
            }

            var counted = await InARow(transaction, projectId, number, Job.Read, ending, cancellationToken);
            return (counted.CardState, counted.CardReason);
        }, now, cancellationToken);
    }

    /// <summary>
    /// Moves card <paramref name="number"/> as the end of its run of <paramref name="kind"/> says,
    /// <paramref name="ending"/>, only while it is still one of <paramref name="running"/>: a failure
    /// in the card runs it again once and the second in a row, with its branch where the first left
    /// it, stops it, see <see cref="InARow"/>; a success starts the count afresh; and a card that
    /// waits for the owner is due for the merge check. Its line is the ending's, or its state's own:
    /// a fix round's from <paramref name="fixRound"/> of <paramref name="mostRounds"/>. Whether it
    /// was moved.
    /// </summary>
    private static async Task<bool> MoveCard(NpgsqlTransaction transaction, Guid projectId, int number, string kind, int? fixRound, bool fixAnswersRecheck, bool fixAnswersCi, int mostRounds, RunEnding ending, string[] running, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (ending.Retry)
        {
            ending = await InARow(transaction, projectId, number, kind, ending, cancellationToken);
        }
        else if (ending.Result == "succeeded")
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE cards SET in_card_failures = 0, failed_at_commit = NULL WHERE project_id = @projectId AND number = @number",
                new { projectId, number },
                transaction,
                cancellationToken: cancellationToken));
        }

        // A card put back in the queue says nothing, as one never started does; the next read
        // gives it its reason, if it waits for something.
        var cardReason = ending.CardReason ?? ending.CardState switch
        {
            "queued" => null,
            "checking" => Built,
            "reviewing" => PullRequestOpener.ToReview,
            "waiting_for_owner" => MergeCheck.Checking,
            "fixing" => FixRounds.Waiting(fixRound, mostRounds, fixAnswersRecheck, fixAnswersCi),
            _ => ending.Reason,
        };
        var moved = await EndCard(transaction, projectId, number, running, ending.CardState, cardReason, now, cancellationToken);
        if (moved && ending.CardState == "waiting_for_owner")
        {
            // Approved: the merge check reads it next, right after this and on each minute.
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE cards SET merge_check_due = true WHERE project_id = @projectId AND number = @number",
                new { projectId, number },
                transaction,
                cancellationToken: cancellationToken));
        }

        return moved;
    }

    /// <summary>What a card says when one failure in the card runs it again.</summary>
    public static string Again(string reason) => Cut($"Failed once in the card, so it runs again: {reason}");

    /// <summary>What a card says when a second failure in the card in a row stopped it.</summary>
    public static string Twice(string reason) => Cut($"Failed twice in a row with no new commit: {reason}");

    /// <summary>
    /// A failure in the card that alone runs it again, judged against the one before it, inside the
    /// transaction that records it, with the card's row locked: the second in a row whose branch is
    /// at the commit the first left it at, or at none when neither pushed, stops the card with
    /// <see cref="Twice"/>; any other puts it back where its kind of run starts from, a build's in
    /// <c>queued</c>, a review's in <c>reviewing</c> and a fix's in <c>fixing</c> in the same round,
    /// with <see cref="Again"/>, and remembers the commit. A card that is gone is left to
    /// <see cref="EndCard"/>.
    /// </summary>
    private static async Task<RunEnding> InARow(NpgsqlTransaction transaction, Guid projectId, int number, string kind, RunEnding ending, CancellationToken cancellationToken)
    {
        var card = await transaction.Connection!.QuerySingleOrDefaultAsync<FailureCount>(new CommandDefinition(
            $"""
            SELECT in_card_failures AS Failures, failed_at_commit AS FailedAt, {JobStore.BranchHeadOf} AS BranchHead
            FROM cards WHERE project_id = @projectId AND number = @number
            FOR UPDATE
            """,
            new { projectId, number },
            transaction,
            cancellationToken: cancellationToken));
        var reason = ending.Reason ?? "";
        if (card is null)
        {
            return ending;
        }

        if (card.Failures > 0 && string.Equals(card.FailedAt, card.BranchHead, StringComparison.Ordinal))
        {
            return ending with { CardState = "stopped", CardReason = Twice(reason) };
        }

        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "UPDATE cards SET in_card_failures = 1, failed_at_commit = @head WHERE project_id = @projectId AND number = @number",
            new { projectId, number, head = card.BranchHead },
            transaction,
            cancellationToken: cancellationToken));
        var state = kind switch
        {
            Job.Review => "reviewing",
            Job.Fix => "fixing",
            _ => "queued",
        };
        return ending with { CardState = state, CardReason = Again(reason) };
    }

    private sealed record FailureCount(int Failures, string? FailedAt, string? BranchHead);

    /// <summary>Where a build puts its card while it runs.</summary>
    private static readonly string[] Building = ["building", "checking"];

    /// <summary>Where a review leaves its card while it runs.</summary>
    private static readonly string[] UnderReview = ["reviewing"];

    /// <summary>Where a fix leaves its card while it runs.</summary>
    private static readonly string[] Fixing = ["fixing"];

    /// <summary>Where a conflict or a recheck leaves its card while it runs.</summary>
    private static readonly string[] WaitingForOwner = ["waiting_for_owner"];

    /// <summary>
    /// Moves a card whose run has just ended to <paramref name="state"/> with
    /// <paramref name="reason"/>, only while it is still where its run put it, one of
    /// <paramref name="running"/>: one the owner's read has since ignored stays ignored, and one
    /// whose pull request a read found merged stays done. One whose label was taken off while it
    /// ran is removed instead, as "Cards" in devflow/docs/devflow-architecture.md says; its runs
    /// stay. Whether it was moved.
    /// </summary>
    private static async Task<bool> EndCard(NpgsqlTransaction transaction, Guid projectId, int number, string[] running, string state, string? reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var removed = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "DELETE FROM cards WHERE project_id = @projectId AND number = @number AND unlabelled AND state = ANY(@running)",
            new { projectId, number, running },
            transaction,
            cancellationToken: cancellationToken));
        if (removed > 0)
        {
            return false;
        }

        return await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE cards SET state = @state, reason = @reason, changed_at = @now,
                -- A build, fix or review that ran on the card answers a conflict the owner's send
                -- back left waiting, so it is no agent's any more; only a card's conflict run ends
                -- from waiting for the owner, and EndCardConflict clears it itself.
                resolving_at = CASE WHEN 'waiting_for_owner' = ANY(@running) THEN resolving_at END,
                stopped_at = CASE WHEN @state = 'stopped' THEN @now ELSE stopped_at END,
                stop_marked_at = CASE WHEN @state = 'stopped' THEN NULL ELSE stop_marked_at END,
                -- A new stop is no owner's until the caller says it is.
                stopped_by_owner = CASE WHEN @state = 'stopped' THEN false ELSE stopped_by_owner END,
                stopped_kind = CASE WHEN @state = 'stopped' THEN NULL ELSE stopped_kind END,
                stopped_round = CASE WHEN @state = 'stopped' THEN NULL ELSE stopped_round END
            WHERE project_id = @projectId AND number = @number AND state = ANY(@running)
            """,
            new { projectId, number, running, state, reason, now },
            transaction,
            cancellationToken: cancellationToken)) > 0;
    }

    /// <summary>One of the token counts in Claude's <c>usage</c>, or null when it gave none.</summary>
    private static long? Count(JsonElement usage, string field) =>
        usage.TryGetProperty("usage", out var counts) && counts.ValueKind == JsonValueKind.Object
            && counts.TryGetProperty(field, out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt64(out var value)
            ? value
            : null;

    /// <summary>A reason from a worker or an agent, cut to <see cref="MostReason"/>, one fewer
    /// where the cut would split a surrogate pair.</summary>
    internal static string Cut(string reason) =>
        reason.Length <= MostReason ? reason
        : char.IsHighSurrogate(reason[MostReason - 1]) && char.IsLowSurrogate(reason[MostReason]) ? reason[..(MostReason - 1)]
        : reason[..MostReason];

    private sealed record HeldRun(int? CardNumber, int? FeatureNumber, string Branch, string Base, string Kind, string? HeadCommit, string? FromCommit, string? DefaultCommit, int? FixRound, int RoundsUsed, string? RecipeVersion, int? SetupNumber, string Credential, Guid? FixReviewId, string? OwnerComments, Guid? FixRecheckId, Guid? FixCiFailureId, string? CiWait);

    /// <summary>
    /// Moves a feature whose conflict run has just ended to <paramref name="ending"/>'s state, only
    /// while it is still <c>resolving</c>: on a success to <c>bringing_in</c>, with
    /// <paramref name="defaultCommit"/>, the default branch's commit the run brought in, as the one
    /// brought in, so its end goes on as after a clean merge; on a failure in the job to
    /// <c>waiting_for_owner</c>, with <see cref="Features.FeatureEnd.NotResolved"/>, and the commit
    /// as the one bringing in failed at, so it is not tried again until the default branch moves; on
    /// a failure outside it, nowhere, so it is handed out again.
    /// </summary>
    private static async Task EndFeature(NpgsqlTransaction transaction, Guid projectId, int number, string defaultBranch, string? defaultCommit, RunEnding ending, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (ending.CardState == "resolving")
        {
            return;
        }

        var succeeded = ending.CardState == "bringing_in";
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE features SET state = @state, reason = @reason, changed_at = @now,
                brought_in_commit = CASE WHEN @succeeded THEN @defaultCommit ELSE brought_in_commit END,
                bring_in_failed_at = CASE WHEN @succeeded THEN NULL ELSE @defaultCommit END
            WHERE project_id = @projectId AND number = @number AND state = 'resolving'
            """,
            new
            {
                projectId,
                number,
                state = ending.CardState,
                reason = succeeded ? null : Features.FeatureEnd.NotResolved(defaultBranch, ending.Reason ?? ""),
                succeeded,
                defaultCommit,
                now,
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Moves a card whose conflict run has just ended, only while it still waits for the owner with
    /// its conflict an agent's: on a success, <paramref name="ending"/> <c>bringing_in</c> as
    /// <see cref="JudgeConflict"/> words it, to <c>reviewing</c>, its head now the merge the run
    /// pushed, with <paramref name="baseCommit"/> as the tip it was checked against; on a failure in
    /// the job, or a stop by the owner, waiting for him with why, the tip as the one bringing in
    /// failed at, so it is not tried again until <paramref name="into"/> moves; on a failure outside
    /// it, nowhere, so it is handed out again.
    /// </summary>
    private static async Task EndCardConflict(NpgsqlTransaction transaction, Guid projectId, int number, string into, string baseCommit, RunEnding ending, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (ending.CardState == "resolving")
        {
            return;
        }

        var succeeded = ending.CardState == "bringing_in";
        var resolving = new[] { "waiting_for_owner" };
        if (succeeded && !await EndCard(transaction, projectId, number, resolving, "reviewing", PullRequestOpener.ToReview, now, cancellationToken))
        {
            return;
        }

        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE cards SET resolving_at = NULL, merge_check_due = false, base_checked_at = @baseCommit,
                bring_in_failed_at = CASE WHEN @succeeded THEN NULL ELSE @baseCommit END,
                reason = CASE WHEN @succeeded THEN reason ELSE @reason END,
                changed_at = @now
            WHERE project_id = @projectId AND number = @number AND (@succeeded OR (state = 'waiting_for_owner' AND resolving_at IS NOT NULL))
            """,
            new
            {
                projectId,
                number,
                succeeded,
                baseCommit,
                reason = ending.CardReason ?? Merging.MergeCheck.NotResolved(into, ending.Reason ?? ""),
                now,
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Moves a card whose recheck, <paramref name="runId"/>, has just ended, only while it still waits
    /// for the owner: one that failed outside it stays as it is, to be handed out again; one whose
    /// check failed moves as <paramref name="ending"/> says, to its next fix round after
    /// <paramref name="roundsUsed"/>, with the recheck as what the fix answers and no review or
    /// comment, or stopped with its rounds used up; one whose check passed is due for the merge
    /// check, which reads its merge commit as the head a worker checked.
    /// </summary>
    private static async Task EndRecheck(NpgsqlTransaction transaction, Guid projectId, int number, Guid runId, int roundsUsed, RunEnding ending, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (ending.Result == "failed_outside_card")
        {
            return;
        }

        if (ending.Result != "succeeded")
        {
            if (await EndCard(transaction, projectId, number, WaitingForOwner, ending.CardState, ending.CardReason, now, cancellationToken))
            {
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE cards SET merge_check_due = false,
                        fix_rounds = CASE WHEN @fixing THEN @round ELSE fix_rounds END,
                        fix_round = CASE WHEN @fixing THEN @round ELSE fix_round END,
                        fix_review_id = CASE WHEN @fixing THEN NULL ELSE fix_review_id END,
                        fix_recheck_id = CASE WHEN @fixing THEN @runId ELSE fix_recheck_id END,
                        fix_ci_failure_id = CASE WHEN @fixing THEN NULL ELSE fix_ci_failure_id END,
                        fix_comments = CASE WHEN @fixing THEN NULL ELSE fix_comments END
                    WHERE project_id = @projectId AND number = @number
                    """,
                    new { projectId, number, fixing = ending.CardState == "fixing", round = roundsUsed + 1, runId },
                    transaction,
                    cancellationToken: cancellationToken));
            }

            return;
        }

        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE cards SET merge_check_due = @passed, reason = @reason,
                             in_card_failures = CASE WHEN @passed THEN 0 ELSE in_card_failures END,
                             failed_at_commit = CASE WHEN @passed THEN NULL ELSE failed_at_commit END,
                             changed_at = CASE WHEN reason IS DISTINCT FROM @reason THEN @now ELSE changed_at END
            WHERE project_id = @projectId AND number = @number AND state = 'waiting_for_owner'
            """,
            new { projectId, number, passed = ending.Result == "succeeded", reason = ending.CardReason, now },
            transaction,
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Moves a feature whose whole review has just ended, only while it is still <c>reviewing</c>:
    /// on a success it stays there, <see cref="Features.FeatureReview.Reviewed"/>, for the minute to
    /// read whether it is ready; on a failure outside the job, or a run lost, it stays there to be
    /// reviewed again, <see cref="Features.FeatureReview.ToReview"/>; on a failure in the job it
    /// waits for the owner with why, and <paramref name="commit"/>, the one the review was handed,
    /// is the one its review failed at, so it is not handed out again until the branch moves.
    /// </summary>
    private static async Task EndFeatureReview(NpgsqlTransaction transaction, Guid projectId, int number, string? commit, RunEnding ending, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var waits = ending.CardState == "waiting_for_owner";
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE features SET state = @state, reason = @reason, changed_at = @now,
                review_failed_at = CASE WHEN @waits THEN @commit ELSE review_failed_at END
            WHERE project_id = @projectId AND number = @number AND state = 'reviewing'
            """,
            new
            {
                projectId,
                number,
                state = ending.CardState,
                reason = waits ? Features.FeatureReview.Failed(ending.Reason ?? "")
                    : ending.Result == "succeeded" ? Features.FeatureReview.Reviewed
                    : Features.FeatureReview.ToReview,
                waits,
                commit,
                now,
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Moves a feature whose fix has just ended, only while it is still <c>fixing</c>: on a success
    /// to <c>reviewing</c>, <see cref="Features.FeatureFix.Fixed"/>, for the minute to queue a review
    /// of its head once its watch has read it, with what the fix answered cleared, and the commit a
    /// review last failed at forgotten, since a fix that left the head there has answered since; on a failure
    /// outside the job, or a run lost, it stays there in the same round, to be fixed again; on a
    /// failure in the job that runs it again, the first from <paramref name="fromCommit"/>, it stays
    /// there with <see cref="Features.FeatureFix.Again"/> and remembers the commit; on the second in a
    /// row from that commit, or one that never runs again, it waits for the owner with why, and the
    /// commit is remembered, so its readiness leaves it so until its branch moves. A success of a fix
    /// of failed CI that moved nothing, <see cref="JudgeFeatureFix"/>'s <c>waiting_for_owner</c>,
    /// waits for the owner instead, with what it answered cleared, its review still the one that
    /// approved the head, see <see cref="JobStore.FeatureFixedAt"/>.
    /// </summary>
    private static async Task EndFeatureFix(NpgsqlTransaction transaction, Guid projectId, int number, string? fromCommit, int? round, int mostRounds, RunEnding ending, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var failedAt = await transaction.Connection!.QuerySingleOrDefaultAsync<(string State, string? FailedAt, bool CiFailed)?>(new CommandDefinition(
            "SELECT state, fix_failed_at, fix_ci_failure_id IS NOT NULL FROM features WHERE project_id = @projectId AND number = @number FOR UPDATE",
            new { projectId, number },
            transaction,
            cancellationToken: cancellationToken));
        if (failedAt is not { State: "fixing" } feature)
        {
            return;
        }

        var reason = ending.Reason ?? "";
        var (state, said, remember) = ending switch
        {
            { Result: "succeeded", CardState: "waiting_for_owner" } => ("waiting_for_owner", ending.CardReason, (string?)null),
            { Result: "succeeded" } => ("reviewing", Features.FeatureFix.Fixed, (string?)null),
            { CardState: "fixing" } => ("fixing", Features.FeatureFix.Waiting(round, mostRounds, feature.CiFailed), feature.FailedAt),
            { Retry: true } when !string.Equals(feature.FailedAt, fromCommit, StringComparison.Ordinal)
                => ("fixing", Features.FeatureFix.Again(reason), fromCommit),
            { Retry: true } => ("waiting_for_owner", Features.FeatureFix.Failed(Twice(reason)), fromCommit),
            _ => ("waiting_for_owner", Features.FeatureFix.Failed(reason), fromCommit),
        };
        var succeeded = ending.Result == "succeeded";
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE features SET state = @state, reason = @said, changed_at = @now, fix_failed_at = @remember,
                next_fix_round = CASE WHEN @succeeded THEN NULL ELSE next_fix_round END,
                fix_review_id = CASE WHEN @succeeded THEN NULL ELSE fix_review_id END,
                fix_comments = CASE WHEN @succeeded THEN NULL ELSE fix_comments END,
                fix_ci_failure_id = CASE WHEN @succeeded THEN NULL ELSE fix_ci_failure_id END,
                fix_ci_wait = CASE WHEN @succeeded THEN NULL ELSE fix_ci_wait END,
                review_commit = CASE WHEN @succeeded THEN NULL ELSE review_commit END,
                review_failed_at = CASE WHEN @succeeded THEN NULL ELSE review_failed_at END
            WHERE project_id = @projectId AND number = @number AND state = 'fixing'
            """,
            new { projectId, number, state, said, remember, succeeded, now },
            transaction,
            cancellationToken: cancellationToken));
    }
}