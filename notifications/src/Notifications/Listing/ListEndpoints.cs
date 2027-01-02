using Dapper;

using Microsoft.AspNetCore.Http.HttpResults;

using Notifications.Api;
using Notifications.Sending;

using Npgsql;

using PlatformData;

namespace Notifications.Listing;

/// <summary>A notification in the owner's list: one that was sent to him, in the last
/// <see cref="Sender.Kept"/>.</summary>
/// <param name="Path">Where a press leads, a path on the platform.</param>
/// <param name="SourceName">The name the source gives itself, such as "Dev flow".</param>
/// <param name="GroupName">The name of its group, such as "Something stopped"; its key when the
/// source no longer offers the group.</param>
/// <param name="SentAt">When it was sent, which is when it came into the list.</param>
/// <param name="ReadAt">When he read it, by opening the list that showed it or opening it; null
/// while it is new.</param>
public sealed record ListedNotification(
    Guid Id, string Title, string Body, string Path, string SourceName, string GroupName, DateTime SentAt, DateTime? ReadAt);

/// <summary>A page of the list, newest first.</summary>
/// <param name="More">Whether older ones follow, asked for with <c>before</c> the last one.</param>
public sealed record ListPage(ListedNotification[] Notifications, bool More);

/// <summary>Marks read all the list showed, up to the newest it showed.</summary>
/// <param name="UpTo">The id of the newest notification shown.</param>
public sealed record ReadInput(string? UpTo);

/// <summary>How many in the list are new.</summary>
public sealed record UnreadCount(int Unread);

/// <summary>
/// <c>/notifications/api/notifications</c> and <c>/notifications/api/unread</c>: the owner's list
/// of what he was told, marking it read, and how many are new. A <c>GET</c> changes nothing but
/// the account becoming a recipient; marking read is only ever a <c>POST</c>, behind the
/// <c>Origin</c> check. See "The list" in notifications/README.md.
/// </summary>
public static class ListEndpoints
{
    /// <summary>How many one page of the list holds.</summary>
    public const int PageSize = 50;

    /// <summary>The page a device's notification opens, which marks it read and goes on to its
    /// path, see <see cref="OpenAddress"/>.</summary>
    public const string OpenPrefix = "/notifications/open/";

    private const int PathLength = 2000;

    // A row as listed. The columns are in the order of ListedNotification's parameters, which
    // Dapper matches them by. A group its source no longer offers is named by its key, under the
    // name the source gives its other groups.
    private const string Select = """
        SELECT n.id AS Id, n.title AS Title, n.body AS Body, n.path AS Path,
               coalesce(g.source_name, (SELECT min(o.source_name) FROM groups o WHERE o.source = n.source), n.source) AS SourceName,
               coalesce(g.name, n.group_key) AS GroupName,
               n.settled_at AS SentAt, n.read_at AS ReadAt
        FROM notifications n
        LEFT JOIN groups g ON g.source = n.source AND g.key = n.group_key
        """;

    // In the list: sent, and within the time one is kept.
    private const string Listed = "n.state = 'sent' AND n.settled_at >= @since";

    /// <summary>
    /// Where a press on a device's notification leads: <see cref="OpenPrefix"/> and its id, which
    /// marks it read and goes on to its path, with the path beside it, so the page goes on there
    /// even when marking it fails. A path so long that the address would be longer than a path may
    /// be is left out, and the page then goes on to the path the service answers.
    /// </summary>
    public static string OpenAddress(Guid id, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var open = $"{OpenPrefix}{id}";
        var withPath = $"{open}?path={Uri.EscapeDataString(path)}";
        return withPath.Length <= PathLength ? withPath : open;
    }

