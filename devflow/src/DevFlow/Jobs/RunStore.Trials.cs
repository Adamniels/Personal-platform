using System.Globalization;

using Dapper;

using DevFlow.Fixing;
using DevFlow.Merging;
using DevFlow.Protocol;
using DevFlow.Trials;

using Npgsql;

namespace DevFlow.Jobs;

/// <summary>
/// A card's run whose check a trial takes over, because the card's change touches <c>.devflow/</c>:
/// the trial asked for when its result is recorded, its card held while the trial runs, and the
/// trial's result judged as the card's check once it ends. See "The worker" in devflow/README.md.
/// </summary>
public static partial class RunStore
{
    /// <summary>A card's run whose work is done and whose check a trial of its head runs: its
    /// result until the trial ends.</summary>
    public const string Trying = "trying";

    /// <summary>
    /// Asks for a trial of the head of <paramref name="run"/>, a card's build, fix or recheck, inside
    /// the transaction recording <paramref name="result"/>, when only its check is left to decide:
    /// judged as if the worker's check had passed, by the judge of its kind, it succeeds. Its work
    /// otherwise failed, its report out of form or stopped, say, it is judged as before and no trial
    /// is asked for. The trial's id, or null.
    /// </summary>
    private static async Task<Guid?> AskTrial(NpgsqlTransaction transaction, Guid projectId, HeldRun run, RunResult result, FindingLabels? handed, Projects.RunSettings settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (run.CardNumber is null || !CardTrials.Kinds.Contains(run.Kind)
            || (run.Kind == Job.Recheck ? run.HeadCommit : result.HeadCommit) is not { } head)
        {
            return null;
        }

        var passed = result with { CheckExitCode = 0, CheckOutput = "" };
        var judged = run.Kind switch
        {
            Job.Fix => JudgeFix(passed, handed!),
            Job.Recheck => JudgeRecheck(passed, run.RoundsUsed, settings.FixRoundsCard),
            _ => Judge(passed),
        };
        return judged.Result == "succeeded" ? await TrialStore.AskIn(transaction, projectId, head, now, cancellationToken) : null;
    }

