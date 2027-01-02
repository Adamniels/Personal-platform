using Dapper;

using Npgsql;

using PlatformData;

namespace Notifications.Sending;

/// <summary>
/// The accounts that have used notifications, <c>recipients</c>: who <c>everyone</c> is, and whose
/// notifications the loop looks at. An account is one from the first time it opens a page of this
/// service, turns on a device or asks for its number of unread, or is sent a notification. See
/// "Who it is for" in notifications/README.md.
/// </summary>
public static class Recipients
{
    /// <summary>Makes <paramref name="user"/> a recipient, in the transaction, which runs as that
    /// user: only the id and when it was first seen, and nothing when it is one already, so doing
    /// it on a GET changes nothing anyone sees.</summary>
    public static Task Record(NpgsqlTransaction transaction, Guid user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "INSERT INTO recipients (user_id, first_seen_at) VALUES (@user, @now) ON CONFLICT (user_id) DO NOTHING",
            new { user, now }, transaction, cancellationToken: cancellationToken));
    }

    /// <summary>Makes <paramref name="user"/> a recipient, in a transaction of its own.</summary>
    public static Task Record(UserDb db, Guid user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.InUserTransaction(user, async transaction =>
        {
            await Record(transaction, user, now, cancellationToken);
            return 0;
        }, cancellationToken);
    }

    /// <summary>Every recipient, read with no user, the one thing the service reads so.</summary>
    public static async Task<IReadOnlyList<Guid>> All(UserDb db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var users = await db.WithoutUser(transaction => transaction.Connection!.QueryAsync<Guid>(new CommandDefinition(
            "SELECT user_id FROM recipients ORDER BY user_id", transaction: transaction, cancellationToken: cancellationToken)), cancellationToken);
        return [.. users];
    }
}