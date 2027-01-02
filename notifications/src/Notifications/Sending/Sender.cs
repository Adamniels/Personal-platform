using Dapper;

using Notifications.Push;

using PlatformData;

namespace Notifications.Sending;

/// <summary>
/// What the loop does each time it looks, <see cref="RunOnce"/>: for every recipient, the one
/// thing it reads with no user, and then as that user through the door, each waiting notification
/// whose time has come is sent, when the owner wants its group, or set aside, when he does not,
/// and each delivery due is sent to its device, a failed one tried again after
/// <see cref="Retries"/> and then hourly until a day has passed. Notifications older than
/// <see cref="Kept"/> are removed once a day. Two loops at once, in two processes, send a
/// notification to a device once: each takes a row with <c>FOR UPDATE SKIP LOCKED</c>, and a
/// delivery is moved on by <see cref="Lease"/> before it is sent. A crash between sending and
/// recording can send one twice; its id is the device's <c>tag</c>, so the device shows one. See
/// "Sending" in notifications/README.md.
/// </summary>
public sealed partial class Sender(UserDb db, IPushSender push, TimeProvider time, ILogger<Sender> log) : IDisposable
{
    /// <summary>How often the loop looks, besides when something is accepted for now.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    /// <summary>How long after each failure a delivery is tried again; after the last, hourly.</summary>
    public static readonly IReadOnlyList<TimeSpan> Retries =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    /// <summary>How long a delivery is tried for, from when it was made, before it is given up.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(1);

    /// <summary>How far a delivery taken to be sent is moved on, longer than a send may take, so
    /// another loop leaves it and one that stopped half way has it tried again.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    /// <summary>How long a notification is kept once it is settled, with its deliveries.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    private static readonly TimeSpan PruneEvery = TimeSpan.FromDays(1);

    // How many users are looked at at once, each holding a connection while it is, and how many
    // sends to push services are open at once for one user.
    private const int UsersAtOnce = 4;
    private const int SendsAtOnce = 8;
    private const int Batch = 100;

    // How many deliveries one transaction takes: at SendsAtOnce a time, each ending within the
    // push client's 10 seconds, the last is sent within 60 seconds, well inside the lease.
    private const int DeliveryBatch = 48;
    private const int ErrorLength = 500;

    private readonly SemaphoreSlim _once = new(1, 1);
    private DateTimeOffset? _prunedAt;

    /// <summary>The wait after the <paramref name="attempts"/>th failure.</summary>
    public static TimeSpan Retry(int attempts) => Retries[Math.Clamp(attempts, 1, Retries.Count) - 1];

    /// <summary>
    /// Looks once at every recipient's notifications. One call at a time in a process: a second
    /// waits for the first, so the loop and a test calling it never overlap. A user whose work
    /// fails is logged and looked at again next time; the others go on.
    /// </summary>
    public async Task RunOnce(CancellationToken cancellationToken)
    {
        await _once.WaitAsync(cancellationToken);
        try
        {
            var users = await Recipients.All(db, cancellationToken);
            var now = time.GetUtcNow();
            var prune = _prunedAt is not { } pruned || now - pruned >= PruneEvery;
            await Parallel.ForEachAsync(
                users,
                new ParallelOptions { MaxDegreeOfParallelism = UsersAtOnce, CancellationToken = cancellationToken },
                async (user, token) =>
                {
                    try
                    {
                        await Settle(user, token);
                        await Deliver(user, token);
                        if (prune)
                        {
                            await Prune(user, token);
                        }
                    }
                    catch (Exception failed) when (failed is not OperationCanceledException || !token.IsCancellationRequested)
                    {
                        LogUserFailed(log, user, failed);
                    }
                });
            if (prune)
            {
                _prunedAt = now;
            }
        }
        finally
        {
            _once.Release();
        }
    }

    private sealed record Due(Guid Id, bool On);

