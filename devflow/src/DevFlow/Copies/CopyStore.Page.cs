using Dapper;

using Npgsql;

namespace DevFlow.Copies;

/// <summary>The user's copy of another feature, which asking for this one closes, as the dialog
/// before it names it.</summary>
/// <param name="ProjectId">Its project.</param>
/// <param name="Project">Its project's repository's name.</param>
/// <param name="Feature">Its feature's number.</param>
/// <param name="FeatureTitle">Its feature's title as it was picked.</param>
/// <param name="State">One of <see cref="CopyStates"/>, never failed or ended.</param>
public sealed record OtherCopy(Guid ProjectId, string Project, int Feature, string FeatureTitle, string State);

/// <summary>A copy's run, as the feature's page offers its log.</summary>
/// <param name="Id">The run, whose log is read through <c>readRunLog</c>.</param>
/// <param name="HasLog">Whether it has lines of its log.</param>
/// <param name="LogPruned">Whether it had a log that was deleted once kept its 90 days.</param>
public sealed record CopyRun(Guid Id, bool HasLog, bool LogPruned);

/// <summary>What a feature's page shows of trying it, the card "Try it", with the feature's story.</summary>
/// <param name="Offered">Whether it can be tried: it has a branch with something on it and is
/// neither merged nor closed. Whether the commit's <c>.devflow/project.json</c> can start it is
/// known only once asked.</param>
/// <param name="Borrows">Whether a copy asked for now would take the place of one of the project's
/// workers, which then finishes its card and waits, since no machine online has room beside them;
/// false also when there is no place at all, which asking says.</param>
/// <param name="First">Whether no copy of the project has been up before, so its first start
/// builds everything.</param>
/// <param name="Copy">The user's newest copy of this feature, whatever its state, null when they
/// never asked for one.</param>
/// <param name="WaitsFor">While that copy waits for the worker whose place it takes, the title of
/// the card or feature that worker is busy with; null otherwise, and while that worker holds no
/// run.</param>
/// <param name="Run">That copy's run, once it was handed out, whose log the page shows; null
/// before.</param>
/// <param name="LogTail">For a copy that failed, the last lines of its run's log, at most
/// <see cref="CopyStore.TailLines"/>, oldest first; empty otherwise.</param>
/// <param name="Other">The user's copy of another feature, not ended, which asking for this one
/// would close; null when they have none.</param>
/// <param name="Behind">How many commits that copy, not ended, is behind its feature's branch as Dev
/// flow last recorded it, once counted on the project's minute; null when it is not behind or that
/// is not counted yet. Starting it again takes the newer one.</param>
public sealed record FeatureTry(
    bool Offered,
    bool Borrows,
    bool First,
    Copy? Copy,
    string? WaitsFor,
    CopyRun? Run,
    IReadOnlyList<string> LogTail,
    OtherCopy? Other,
    int? Behind = null);

public sealed partial class CopyStore
{
    /// <summary>How many of the last lines of a failed copy's log its feature's page shows.</summary>
    public const int TailLines = 20;

