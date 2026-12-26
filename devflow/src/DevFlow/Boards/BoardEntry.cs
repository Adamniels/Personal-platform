namespace DevFlow.Boards;

/// <summary>The board's five columns, by key, in the order the board shows them.</summary>
public static class BoardColumns
{
    public const string Backlog = "backlog";
    public const string Queued = "queued";
    public const string InProgress = "in_progress";
    public const string NeedsYou = "needs_you";
    public const string Done = "done";

    public static IReadOnlyList<string> All { get; } = [Backlog, Queued, InProgress, NeedsYou, Done];
}

/// <summary>
/// One card or issue as the board places it: a card as Dev flow stored it, with what the project's
/// stored issues add to it, or an issue of the project that is not a card. Read from what Dev flow
/// stored, never from GitHub. See "The board" in devflow/README.md.
/// </summary>
public sealed record BoardEntry
{
    /// <summary>The issue's number.</summary>
    public required int Number { get; init; }

    /// <summary>The issue's title as last read; data, shown as text.</summary>
    public required string Title { get; init; }

    /// <summary>Where the issue is on GitHub.</summary>
    public required string WebUrl { get; init; }

    /// <summary>The card's state, one of <c>cards.state</c>; null for an issue that is no card.</summary>
    public string? State { get; init; }

    /// <summary>The card's reason as the page shows it, <see cref="Cards.CardStore.ShownReason"/>;
    /// null when there is nothing to say, and for an issue.</summary>
    public string? Reason { get; init; }

    /// <summary>What it is blocked by that is still open, as <c>#12</c> or <c>owner/name#12</c>: a
    /// card's <c>waits_for</c>, or an owner's step's from <c>project_issues</c>.</summary>
    public IReadOnlyList<string> WaitsFor { get; init; } = [];

    /// <summary>Whether its issue is open; a card is taken as open unless it is done.</summary>
    public bool Open { get; init; } = true;

    /// <summary>Whether its issue carries the project's pick-up label.</summary>
    public bool PickupLabelled { get; init; }

    /// <summary>Whether its issue carries the project's owner step label.</summary>
    public bool OwnerStepLabelled { get; init; }

    /// <summary>Whether its issue carries the project's review label.</summary>
    public bool ForReview { get; init; }

    /// <summary>Whether its feature's parent carries the review label, which marks every card of
    /// it.</summary>
    public bool FeatureForReview { get; init; }

    /// <summary><c>high</c>, <c>none</c> or <c>low</c>.</summary>
    public string Priority { get; init; } = "none";

    /// <summary>The issue it is a sub-issue of, null when it is none's.</summary>
    public int? Parent { get; init; }

    /// <summary>How many sub-issues it has, open or closed.</summary>
    public int SubIssues { get; init; }

    /// <summary>The number of the feature it is a card of, null for a card on its own and for an
    /// issue.</summary>
    public int? Feature { get; init; }

    /// <summary>Where it is among its feature's cards, from 1; null on its own.</summary>
    public int? Position { get; init; }

    /// <summary>Whether the card has started, <see cref="Cards.CardStore.Started"/>; false for an
    /// issue.</summary>
    public bool Started { get; init; }

    /// <summary>The fix rounds its reviews have started.</summary>
    public int FixRounds { get; init; }

    /// <summary>The round a card being fixed is in, null when the owner's comment started it.</summary>
    public int? FixRound { get; init; }

    /// <summary>What merging it names and confirms, for a card that waits for the owner's merge;
    /// null for every other.</summary>
    public BoardMerge? Merge { get; init; }

    /// <summary>Whether a card waiting for the owner is Dev flow's turn, not his: its merge check is
    /// due, its recheck waits or runs, or its conflict is an agent's, by
    /// <see cref="Merging.CardMergeOffers.DevFlowsTurnSql"/>.</summary>
    public bool DevFlowsTurn { get; init; }

    /// <summary>Whether it is a card with its pull request recorded.</summary>
    public bool HasPullRequest { get; init; }

    /// <summary>When it ended: a card's <c>changed_at</c> once it is done, or when the issue was
    /// closed; null while neither.</summary>
    public DateTimeOffset? EndedAt { get; init; }

    /// <summary>What the owner's step waits for before it can be done, in words, by
    /// <see cref="OwnerSteps.Of"/>, which <see cref="BoardLanes.Build"/> sets; null when it can be
    /// done now, and for everything that is no step.</summary>
    public string? StepWaits { get; init; }

    /// <summary>Whether it is the owner's step: a card in <c>owner_step</c>, or an open issue, no
    /// card, carrying the owner step label.</summary>
    public bool IsOwnerStep => State == Cards.CardStore.OwnerStep || (State is null && Open && OwnerStepLabelled);

    /// <summary>Whether it waits for the owner's merge: a card waiting for him with a commit to
    /// merge.</summary>
    public bool WaitsForMerge => State == "waiting_for_owner" && Merge is not null;

    /// <summary>Whether it is the owner's turn with its pull request, Merge offered or not, so it can be
    /// sent back: a card waiting for him that Dev flow is not working on.</summary>
    public bool WaitsForOwner => State == "waiting_for_owner" && HasPullRequest && !DevFlowsTurn;

    /// <summary>Whether it is in Done: a card <c>done</c>, or an issue, no card, that is closed.</summary>
    public bool IsDone => State == "done" || (State is null && !Open);
}