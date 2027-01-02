namespace DevFlow.Telling;

/// <summary>One of Dev flow's groups, as the notification service shows it among the owner's
/// choices.</summary>
/// <param name="Key">Its key, which each notification names.</param>
/// <param name="Name">Its name, shown beside its switch.</param>
/// <param name="Description">What it tells about, shown under its name.</param>
/// <param name="OnByDefault">Whether it is on until the owner chooses.</param>
public sealed record TellingGroup(string Key, string Name, string Description, bool OnByDefault);

/// <summary>What Dev flow sends the notification service for one thing that came to wait.</summary>
/// <param name="Id">Its id, the same for every attempt, so one repeated after a lost answer is one
/// notification.</param>
/// <param name="Group">The key of its group.</param>
/// <param name="To">The user it is for.</param>
/// <param name="Title">What happened and to what, within the contract's length.</param>
/// <param name="Body">The project's name and the reason, within the contract's length.</param>
/// <param name="Path">Where a press leads, a path on the platform.</param>
public sealed record Notification(string Id, string Group, Guid To, string Title, string Body, string Path);

/// <summary>How the notification service answered.</summary>
public enum AnswerKind
{
    /// <summary>It took what was sent.</summary>
    Accepted,

    /// <summary>It answered that it will never take it, a 4xx but 401 and 429.</summary>
    Refused,

    /// <summary>No answer, or one that may pass: sending again later may work.</summary>
    Unavailable,
}

/// <summary>How the notification service answered, with the status or the reason, which are logged
/// and never hold a key or the text.</summary>
public sealed record ServiceAnswer(AnswerKind Kind, string Detail)
{
    public static readonly ServiceAnswer Accepted = new(AnswerKind.Accepted, "accepted");

    public static ServiceAnswer Refused(int status) => new(AnswerKind.Refused, $"status {status}");

    public static ServiceAnswer Unavailable(string reason) => new(AnswerKind.Unavailable, reason);
}

/// <summary>
/// Everything Dev flow asks the notification service, the one port to it: saying its groups, and
/// sending what came to wait. <see cref="NotificationsAdapter"/> is its one implementation. See
/// "Telling the owner" in devflow/README.md.
/// </summary>
public interface INotifications
{
    /// <summary><c>PUT /notifications/api/source/groups</c>: Dev flow's name and its whole list of
    /// groups.</summary>
    Task<ServiceAnswer> SayGroups(string name, IReadOnlyList<TellingGroup> groups, CancellationToken ct);

    /// <summary><c>POST /notifications/api/source/notifications</c>, to be sent now.</summary>
    Task<ServiceAnswer> Send(Notification notification, CancellationToken ct);
}