    /// <summary>Each waiting notification whose time has come: sent, with a delivery for each
    /// device that is on, when its group is on, judged now; otherwise set aside as off, so it is
    /// neither sent nor listed. A group the source no longer offers is off.</summary>
    private async Task Settle(Guid user, CancellationToken cancellationToken)
    {
        int count;
        do
        {
            var now = time.GetUtcNow();
            count = await db.InUserTransaction(user, async transaction =>
            {
                var due = (await transaction.Connection!.QueryAsync<Due>(new CommandDefinition(
                    """
                    WITH due AS (
                        SELECT id, source, group_key, send_at FROM notifications
                        WHERE state = 'waiting' AND send_at <= @now
                        ORDER BY send_at, id
                        LIMIT @batch
                        FOR UPDATE SKIP LOCKED
                    )
                    SELECT due.id AS Id,
                           CASE WHEN g.key IS NULL THEN false ELSE coalesce(c."on", g.on_by_default) END AS On
                    FROM due
                    LEFT JOIN groups g ON g.source = due.source AND g.key = due.group_key
                    LEFT JOIN group_choices c ON c.source = due.source AND c.group_key = due.group_key
                    ORDER BY due.send_at, due.id
                    """,
                    new { now, batch = Batch }, transaction, cancellationToken: cancellationToken))).ToList();
                var on = due.Where(n => n.On).Select(n => n.Id).ToArray();
                var off = due.Where(n => !n.On).Select(n => n.Id).ToArray();
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE notifications SET state = 'sent', settled_at = @now WHERE id = ANY(@on);
                    UPDATE notifications SET state = 'off', settled_at = @now WHERE id = ANY(@off);
                    INSERT INTO deliveries (user_id, notification_id, device_id, state, attempts, created_at, next_at)
                    SELECT @user, n, d.id, 'pending', 0, @now, @now
                    FROM unnest(@on) AS n, devices d
                    WHERE d.off_at IS NULL;
                    """,
                    new { user, now, on, off }, transaction, cancellationToken: cancellationToken));
                return due.Count;
            }, cancellationToken);
        }
        while (count == Batch);
    }

    private sealed record Claimed(
        Guid NotificationId, Guid DeviceId, int Attempts, DateTime CreatedAt,
        string Title, string Body, string Path, string Endpoint, string P256dh, string Auth, DateTime? OffAt);

    /// <summary>Each delivery due, taken and moved on by <see cref="Lease"/> in one transaction,
    /// then sent, <see cref="SendsAtOnce"/> at a time, outside any transaction, since a push
    /// service may take up to its timeout, and each recorded as it ends, so one device that is
    /// slow or failing holds back no other.</summary>
    private async Task Deliver(Guid user, CancellationToken cancellationToken)
    {
        List<Claimed> claimed;
        do
        {
            var now = time.GetUtcNow();
            claimed = await db.InUserTransaction(user, async transaction => (await transaction.Connection!.QueryAsync<Claimed>(new CommandDefinition(
                """
                WITH due AS (
                    SELECT notification_id, device_id FROM deliveries
                    WHERE state = 'pending' AND next_at <= @now
                    ORDER BY next_at, notification_id, device_id
                    LIMIT @batch
                    FOR UPDATE SKIP LOCKED
                )
                UPDATE deliveries d SET next_at = @lease, attempts = d.attempts + 1
                FROM due, notifications n, devices v
                WHERE d.notification_id = due.notification_id AND d.device_id = due.device_id
                  AND n.id = d.notification_id AND v.id = d.device_id
                RETURNING d.notification_id AS NotificationId, d.device_id AS DeviceId, d.attempts AS Attempts,
                          d.created_at AS CreatedAt, n.title AS Title, n.body AS Body, n.path AS Path,
                          v.endpoint AS Endpoint, v.p256dh AS P256dh, v.auth AS Auth, v.off_at AS OffAt
                """,
                new { now, lease = now + Lease, batch = DeliveryBatch }, transaction, cancellationToken: cancellationToken))).ToList(), cancellationToken);

            await Parallel.ForEachAsync(
                claimed,
                new ParallelOptions { MaxDegreeOfParallelism = SendsAtOnce, CancellationToken = cancellationToken },
                async (delivery, token) => await Send(user, delivery, token));
        }
        while (claimed.Count == DeliveryBatch);
    }

    private async Task Send(Guid user, Claimed delivery, CancellationToken cancellationToken)
    {
        PushResult result;
        if (delivery.OffAt is not null)
        {
            // Turned off since it was made: nothing more is sent to it.
            result = new PushResult(PushOutcome.Gone, "the device was turned off");
        }
        else
        {
            try
            {
                result = await push.Send(
                    new PushTarget(delivery.Endpoint, delivery.P256dh, delivery.Auth),
                    new PushMessage(delivery.NotificationId, delivery.Title, delivery.Body, Listing.ListEndpoints.OpenAddress(delivery.NotificationId, delivery.Path)),
                    cancellationToken);
            }
            catch (Exception failed) when (failed is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                result = new PushResult(PushOutcome.Failed, $"the send failed: {failed.GetType().Name}");
            }
        }

        var now = time.GetUtcNow();
        var next = now + Retry(delivery.Attempts);
        var givenUp = result.Outcome == PushOutcome.Failed && next > new DateTimeOffset(delivery.CreatedAt, TimeSpan.Zero) + GiveUpAfter;
        var sql = result.Outcome switch
        {
            PushOutcome.Sent => """
                UPDATE deliveries SET state = 'sent', sent_at = @now, next_at = NULL, last_error = NULL
                WHERE notification_id = @notification AND device_id = @device;
                UPDATE devices SET last_sent_at = @now WHERE id = @device;
                """,
            PushOutcome.Gone => """
                UPDATE deliveries SET state = 'gone', next_at = NULL, last_error = @error
                WHERE notification_id = @notification AND device_id = @device;
                UPDATE devices SET off_at = @now WHERE id = @device AND off_at IS NULL;
                """,
            _ when givenUp => """
                UPDATE deliveries SET state = 'failed', next_at = NULL, last_error = @error
                WHERE notification_id = @notification AND device_id = @device;
                """,
            _ => """
                UPDATE deliveries SET next_at = @next, last_error = @error
                WHERE notification_id = @notification AND device_id = @device;
                """,
        };
        var error = result.Detail.Length > ErrorLength ? result.Detail[..ErrorLength] : result.Detail;
        await db.InUserTransaction(user, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            sql,
            new { notification = delivery.NotificationId, device = delivery.DeviceId, now, next, error },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        if (result.Outcome == PushOutcome.Failed)
        {
            LogSendFailed(log, delivery.NotificationId, delivery.DeviceId, delivery.Attempts, givenUp, result.Detail);
        }
    }

    /// <summary>The user's notifications settled more than <see cref="Kept"/> ago, with their
    /// deliveries.</summary>
    private Task<int> Prune(Guid user, CancellationToken cancellationToken) =>
        db.InUserTransaction(user, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "DELETE FROM notifications WHERE state <> 'waiting' AND settled_at < @before",
            new { before = time.GetUtcNow() - Kept }, transaction, cancellationToken: cancellationToken)), cancellationToken);

    public void Dispose() => _once.Dispose();

    // Never a title, a body or a key: ids, and the push service's answer.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Looking at the notifications of {User} failed; the loop tries again at its next look")]
    private static partial void LogUserFailed(ILogger logger, Guid user, Exception failed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification {Notification} was not sent to device {Device}, try {Attempts}, given up: {GivenUp}: {Detail}")]
    private static partial void LogSendFailed(ILogger logger, Guid notification, Guid device, int attempts, bool givenUp, string detail);
}

/// <summary>
/// The loop: <see cref="Sender.RunOnce"/> as the service starts, then every
/// <see cref="Sender.Interval"/> and as soon as something is accepted for now, on the service's
/// clock. A look that fails is logged and the next one tries again.
/// </summary>
public sealed partial class SendLoop(Sender sender, SendSignal signal, TimeProvider time, ILogger<SendLoop> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await sender.RunOnce(stoppingToken);
            }
            catch (Exception failed) when (failed is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogLookFailed(log, failed);
            }

            using var interval = new CancellationTokenSource(Sender.Interval, time);
            using var either = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, interval.Token);
            await signal.Wait(either.Token);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Looking for notifications to send failed; the loop tries again at its next look")]
    private static partial void LogLookFailed(ILogger logger, Exception failed);
}