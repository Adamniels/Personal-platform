using Dapper;

using PlatformData;

namespace DevFlow.Copies;

/// <summary>
/// A copy closes by itself, on its project's minute, so none stays up forgotten: once its time is
/// up, two hours after it was up unless more was given; once its feature is merged or closed; and
/// when it waited more than two hours for its place. Each end gives its place back in the same
/// transaction. Disconnecting its project takes the copy with it, and removing its machine ends it,
/// see <see cref="MachineGone"/>. See "Trying a feature" in devflow/README.md.
/// </summary>
public sealed partial class CopyStore
{
    /// <summary>How long a copy may wait for its place before it is ended.</summary>
    public static readonly TimeSpan WaitsAtMost = TimeSpan.FromHours(2);

    /// <summary>Why a copy ends when its time is up.</summary>
    public const string TimeUp = "Its time was up, so it closed by itself";

    /// <summary>Why a copy ends when its feature was merged.</summary>
    public const string FeatureMerged = "Its feature was merged, so it closed";

    /// <summary>Why a copy ends when its feature was closed.</summary>
    public const string FeatureClosed = "Its feature was closed, so it closed";

    /// <summary>Why a copy ends when it waited too long for its place.</summary>
    public const string WaitedTooLong = "It waited more than two hours for a place, so it was ended";

    /// <summary>The copies of the project to end at <c>@now</c>, each with why, the first that
    /// applies: its feature merged, or closed, its time up, or more than <see cref="WaitsAtMost"/>
    /// waiting for its place.</summary>
    private const string DueSql = """
        SELECT c.id AS Id,
               CASE WHEN f.state = 'merged' THEN @merged
                    WHEN f.state IN ('closed', 'ignored') THEN @closed
                    WHEN c.close_at IS NOT NULL AND c.close_at <= @now THEN @timeUp
                    ELSE @waited END AS Why
        FROM copies c JOIN features f ON f.project_id = c.project_id AND f.id = c.feature_id
        WHERE c.project_id = @projectId AND c.ended_at IS NULL
          AND (f.state IN ('merged', 'closed', 'ignored')
               OR (c.close_at IS NOT NULL AND c.close_at <= @now)
               OR (c.state = 'waiting' AND c.asked_at <= @waitedSince))
        ORDER BY c.asked
        """;

    /// <summary>
    /// Ends each copy of the user's project whose time is up, whose feature was merged or closed,
    /// or that waited more than <see cref="WaitsAtMost"/> for its place, at
    /// <paramref name="now"/>, saying why, and gives its place back; through the door as the user.
    /// Asks nothing of the code host, so it runs on the project's minute whether or not that answers.
    /// Looks first without a lock, so a minute with nothing to end takes none. How many ended.
    /// </summary>
    public static async Task<int> EndDue(UserDb database, Guid userId, Guid projectId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var at = now.AddTicks(-(now.Ticks % 10));
        var args = new
        {
            projectId,
            now = at,
            waitedSince = at - WaitsAtMost,
            merged = FeatureMerged,
            closed = FeatureClosed,
            timeUp = TimeUp,
            waited = WaitedTooLong,
        };
        var any = await database.InUserTransaction(userId, async transaction => (await transaction.Connection!.QueryAsync<Due>(new CommandDefinition(
            DueSql, args, transaction, cancellationToken: cancellationToken))).Any(), cancellationToken);
        if (!any)
        {
            return 0;
        }

        return await database.InUserTransaction(userId, async transaction =>
        {
            await LockAll(transaction, cancellationToken);
            var due = (await transaction.Connection!.QueryAsync<Due>(new CommandDefinition(
                DueSql, args, transaction, cancellationToken: cancellationToken))).ToList();
            foreach (var copy in due)
            {
                await EndIn(transaction, copy.Id, projectId, CopyStates.Ended, copy.Why, at, cancellationToken);
            }

            return due.Count;
        }, cancellationToken);
    }

    private sealed record Due(Guid Id, string Why);
}