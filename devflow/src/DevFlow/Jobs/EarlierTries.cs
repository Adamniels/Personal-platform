using Dapper;

using DevFlow.Briefs;
using DevFlow.Protocol;

using Npgsql;

namespace DevFlow.Jobs;

/// <summary>
/// What the earlier try of a card or a setup left, read when its next build, fix, setup or setup's
/// fix is handed out, inside the transaction that takes it, as the project's user: the newest
/// finished run of the kinds that push their work on its branch, a card's builds and fixes or a
/// setup's runs, when it failed in the card, <see cref="InCard"/>, on the branch handed out now,
/// with its check's last lines and the lines that show what failed when its check failed. A
/// success, a failure outside the card, a lost run, a stop by the owner or the agent's own stop, and
/// a run on another branch, such as the one a card sent back is built again from, give none. See
/// "The brief" in devflow/README.md.
/// </summary>
public static class EarlierTries
{
    /// <summary>The results of a run that failed in the card and whose work is pushed: a failure in
    /// it, a report out of its form, and a check that failed or did not run.</summary>
    public static readonly IReadOnlyList<string> InCard = ["failed_in_card", "report_invalid", "check_failed"];

    /// <summary>The earlier try of card <paramref name="number"/>, for a build or a fix of it on
    /// <paramref name="branch"/>; null when there is none.</summary>
    public static async Task<BriefEarlierTry?> OfCard(NpgsqlTransaction transaction, Guid projectId, int number, string branch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var newest = await transaction.Connection!.QuerySingleOrDefaultAsync<Newest>(new CommandDefinition(
            """
            SELECT kind AS Kind, result AS Result, reason AS Reason, branch AS Branch, base AS Base, from_commit AS FromCommit, head_commit AS HeadCommit,
                   check_output AS CheckOutput, check_failures AS CheckFailures
            FROM runs
            WHERE project_id = @projectId AND card_number = @number AND kind IN ('build', 'fix') AND finished_at IS NOT NULL
            ORDER BY started_at DESC, id DESC LIMIT 1
            """,
            new { projectId, number },
            transaction,
            cancellationToken: cancellationToken));
        return Of(newest, branch, newest?.Kind == Job.Fix ? BriefEarlierTry.Fix : BriefEarlierTry.Build);
    }

    /// <summary>The earlier try of setup <paramref name="number"/>, for a run or a fix of it on
    /// <paramref name="branch"/>; null when there is none.</summary>
    public static async Task<BriefEarlierTry?> OfSetup(NpgsqlTransaction transaction, Guid projectId, int number, string branch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var newest = await transaction.Connection!.QuerySingleOrDefaultAsync<Newest>(new CommandDefinition(
            """
            SELECT kind AS Kind, result AS Result, reason AS Reason, branch AS Branch, base AS Base, from_commit AS FromCommit, head_commit AS HeadCommit,
                   check_output AS CheckOutput, check_failures AS CheckFailures
            FROM runs
            WHERE project_id = @projectId AND setup_number = @number AND kind = 'setup' AND finished_at IS NOT NULL
            ORDER BY started_at DESC, id DESC LIMIT 1
            """,
            new { projectId, number },
            transaction,
            cancellationToken: cancellationToken));
        return Of(newest, branch, newest?.FromCommit is null ? BriefEarlierTry.Setup : BriefEarlierTry.SetupFix);
    }

    /// <summary>The earlier try <paramref name="newest"/> was, as <paramref name="kind"/>, when it
    /// failed in the card on <paramref name="branch"/>: its work starts at the commit a fix was
    /// handed, or at its base as the agent's copy names it, <c>origin/&lt;base&gt;</c>.</summary>
    private static BriefEarlierTry? Of(Newest? newest, string branch, string kind) =>
        newest is { Result: { } result } && InCard.Contains(result) && string.Equals(newest.Branch, branch, StringComparison.Ordinal)
            ? new BriefEarlierTry(
                kind,
                result,
                newest.Reason ?? "",
                newest.FromCommit ?? $"origin/{newest.Base}",
                newest.HeadCommit,
                // Only a failed check's lines are told: they are why it failed.
                result == "check_failed" ? newest.CheckOutput : null,
                result == "check_failed" ? newest.CheckFailures : null)
            : null;

    private sealed record Newest(string Kind, string? Result, string? Reason, string Branch, string Base, string? FromCommit, string? HeadCommit, string? CheckOutput, string? CheckFailures);
}