using System.Globalization;

using Dapper;

using DevFlow.Reading;

using PlatformData;

namespace DevFlow.Telling;

/// <summary>
/// The loop that tells the owner what came to wait for him: as it starts and then every
/// <see cref="Interval"/>, it says Dev flow's groups until the service has taken them, lists the
/// users in <c>poll_targets</c>, and for each reads the one list of what waits, the same
/// <see cref="WaitingStore.For"/> Needs you, the menu and Home read, and compares it with
/// <c>told_items</c> by each item's key and group. New, it is remembered with the time; still
/// there <see cref="Settle"/> later and not told, it is sent, then recorded as told; gone, it is
/// forgotten, so it is told again if it comes back. A user's first look records what already
/// waits as told without sending it. Nothing in Dev flow waits for it, and a service that does not
/// answer is tried again at the next look. See "Telling the owner" in devflow/README.md.
/// </summary>
/// <param name="read">The list of what waits for a user, <see cref="WaitingStore.For"/>.</param>
public sealed partial class Teller(
    UserDb database,
    Func<Guid, CancellationToken, Task<WaitingList>> read,
    INotifications service,
    TimeProvider time,
    ILogger<Teller> log) : BackgroundService
{
    /// <summary>How often the loop looks.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>How long something waits before it is told, so what is solved at once never is.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _one = new(1, 1);
    private bool _groupsSaid;
    private bool _failing;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Made first, so the interval runs from the start and a look that takes long delays the
        // next one rather than adding to it.
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            do
            {
                try
                {
                    await Look(stoppingToken);
                }
                catch (Exception failed) when (failed is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    LogLookFailed(log, failed);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public override void Dispose()
    {
        _one.Dispose();
        base.Dispose();
    }

    /// <summary>One look at every user, one look at a time in the process.</summary>
    public async Task Look(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var send = await SayGroups(ct);
            var users = await database.WithoutUser(transaction => transaction.Connection!.QueryAsync<Guid>(new CommandDefinition(
                "SELECT DISTINCT user_id FROM poll_targets ORDER BY user_id",
                transaction: transaction,
                cancellationToken: ct)), ct);
            foreach (var user in users)
            {
                // Once the service has not answered, the rest are only recorded, and sent at the
                // next look, so a look with the service down never waits on it for every user.
                send = await LookAt(user, send, ct) && send;
            }
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>One look at <paramref name="user"/> alone, as a look at every user makes it, for a
    /// browser test in the fake mode.</summary>
    public async Task LookFor(Guid user, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            await LookAt(user, await SayGroups(ct), ct);
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Says the groups unless the service has taken them; whether they are said.</summary>
    private async Task<bool> SayGroups(CancellationToken ct)
    {
        if (_groupsSaid)
        {
            return true;
        }

        var answer = await service.SayGroups(Groups.SourceName, Groups.All, ct);
        if (answer.Kind == AnswerKind.Accepted)
        {
            _groupsSaid = true;
            Worked();
            return true;
        }

        Failed(answer);
        return false;
    }

    /// <summary>Compares what waits for <paramref name="user"/> with what was told, and, with
    /// <paramref name="send"/>, sends what is due; false when the service did not answer.</summary>
    private async Task<bool> LookAt(Guid user, bool send, CancellationToken ct)
    {
        WaitingList list;
        try
        {
            list = await read(user, ct);
        }
        catch (Exception failed) when (failed is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogReadFailed(log, failed);
            return true;
        }

        var items = WaitingItems.Of(list);
        var now = time.GetUtcNow();
        var due = await Record(user, items, now, ct);
        if (!send)
        {
            return true;
        }

        foreach (var (item, id) in due)
        {
            var answer = await service.Send(new Notification(id, item.Group, user, item.Title, item.Body, item.Path), ct);
            switch (answer.Kind)
            {
                case AnswerKind.Accepted:
                    Worked();
                    await Told(user, item, id, ct);
                    break;
                case AnswerKind.Refused:
                    // It would be refused again: recorded as told, so it is not sent every look.
                    LogRefused(log, item.Group, answer.Detail);
                    await Told(user, item, id, ct);
                    break;
                default:
                    Failed(answer);
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// In one transaction as the user: forgets what no longer waits, remembers what is new, as told
    /// on the user's first look, and answers what has waited <see cref="Settle"/> and is not told,
    /// with the id it is sent with.
    /// </summary>
    private Task<List<(WaitingItem Item, string Id)>> Record(Guid user, IReadOnlyList<WaitingItem> items, DateTimeOffset now, CancellationToken ct) =>
        database.InUserTransaction(user, async transaction =>
        {
            var first = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "INSERT INTO told_looks (user_id, first_looked_at) VALUES (@user, @now) ON CONFLICT (user_id) DO NOTHING",
                new { user, now },
                transaction,
                cancellationToken: ct)) == 1;
            var known = (await transaction.Connection!.QueryAsync<KnownRow>(new CommandDefinition(
                """
                SELECT item_key AS Key, item_group AS "Group", notification_id AS Id,
                       (told_at IS NULL AND first_seen_at <= @cutoff) AS Due
                FROM told_items
                """,
                new { cutoff = now - Settle },
                transaction,
                cancellationToken: ct))).ToDictionary(row => (row.Key, row.Group));
            var waiting = items.ToDictionary(item => (item.Key, item.Group));

            var gone = known.Keys.Where(key => !waiting.ContainsKey(key)).ToArray();
            if (gone.Length > 0)
            {
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    DELETE FROM told_items
                    WHERE (item_key, item_group) IN (SELECT * FROM unnest(@keys::text[], @groups::text[]))
                    """,
                    new { keys = gone.Select(key => key.Key).ToArray(), groups = gone.Select(key => key.Group).ToArray() },
                    transaction,
                    cancellationToken: ct));
            }

            var fresh = items.Where(item => !known.ContainsKey((item.Key, item.Group))).ToArray();
            if (fresh.Length > 0)
            {
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO told_items (user_id, item_key, item_group, first_seen_at, notification_id, told_at)
                    SELECT @user, fresh.item_key, fresh.item_group, @now, fresh.notification_id, @toldAt
                    FROM unnest(@keys::text[], @groups::text[], @ids::text[]) AS fresh(item_key, item_group, notification_id)
                    """,
                    new
                    {
                        user,
                        now,
                        toldAt = first ? now : (DateTimeOffset?)null,
                        keys = fresh.Select(item => item.Key).ToArray(),
                        groups = fresh.Select(item => item.Group).ToArray(),
                        ids = fresh.Select(item => NotificationId(item, now)).ToArray(),
                    },
                    transaction,
                    cancellationToken: ct));
            }

            return items
                .Where(item => known.TryGetValue((item.Key, item.Group), out var row) && row.Due)
                .Select(item => (item, known[(item.Key, item.Group)].Id))
                .ToList();
        }, ct);

    private Task<int> Told(Guid user, WaitingItem item, string id, CancellationToken ct) =>
        database.InUserTransaction(user, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE told_items SET told_at = @now
            WHERE item_key = @key AND item_group = @group AND notification_id = @id AND told_at IS NULL
            """,
            new { now = time.GetUtcNow(), key = item.Key, group = item.Group, id },
            transaction,
            cancellationToken: ct)), ct);

    /// <summary>The id an item is sent with: its key, its group and when it was first seen, so the
    /// same thing coming back later is a new notification and a repeat of this one is not.</summary>
    internal static string NotificationId(WaitingItem item, DateTimeOffset firstSeen) =>
        string.Create(CultureInfo.InvariantCulture, $"{item.Key}#{item.Group}@{firstSeen.UtcDateTime:yyyy-MM-ddTHH:mm:ss.ffffff}Z");

    /// <summary>A failure is logged once, until the service answers again.</summary>
    private void Failed(ServiceAnswer answer)
    {
        if (!_failing)
        {
            _failing = true;
            LogUnavailable(log, answer.Detail);
        }
    }

    private void Worked()
    {
        if (_failing)
        {
            _failing = false;
            LogAnswersAgain(log);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The notification service did not take what Dev flow told it ({Detail}); it is sent again at the next look")]
    private static partial void LogUnavailable(ILogger logger, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "The notification service answers again")]
    private static partial void LogAnswersAgain(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The notification service refused a notification in the group {Group} ({Detail}); it is not sent again")]
    private static partial void LogRefused(ILogger logger, string group, string detail);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading what waits for a user to tell failed; the loop tries again at its next look")]
    private static partial void LogReadFailed(ILogger logger, Exception failed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A look at what to tell failed; the loop tries again at its next look")]
    private static partial void LogLookFailed(ILogger logger, Exception failed);

    private sealed record KnownRow(string Key, string Group, string Id, bool Due);
}