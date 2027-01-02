using System.Globalization;
using System.Text.RegularExpressions;

using Dapper;

using Microsoft.AspNetCore.Http.HttpResults;

using Notifications.Api;
using Notifications.Sending;

using PlatformData;

namespace Notifications.Sources;

/// <summary>A notification as a source sends it.</summary>
/// <param name="Id">Chosen by the source, at most 200 characters: the same id twice is one
/// notification, so sending again after a failed request is safe.</param>
/// <param name="Group">One of the source's groups, by its key.</param>
/// <param name="To">A user's id, or <c>everyone</c>, every account that has used notifications,
/// which only the backup and the release program may send to.</param>
/// <param name="Title">Plain text, at most 120 characters.</param>
/// <param name="Body">Plain text, at most 300 characters.</param>
/// <param name="Path">Where a press leads, a path on the platform beginning with exactly one
/// <c>/</c>.</param>
/// <param name="SendAt">When to send it, RFC 3339 with an offset, at most a year away; now when
/// left out, and at once when it has passed.</param>
/// <param name="Slot">At most one waiting notification of the source's is in a slot: a new one in
/// it replaces the one waiting, and one already sent is left as it was.</param>
public sealed record NotificationInput(string? Id, string? Group, string? To, string? Title, string? Body, string? Path, string? SendAt, string? Slot);

