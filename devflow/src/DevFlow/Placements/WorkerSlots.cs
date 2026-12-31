using Dapper;

using Npgsql;

namespace DevFlow.Placements;

/// <summary>
/// A project's slots, the place of one worker each, brought up to date with what it wants. With a
/// recipe, a placement of N on a machine wants worker slots 1 to N there. Without one, no valid
/// <c>.devflow/</c> on its default branch and so no <c>recipe_version</c>, it wants one setup slot,
/// number 1, on its first placed machine by when it was placed, and no worker slot; a placement of
/// 0 is no placed machine. While a trial of it has not ended, it also wants one trial slot, number
/// 1, on that same machine, see <see cref="Trials.TrialStore"/>. While a copy of one of its
/// features has not ended, it wants one try slot, number 1, on the copy's machine once its place
/// is free: at once where there was room beside the workers, and once the worker slot it borrows is
/// gone from its machine otherwise; that worker slot is not wanted while it is lent, see
/// <see cref="Copies.CopyStore"/>. A project placed nowhere wants nothing. A slot that is not wanted is kept,
/// wanted false, until its machine reports it gone, so a card under way on it is never cut off, and
/// a slot is the same row when its number is wanted again. Every change that moves what is wanted
/// calls <see cref="Sync"/> in its own transaction: a placement, the recipe found or lost, a
/// machine removed. See "Workers" in devflow/README.md.
/// </summary>
public static class WorkerSlots
{
    /// <summary>A worker slot, one of a placement's workers.</summary>
    public const string Worker = "worker";

    /// <summary>The setup slot, the one worker of a project with no recipe, which sets it up.</summary>
    public const string Setup = "setup";

    /// <summary>The trial slot, whose worker is built from the recipe at a trial's commit and runs
    /// that commit's one check.</summary>
    public const string Trial = "trial";

    /// <summary>The try slot, the place of a copy of a feature, see <see cref="Copies.CopyStore"/>.</summary>
    public const string Try = "try";

    /// <summary>The copy not ended that borrows slot <c>s</c>, as SQL for a lateral join: a worker
    /// slot lent to it, which is not wanted while it is lent and is kept, so its worker's state
    /// says it, until the copy ends and it is wanted again by its placement, or not. Its
    /// <c>feature_title</c> and <c>close_at</c>.</summary>
    public const string LentSql = """
        (SELECT coalesce(lf.picked_title, lf.title) AS feature_title, lc.close_at
         FROM copies lc JOIN features lf ON lf.project_id = lc.project_id AND lf.id = lc.feature_id
         WHERE lc.slot_id = s.id AND lc.ended_at IS NULL)
        """;

    /// <summary>Whether project <c>p</c> is placed on a machine with at least one worker, as SQL;
    /// without, its setup step and its Workers card say to choose where its workers run.</summary>
    public const string PlacedSql = "EXISTS (SELECT 1 FROM worker_placements pl WHERE pl.project_id = p.id AND pl.workers > 0)";

    /// <summary>Whether the worker <paramref name="worker"/> takes its project's work by the rule,
    /// as SQL: one of a worker or setup slot, or of none. A trial's worker and a copy's are handed
    /// their own one run and nothing else, see <c>Jobs.Dispatcher.Next</c>, so the rule never counts
    /// them as the project's workers.</summary>
    public static string TakesWorkSql(string worker) =>
        $"NOT EXISTS (SELECT 1 FROM worker_slots ks WHERE ks.id = {worker}.slot_id AND ks.kind IN ('{Trial}', '{Try}'))";

    /// <summary>
    /// Takes the project's row for the rest of <paramref name="transaction"/>, so two changes to
    /// what it wants follow one another, and each sees what the last committed. Every caller takes
    /// it before it touches a placement, so two never wait on each other the other way round.
    /// False when the user has no such project.
    /// </summary>
    public static async Task<bool> Lock(NpgsqlTransaction transaction, Guid projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            "SELECT id FROM projects WHERE id = @projectId FOR NO KEY UPDATE",
            new { projectId },
            transaction,
            cancellationToken: cancellationToken)) is not null;
    }

    /// <summary>
    /// Brings the project's slots up to date with its placements and its recipe, inside
    /// <paramref name="transaction"/>, which runs as the project's user and holds its row from
    /// <see cref="Lock"/> or an update of it: each wanted slot made or marked wanted, and every
    /// other marked not wanted.
    /// </summary>
    public static async Task Sync(NpgsqlTransaction transaction, Guid projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            INSERT INTO worker_slots (id, project_id, machine_id, user_id, kind, number, wanted)
            SELECT uuidv7(), want.project_id, want.machine_id, want.user_id, want.kind, want.number, true
            FROM ({WantedSql}) want
            ON CONFLICT (project_id, machine_id, kind, number) DO UPDATE SET wanted = true WHERE worker_slots.wanted IS NOT TRUE
            """,
            new { projectId },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            $"""
            UPDATE worker_slots s SET wanted = false
            WHERE s.project_id = @projectId AND s.wanted
              AND NOT EXISTS (SELECT 1 FROM ({WantedSql}) want WHERE want.machine_id = s.machine_id AND want.kind = s.kind AND want.number = s.number)
            """,
            new { projectId },
            transaction,
            cancellationToken: cancellationToken));
    }

    /// <summary>The slots project <c>@projectId</c> wants, as SQL: a row each with its
    /// <c>project_id</c>, <c>machine_id</c>, <c>user_id</c>, <c>kind</c> and <c>number</c>.</summary>
    private const string WantedSql = $"""
        SELECT pl.project_id, pl.machine_id, pl.user_id, '{Worker}' AS kind, n AS number
        FROM worker_placements pl JOIN projects p ON p.id = pl.project_id
        CROSS JOIN LATERAL generate_series(1, pl.workers) n
        WHERE pl.project_id = @projectId AND p.recipe_version IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM copies c JOIN worker_slots ls ON ls.id = c.slot_id
                          WHERE c.project_id = @projectId AND c.ended_at IS NULL
                            AND ls.machine_id = pl.machine_id AND ls.kind = '{Worker}' AND ls.number = n)
        UNION ALL
        (SELECT pl.project_id, pl.machine_id, pl.user_id, '{Setup}' AS kind, 1 AS number
         FROM worker_placements pl JOIN projects p ON p.id = pl.project_id
         WHERE pl.project_id = @projectId AND p.recipe_version IS NULL AND pl.workers > 0
         ORDER BY pl.placed_at, pl.machine_id
         LIMIT 1)
        UNION ALL
        (SELECT pl.project_id, pl.machine_id, pl.user_id, '{Trial}' AS kind, 1 AS number
         FROM worker_placements pl
         WHERE pl.project_id = @projectId AND pl.workers > 0
           AND EXISTS (SELECT 1 FROM recipe_trials t WHERE t.project_id = @projectId AND t.ended_at IS NULL)
         ORDER BY pl.placed_at, pl.machine_id
         LIMIT 1)
        UNION ALL
        SELECT c.project_id, c.machine_id, c.user_id, '{Try}' AS kind, 1 AS number
        FROM copies c
        WHERE c.project_id = @projectId AND c.ended_at IS NULL AND c.machine_id IS NOT NULL
          AND (c.slot_id IS NULL OR c.place_free_at IS NOT NULL)
        """;
}