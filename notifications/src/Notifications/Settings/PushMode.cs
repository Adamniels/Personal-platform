namespace Notifications.Settings;

/// <summary>How a notification reaches a device, <c>NOTIFICATIONS_PUSH</c>. See "Settings" in
/// notifications/README.md.</summary>
public enum PushMode
{
    /// <summary><c>fake</c>, the default: kept in memory, and nothing leaves the process.</summary>
    Fake,

    /// <summary><c>web</c>: sent with Web Push, signed with the VAPID key, which is then required.
    /// The hosted copy, and a copy of a feature opened under Try it.</summary>
    Web,
}