    /// <summary>
    /// Holds card <paramref name="number"/> while a trial runs the check of its run of
    /// <paramref name="kind"/>: a build's or a fix's card <c>checking</c>, so no pull request opens
    /// and no review is handed out for an untried head; a recheck's card waiting for the owner, as
    /// it was, not due for the merge check. Each says <see cref="CardTrials.Trying"/>.
    /// </summary>
    private static async Task WaitForTrial(NpgsqlTransaction transaction, Guid projectId, int number, string kind, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (kind != Job.Recheck)
        {
            await EndCard(transaction, projectId, number, kind == Job.Fix ? Fixing : Building, "checking", CardTrials.Trying, now, cancellationToken);
            return;
        }

        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE cards SET reason = @reason, merge_check_due = false, changed_at = @now
            WHERE project_id = @projectId AND number = @number AND state = 'waiting_for_owner'
            """,
            new { projectId, number, reason = CardTrials.Trying, now },
            transaction,
            cancellationToken: cancellationToken));
    }

    /// <summary>
    /// How a trial's end judges the card's run it checked, by <paramref name="kind"/>, as the judge
    /// of that kind judges a check the worker ran: <paramref name="exit"/> 0 succeeded, a build's
    /// card checked for its pull request, a fix's to review and a recheck's due for the merge check;
    /// any other exit code, or none because no worker could be built from the recipe, a failed check
    /// of the card, which runs a build or a fix again once and stops it the second time in a row, and
    /// gives a recheck's card its next fix round, or stops it with its rounds used up, after
    /// <paramref name="roundsUsed"/> of <paramref name="mostRounds"/>.
    /// </summary>
    public static RunEnding JudgeTried(string kind, int? exit, int roundsUsed, int mostRounds)
    {
        var why = exit switch
        {
            null => CardTrials.NotBuilt,
            { } code when kind == Job.Recheck => RecheckFailed(code),
            { } code => string.Create(CultureInfo.InvariantCulture, $"The check failed with exit code {code}"),
        };
        if (exit == 0)
        {
            return kind switch
            {
                Job.Fix => new RunEnding("succeeded", null, "reviewing"),
                Job.Recheck => new RunEnding("succeeded", null, "waiting_for_owner", MergeCheck.Checking),
                _ => new RunEnding("succeeded", null, "checking"),
            };
        }

        return kind != Job.Recheck ? new RunEnding("check_failed", why, "stopped", Retry: true)
            : roundsUsed >= mostRounds ? new RunEnding("check_failed", why, "stopped", FixRounds.UsedUp)
            : new RunEnding("check_failed", why, "fixing", FixRounds.CheckFailed(roundsUsed + 1, mostRounds));
    }

    /// <summary>
    /// Moves every card's run of the project waiting for a trial that has now ended, inside the
    /// transaction that ended it, under the project's lock. Passed or failed, the trial's exit code,
    /// its last lines and the command it ran become the run's check, and the run and its card are
    /// judged by <see cref="JudgeTried"/> as the worker's check would have been. Lost, which is no
    /// verdict on the recipe and lies outside the card, the same head is asked for again, counting
    /// nothing against the card, and the card says why. Nothing for a run waiting for a trial not
    /// ended.
    /// </summary>
    internal static async Task TrialEnded(NpgsqlTransaction transaction, Guid projectId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var waiting = (await transaction.Connection!.QueryAsync<TriedRun>(new CommandDefinition(
            """
            SELECT r.id AS RunId, r.card_number AS Card, r.kind AS Kind, r.fix_round AS FixRound,
                   r.fix_recheck_id IS NOT NULL AS AnswersRecheck,
                   coalesce((SELECT c.fix_rounds FROM cards c WHERE c.project_id = r.project_id AND c.number = r.card_number), 0) AS RoundsUsed,
                   t.commit AS Commit, t.state AS State, t.exit_code AS ExitCode, t.output AS Output,
                   (SELECT x.check_command FROM runs x WHERE x.project_id = t.project_id AND x.trial_id = t.id) AS Command
            FROM runs r JOIN recipe_trials t ON t.id = r.recipe_trial_id AND t.project_id = r.project_id
            WHERE r.project_id = @projectId AND r.result = 'trying' AND t.ended_at IS NOT NULL
            ORDER BY r.started_at, r.id
            FOR UPDATE OF r
            """,
            new { projectId },
            transaction,
            cancellationToken: cancellationToken))).ToList();
        if (waiting.Count == 0)
        {
            return;
        }

        var mostRounds = (await Projects.RunSettings.Read(transaction, projectId, cancellationToken))?.FixRoundsCard ?? 0;
        foreach (var run in waiting)
        {
            if (run.State == "lost")
            {
                await TrialLost(transaction, projectId, run, now, cancellationToken);
                continue;
            }

            var ending = JudgeTried(run.Kind, run.ExitCode, run.RoundsUsed, mostRounds);
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE runs SET result = @result, reason = @reason, check_exit_code = @exitCode, check_output = @output,
                                check_command = coalesce(@command, check_command)
                WHERE id = @runId AND project_id = @projectId AND result = 'trying'
                """,
                new { projectId, run.RunId, result = ending.Result, reason = ending.Reason, exitCode = run.ExitCode, output = Tail(run.Output ?? ""), command = run.Command },
                transaction,
                cancellationToken: cancellationToken));
            if (run.Kind == Job.Recheck)
            {
                await EndRecheck(transaction, projectId, run.Card, run.RunId, run.RoundsUsed, ending, now, cancellationToken);
                continue;
            }

            await MoveCard(transaction, projectId, run.Card, run.Kind, run.FixRound, run.AnswersRecheck, mostRounds, ending, ["checking"], now, cancellationToken);
        }
    }

    /// <summary>A trial of the run's head was lost: the same head is asked for again, and the run
    /// and its card, still held, say why.</summary>
    private static async Task TrialLost(NpgsqlTransaction transaction, Guid projectId, TriedRun run, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var again = await TrialStore.AskIn(transaction, projectId, run.Commit, now, cancellationToken);
        var reason = CardTrials.LostAgain(run.Output ?? "");
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE runs SET recipe_trial_id = @again, reason = @reason WHERE id = @runId AND project_id = @projectId;
            UPDATE cards SET reason = @reason, changed_at = @now
            WHERE project_id = @projectId AND number = @card AND state = @state;
            """,
            new { projectId, run.RunId, again, reason, card = run.Card, state = run.Kind == Job.Recheck ? "waiting_for_owner" : "checking", now },
            transaction,
            cancellationToken: cancellationToken));
    }

    private sealed record TriedRun(Guid RunId, int Card, string Kind, int? FixRound, bool AnswersRecheck, int RoundsUsed, string Commit, string State, int? ExitCode, string? Output, string? Command);
}