/// <summary>
/// <c>POST /notifications/api/source/notifications</c>, a source sends a notification, now or at a
/// time, and <c>DELETE /notifications/api/source/waiting/{slot}</c>, it takes back the one waiting
/// in a slot. A source reaches only its own: every query names it. See "How a feature sends a
/// notification" in notifications/README.md.
/// </summary>
public static partial class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapSourceNotifications(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        routes.MapPost($"{SourceAuthentication.RoutePrefix}/notifications", Accept)
            .SourceRoute("sendNotification", "A source sends a notification",
                "Now, or at send_at. 202 when accepted, also for an id the source has sent before, which changes nothing. A new one in a slot replaces the one waiting there. Whether the owner wants its group is judged when it is due. 403 for everyone from a source that may not send to everyone, 422 naming each field that breaks a rule.",
                StatusCodes.Status202Accepted,
                StatusCodes.Status403Forbidden, StatusCodes.Status422UnprocessableEntity);

        routes.MapDelete($"{SourceAuthentication.RoutePrefix}/waiting/{{slot}}", Withdraw)
            .SourceRoute("withdrawNotification", "A source takes back the notification waiting in a slot",
                "For to, a user's id or everyone. 204 whether or not anything waited; one already sent is left as it was. 403 for everyone from a source that may not send to everyone, 422 naming each field that breaks a rule.",
                StatusCodes.Status204NoContent,
                StatusCodes.Status403Forbidden, StatusCodes.Status422UnprocessableEntity);
        return routes;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex Rfc3339();

    /// <summary>Who <paramref name="to"/> names, a user or everyone, or why it is refused.</summary>
    private static (Guid? User, string? Refused) Recipient(string? to) => to switch
    {
        null or "" => (null, "is required"),
        Rules.Everyone => (null, null),
        _ when Guid.TryParseExact(to, "D", out var user) && user != Guid.Empty => (user, null),
        _ => (null, "must be a user's id or everyone"),
    };

    private const string EveryoneRefused = "only the platform's own sources, the backup and the release program, send to everyone";

    private static async Task<Results<Accepted, ProblemHttpResult>> Accept(
        NotificationInput input, HttpContext context, UserDb db, TimeProvider time, SendSignal signal, CancellationToken cancellationToken)
    {
        var source = context.Source();
        var now = time.GetUtcNow();
        var broken = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Rules.Text(input.Id, Rules.IdLength) is { } id)
        {
            broken["id"] = id;
        }

        var group = Rules.GroupKey(input.Group);
        if (group is not null)
        {
            broken["group"] = group;
        }

        var (user, to) = Recipient(input.To);
        if (to is not null)
        {
            broken["to"] = to;
        }

        if (Rules.Text(input.Title, Rules.TitleLength) is { } title)
        {
            broken["title"] = title;
        }

        if (Rules.Text(input.Body, Rules.BodyLength) is { } body)
        {
            broken["body"] = body;
        }

        if (Rules.Path(input.Path) is { } path)
        {
            broken["path"] = path;
        }

        var sendAt = now;
        if (input.SendAt is { } text)
        {
            if (!Rfc3339().IsMatch(text) || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out sendAt))
            {
                broken["send_at"] = "must be a time in RFC 3339 with an offset, such as 2027-01-02T08:00:00Z";
            }
            else if (sendAt > now + Rules.Ahead)
            {
                broken["send_at"] = "must be at most a year away";
            }
        }

        if (input.Slot is not null && Rules.Text(input.Slot, Rules.SlotLength) is { } slot)
        {
            broken["slot"] = slot;
        }

        if (group is null && !await IsOffered(db, source.Name, input.Group!, cancellationToken))
        {
            broken["group"] = "is not one of the source's groups: say it with PUT /notifications/api/source/groups first";
        }

        if (broken.Count > 0)
        {
            return Problems.Invalid(broken);
        }

        if (user is null && !source.MaySendToEveryone)
        {
            return Problems.Forbidden(EveryoneRefused);
        }

        var users = user is { } one ? [one] : await Recipients.All(db, cancellationToken);
        foreach (var recipient in users)
        {
            await db.InUserTransaction(recipient, async transaction =>
            {
                // A notification to a user who is not a recipient yet makes them one.
                await Recipients.Record(transaction, recipient, now, cancellationToken);
                // One source's notifications to one user are accepted one at a time, so the same id
                // sent twice at once is still one, and a slot never holds two waiting.
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    "SELECT pg_advisory_xact_lock(hashtextextended('notifications.accept.' || @user || '.' || @source, 0))",
                    new { user = recipient.ToString("D"), source = source.Name }, transaction, cancellationToken: cancellationToken));
                var known = await transaction.Connection!.ExecuteScalarAsync<bool>(new CommandDefinition(
                    "SELECT EXISTS (SELECT FROM notifications WHERE source = @source AND source_id = @id)",
                    new { source = source.Name, id = input.Id }, transaction, cancellationToken: cancellationToken));
                if (known)
                {
                    return 0;
                }

                if (input.Slot is not null)
                {
                    await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                        "UPDATE notifications SET state = 'replaced', settled_at = @now WHERE source = @source AND slot = @slot AND state = 'waiting'",
                        new { source = source.Name, slot = input.Slot, now }, transaction, cancellationToken: cancellationToken));
                }

                return await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO notifications (user_id, id, source, source_id, group_key, title, body, path, slot, send_at, accepted_at, state)
                    VALUES (@user, @row, @source, @id, @group, @title, @body, @path, @slot, @sendAt, @now, 'waiting')
                    """,
                    new
                    {
                        user = recipient,
                        row = Guid.CreateVersion7(now),
                        source = source.Name,
                        id = input.Id,
                        group = input.Group,
                        title = input.Title,
                        body = input.Body,
                        path = input.Path,
                        slot = input.Slot,
                        sendAt,
                        now,
                    }, transaction, cancellationToken: cancellationToken));
            }, cancellationToken);
        }

        if (sendAt <= now)
        {
            signal.Wake();
        }

        return TypedResults.Accepted((string?)null);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Withdraw(
        string slot, string? to, HttpContext context, UserDb db, TimeProvider time, CancellationToken cancellationToken)
    {
        var source = context.Source();
        var broken = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Rules.Text(slot, Rules.SlotLength) is { } refused)
        {
            broken["slot"] = refused;
        }

        var (user, wrong) = Recipient(to);
        if (wrong is not null)
        {
            broken["to"] = wrong;
        }

        if (broken.Count > 0)
        {
            return Problems.Invalid(broken);
        }

        if (user is null && !source.MaySendToEveryone)
        {
            return Problems.Forbidden(EveryoneRefused);
        }

        var now = time.GetUtcNow();
        var users = user is { } one ? [one] : await Recipients.All(db, cancellationToken);
        foreach (var recipient in users)
        {
            await db.InUserTransaction(recipient, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE notifications SET state = 'withdrawn', settled_at = @now WHERE source = @source AND slot = @slot AND state = 'waiting'",
                new { source = source.Name, slot, now }, transaction, cancellationToken: cancellationToken)), cancellationToken);
        }

        return TypedResults.NoContent();
    }

    /// <summary>Whether <paramref name="group"/> is one of <paramref name="source"/>'s, as it last
    /// said them.</summary>
    private static Task<bool> IsOffered(UserDb db, string source, string group, CancellationToken cancellationToken) =>
        db.WithoutUser(transaction => transaction.Connection!.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT FROM groups WHERE source = @source AND key = @group)",
            new { source, group }, transaction, cancellationToken: cancellationToken)), cancellationToken);
}