using System.Collections.Concurrent;

namespace Notifications.Push;

/// <summary>What a device shows: its id, the notification's <c>tag</c>, so the same one delivered
/// twice shows once, a title, a text, and the path on the platform a press opens.</summary>
public sealed record PushMessage(Guid Id, string Title, string Body, string Path);

/// <summary>Where a message goes: a device's push subscription, RFC 8030 and RFC 8291.</summary>
/// <param name="Endpoint">The push service's address for it.</param>
/// <param name="P256dh">The browser's public key, base64url.</param>
/// <param name="Auth">The browser's auth secret, base64url.</param>
public sealed record PushTarget(string Endpoint, string P256dh, string Auth);

/// <summary>How a send ended.</summary>
public enum PushOutcome
{
    /// <summary>The push service took it. That it showed on the device is more than this says,
    /// so the page says "Sent", never "Delivered".</summary>
    Sent,

    /// <summary>The push service says the subscription is gone, <c>404</c> or <c>410</c>: the
    /// device no longer receives notifications until it is turned on again.</summary>
    Gone,

    /// <summary>It was not taken this time, such as a <c>429</c>, a <c>5xx</c>, a redirect or a
    /// timeout. The device stays on.</summary>
    Failed,
}

/// <param name="Detail">What happened, for the caller's answer and the log; never a key.</param>
public sealed record PushResult(PushOutcome Outcome, string Detail);

/// <summary>
/// How a notification reaches a device. Behind this one interface, so another channel, such as an
/// iPhone app's, can be added beside Web Push. <c>NOTIFICATIONS_PUSH</c> chooses
/// <see cref="WebPushSender"/> or <see cref="FakePushSender"/>. See "Sending" in
/// notifications/README.md.
/// </summary>
public interface IPushSender
{
    Task<PushResult> Send(PushTarget target, PushMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// <c>NOTIFICATIONS_PUSH=fake</c>, the default: sends nothing and keeps what it would have sent, in
/// memory, so nothing leaves the machine on the laptop, in CI and in Dev flow's check. Every send
/// is taken.
/// </summary>
public sealed class FakePushSender : IPushSender
{
    private readonly ConcurrentQueue<(PushTarget Target, PushMessage Message)> _sent = new();

    /// <summary>What it would have sent, in order.</summary>
    public IReadOnlyList<(PushTarget Target, PushMessage Message)> Sent => [.. _sent];

    public Task<PushResult> Send(PushTarget target, PushMessage message, CancellationToken cancellationToken)
    {
        _sent.Enqueue((target, message));
        return Task.FromResult(new PushResult(PushOutcome.Sent, "kept in memory, NOTIFICATIONS_PUSH is fake"));
    }
}