    public static IEndpointRouteBuilder MapList(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var list = routes.MapGroup("/notifications/api/notifications");

        list.MapGet("", List)
            .UserRoute("listNotifications", "The user's list of notifications",
                $"What was sent to the user in the last 30 days, newest first, {PageSize} at a time; with before, the id of the last one shown, those older than it. Reading it marks nothing. 422 for a before that is not in the list.",
                StatusCodes.Status422UnprocessableEntity);

        list.MapPost("/read", MarkShown)
            .UserRoute("markNotificationsRead", "Mark read what the list showed",
                "Each one up to up_to, the id of the newest shown, and none that came after it. One read already keeps its time. 204; 404 for an up_to the user does not have, 422 without one.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity)
            .Produces(StatusCodes.Status204NoContent);

        list.MapPost("/{id:guid}/read", MarkOne)
            .UserRoute("markNotificationRead", "Mark one notification read, as opening it does",
                "The notification, with its path to go on to. One read already keeps its time. 404 for one the user does not have, another user's and one still waiting included.",
                StatusCodes.Status404NotFound);

        routes.MapGet("/notifications/api/unread", CountUnread)
            .UserRoute("countUnread", "How many of the user's notifications are new",
                "Those in the list not read yet. Asking makes the account a recipient, the one state a GET of this service changes.");

        return routes;
    }

    private static DateTimeOffset Since(TimeProvider time) => time.GetUtcNow() - Sender.Kept;

    private static async Task<Results<Ok<ListPage>, ProblemHttpResult>> List(
        string? before, HttpContext context, UserDb db, TimeProvider time, CancellationToken cancellationToken)
    {
        Guid? after = null;
        if (before is not null)
        {
            if (!Guid.TryParseExact(before, "D", out var parsed))
            {
                return NotInTheList();
            }

            after = parsed;
        }

        var since = Since(time);
        var rows = await db.InUserTransaction(context.UserId(), async transaction =>
        {
            DateTime? beforeAt = null;
            if (after is { } cursor)
            {
                beforeAt = await SentAt(transaction, cursor, since, cancellationToken);
                if (beforeAt is null)
                {
                    return null;
                }
            }

            var older = beforeAt is null ? "" : " AND (n.settled_at, n.id) < (@beforeAt, @cursor)";
            return (await transaction.Connection!.QueryAsync<ListedNotification>(new CommandDefinition(
                $"{Select} WHERE {Listed}{older} ORDER BY n.settled_at DESC, n.id DESC LIMIT @limit",
                new { since, beforeAt, cursor = after, limit = PageSize + 1 }, transaction, cancellationToken: cancellationToken))).ToList();
        }, cancellationToken);
        if (rows is null)
        {
            return NotInTheList();
        }

        return TypedResults.Ok(new ListPage([.. rows.Take(PageSize)], rows.Count > PageSize));
    }

    private static ProblemHttpResult NotInTheList() =>
        Problems.Invalid(new Dictionary<string, string>(StringComparer.Ordinal) { ["before"] = "must be the id of a notification in the list" });

    /// <summary>When the user's notification <paramref name="id"/> was sent, or null when it is
    /// not in the list.</summary>
    private static Task<DateTime?> SentAt(NpgsqlTransaction transaction, Guid id, DateTimeOffset since, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<DateTime?>(new CommandDefinition(
            $"SELECT n.settled_at FROM notifications n WHERE n.id = @id AND {Listed}",
            new { id, since }, transaction, cancellationToken: cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> MarkShown(
        ReadInput input, HttpContext context, UserDb db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(input.UpTo, "D", out var upTo))
        {
            return Problems.Invalid(new Dictionary<string, string>(StringComparer.Ordinal) { ["up_to"] = "must be the id of the newest notification shown" });
        }

        var now = time.GetUtcNow();
        var since = Since(time);
        var found = await db.InUserTransaction(context.UserId(), async transaction =>
        {
            var sentAt = await SentAt(transaction, upTo, since, cancellationToken);
            if (sentAt is null)
            {
                return false;
            }

            // In the order the list shows them, so one that came after the page was read, newer
            // than the newest it showed, stays new.
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE notifications n SET read_at = @now
                WHERE n.state = 'sent' AND n.read_at IS NULL AND (n.settled_at, n.id) <= (@sentAt, @upTo)
                """,
                new { now, sentAt, upTo }, transaction, cancellationToken: cancellationToken));
            return true;
        }, cancellationToken);
        return found ? TypedResults.NoContent() : Problems.NotFound("the notification");
    }

    private static async Task<Results<Ok<ListedNotification>, ProblemHttpResult>> MarkOne(
        Guid id, HttpContext context, UserDb db, TimeProvider time, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var since = Since(time);
        var row = await db.InUserTransaction(context.UserId(), async transaction =>
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                $"UPDATE notifications n SET read_at = @now WHERE n.id = @id AND n.read_at IS NULL AND {Listed}",
                new { id, now, since }, transaction, cancellationToken: cancellationToken));
            return await transaction.Connection!.QuerySingleOrDefaultAsync<ListedNotification>(new CommandDefinition(
                $"{Select} WHERE n.id = @id AND {Listed}",
                new { id, since }, transaction, cancellationToken: cancellationToken));
        }, cancellationToken);
        return row is null ? Problems.NotFound("the notification") : TypedResults.Ok(row);
    }

    private static async Task<Ok<UnreadCount>> CountUnread(
        HttpContext context, UserDb db, TimeProvider time, CancellationToken cancellationToken)
    {
        var user = context.UserId();
        var since = Since(time);
        var unread = await db.InUserTransaction(user, async transaction =>
        {
            // Asking makes the account a recipient, see "Who it is for" in
            // notifications/README.md: an insert of its own id, nothing when it is one already.
            await Recipients.Record(transaction, user, time.GetUtcNow(), cancellationToken);
            return await transaction.Connection!.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT count(*)::int FROM notifications n WHERE {Listed} AND n.read_at IS NULL",
                new { since }, transaction, cancellationToken: cancellationToken));
        }, cancellationToken);
        return TypedResults.Ok(new UnreadCount(unread));
    }
}