namespace DevFlow.Telling;

/// <summary>
/// Dev flow's groups, the owner's choices of what he is told about, said to the notification
/// service as Dev flow starts. demo/data/notifications.json says the same, which
/// <c>GroupsTests</c> holds it to, since the service keeps one list per source for every account.
/// See "Telling the owner" in devflow/README.md.
/// </summary>
public static class Groups
{
    /// <summary>The name shown above Dev flow's groups.</summary>
    public const string SourceName = "Dev flow";

    public const string Stopped = "stopped";
    public const string Ready = "ready";
    public const string Answer = "answer";
    public const string Step = "step";
    public const string Decision = "decision";

    /// <summary>Every group, in the order the owner's choices show them.</summary>
    public static readonly IReadOnlyList<TellingGroup> All =
    [
        new(Stopped, "Something stopped", "A project, a card or a setup stopped, or a project reached its daily budget.", true),
        new(Ready, "Ready for you", "A card or a feature waits for you to merge it, or a setup waits for you.", true),
        new(Answer, "Needs an answer", "A card asks before it starts or is too thin to build, or your GitHub link needs renewing.", true),
        new(Step, "Your step", "A step of yours can be done now.", true),
        new(Decision, "Decisions to look at", "A decision an agent made that you may want to change.", false),
    ];
}