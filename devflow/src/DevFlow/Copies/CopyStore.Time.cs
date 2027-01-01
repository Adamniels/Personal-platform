using Dapper;

namespace DevFlow.Copies;

/// <summary>What asking for more time came to.</summary>
public abstract record MoreTimeGiven
{
    private MoreTimeGiven()
    {
    }

    /// <summary>Its end moved, as <paramref name="Copy"/> now says.</summary>
    public sealed record Given(Copy Copy) : MoreTimeGiven;

    /// <summary>The user has no copy that has not ended.</summary>
    public sealed record NoCopy : MoreTimeGiven;

    /// <summary>It is not up, so it has no end to move yet.</summary>
    public sealed record NotUp : MoreTimeGiven;

    /// <summary>It closes already at the latest it may, <see cref="CopyStore.LastsAtMost"/> after it
    /// was up.</summary>
    public sealed record AtMost : MoreTimeGiven;
}

public sealed partial class CopyStore
{
    /// <summary>
    /// "Keep it two more hours": the user's copy that is up closes <see cref="MoreTime"/> later than
    /// it was to, and never later than <see cref="LastsAtMost"/> after it was up. Under the user's
    /// projects, as every change to a copy is, so it never crosses the minute that ends it.
    /// </summary>
    public async Task<MoreTimeGiven> GiveMoreTime(Guid userId, CancellationToken cancellationToken) =>
        await database.InUserTransaction<MoreTimeGiven>(userId, async transaction =>
        {
            await LockAll(transaction, cancellationToken);
            var copy = await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid Id, string State, DateTime? UpAt, DateTime? CloseAt)?>(new CommandDefinition(
                "SELECT id, state, up_at, close_at FROM copies WHERE ended_at IS NULL",
                transaction: transaction,
                cancellationToken: cancellationToken));
            if (copy is not { } found)
            {
                return new MoreTimeGiven.NoCopy();
            }

            if (found is not { State: CopyStates.Up, UpAt: { } upAt, CloseAt: { } closeAt })
            {
                return new MoreTimeGiven.NotUp();
            }

            var latest = upAt + LastsAtMost;
            if (closeAt >= latest)
            {
                return new MoreTimeGiven.AtMost();
            }

            var later = closeAt + MoreTime;
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE copies SET close_at = @closeAt WHERE id = @id",
                new { found.Id, closeAt = new DateTimeOffset(later < latest ? later : latest, TimeSpan.Zero) },
                transaction,
                cancellationToken: cancellationToken));
            return new MoreTimeGiven.Given((await ReadIn(transaction, found.Id, cancellationToken))!);
        }, cancellationToken);
}