    /// <summary>
    /// What the feature <paramref name="number"/> of the project shows of trying it at
    /// <paramref name="now"/>, read inside <paramref name="transaction"/>, which runs as the user;
    /// null when the project has no such feature. Read from what Dev flow stored, never from the code
    /// host, so the page reads it every two seconds while a copy is under way. See "A feature's
    /// page" in devflow/README.md.
    /// </summary>
    public static async Task<FeatureTry?> ForFeature(NpgsqlTransaction transaction, Guid projectId, int number, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var feature = await transaction.Connection!.QuerySingleOrDefaultAsync<PageFeature>(new CommandDefinition(
            $"""
            SELECT features.id AS Id, features.state AS State, features.branch AS Branch, features.branch_base_commit AS Base,
                   {Jobs.JobStore.FeatureHeadOf} AS Head, p.name AS Project, coalesce(ps.worker_memory_gb, @memory) AS Memory,
                   NOT EXISTS (SELECT 1 FROM copies c WHERE c.project_id = features.project_id AND c.up_at IS NOT NULL) AS First
            FROM features
            JOIN projects p ON p.id = features.project_id
            LEFT JOIN project_settings ps ON ps.project_id = features.project_id
            WHERE features.project_id = @projectId AND features.number = @number
            """,
            new { projectId, number, memory = Projects.WorkerMemory.Default },
            transaction,
            cancellationToken: cancellationToken));
        if (feature is null)
        {
            return null;
        }

        var offered = feature is { State: not ("merged" or "closed" or "ignored"), Branch: not null, Base: not null, Head: not null } && feature.Head != feature.Base;
        var borrows = offered && await ChooseAt(transaction, projectId, feature.Project, feature.Memory, now, cancellationToken) is Place.Borrow;

        var copyId = await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            "SELECT id FROM copies WHERE project_id = @projectId AND feature_id = @feature ORDER BY ended_at IS NULL DESC, asked DESC LIMIT 1",
            new { projectId, feature = feature.Id },
            transaction,
            cancellationToken: cancellationToken));
        var copy = copyId is { } id ? await ReadIn(transaction, id, cancellationToken) : null;

        string? waitsFor = null;
        CopyRun? run = null;
        IReadOnlyList<string> tail = [];
        int? behind = null;
        if (copy is not null)
        {
            if (copy.WaitsForPlace)
            {
                waitsFor = await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                    """
                    SELECT coalesce(card.title, f.title)
                    FROM copies c
                    JOIN workers w ON w.project_id = c.project_id AND w.slot_id = c.slot_id
                    JOIN runs r ON r.project_id = w.project_id AND r.worker_id = w.id AND r.finished_at IS NULL
                    LEFT JOIN cards card ON card.project_id = r.project_id AND card.number = r.card_number
                    LEFT JOIN features f ON f.project_id = r.project_id AND f.number = r.feature_number
                    WHERE c.id = @id
                    ORDER BY r.started_at DESC
                    LIMIT 1
                    """,
                    new { id = copy.Id },
                    transaction,
                    cancellationToken: cancellationToken));
            }

            behind = await transaction.Connection!.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                $"""
                SELECT c.newer_by FROM copies c JOIN features ON features.project_id = c.project_id AND features.id = c.feature_id
                WHERE c.id = @id AND c.ended_at IS NULL AND c.newer_by > 0 AND c.newer_commit = {Jobs.JobStore.FeatureHeadOf}
                """,
                new { id = copy.Id },
                transaction,
                cancellationToken: cancellationToken));

            run = await transaction.Connection!.QuerySingleOrDefaultAsync<CopyRun>(new CommandDefinition(
                """
                SELECT r.id AS Id, EXISTS (SELECT 1 FROM run_log_lines l WHERE l.run_id = r.id) AS HasLog, r.log_pruned_at IS NOT NULL AS LogPruned
                FROM runs r WHERE r.copy_id = @id
                """,
                new { id = copy.Id },
                transaction,
                cancellationToken: cancellationToken));
            if (run is not null && copy.State == CopyStates.Failed)
            {
                tail = Tail(await transaction.Connection!.QueryAsync<string>(new CommandDefinition(
                    $"SELECT text FROM (SELECT seq, text FROM run_log_lines WHERE run_id = @id ORDER BY seq DESC LIMIT {TailLines}) last ORDER BY seq",
                    new { id = run.Id },
                    transaction,
                    cancellationToken: cancellationToken)));
            }
        }

        var other = await transaction.Connection!.QuerySingleOrDefaultAsync<OtherCopy>(new CommandDefinition(
            """
            SELECT c.project_id AS ProjectId, p.name AS Project, f.number AS Feature, coalesce(f.picked_title, f.title) AS FeatureTitle, c.state AS State
            FROM copies c
            JOIN projects p ON p.id = c.project_id
            JOIN features f ON f.project_id = c.project_id AND f.id = c.feature_id
            WHERE c.ended_at IS NULL AND NOT (c.project_id = @projectId AND c.feature_id = @feature)
            """,
            new { projectId, feature = feature.Id },
            transaction,
            cancellationToken: cancellationToken));
        return new FeatureTry(offered, borrows, feature.First, copy, waitsFor, run, tail, other, behind);
    }

    /// <summary>The last <see cref="TailLines"/> lines of <paramref name="entries"/>, the log's last
    /// entries oldest first, each of which may hold several lines; blank lines at the end left
    /// out.</summary>
    internal static IReadOnlyList<string> Tail(IEnumerable<string> entries)
    {
        var lines = entries.SelectMany(entry => entry.Split('\n')).Select(line => line.TrimEnd('\r')).ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines.Count > TailLines ? lines[^TailLines..] : lines;
    }

    private sealed record PageFeature(Guid Id, string State, string? Branch, string? Base, string? Head, string Project, int Memory, bool First);
}