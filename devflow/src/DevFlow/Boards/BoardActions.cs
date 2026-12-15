namespace DevFlow.Boards;

/// <summary>What a feature's lane is, as its actions need it.</summary>
/// <param name="State">The feature's stored state, or <see cref="BoardLanes.NotStarted"/> for an
/// unlabelled issue with sub-issues.</param>
/// <param name="ForReview">Whether its parent carries the review label.</param>
/// <param name="AnyCardStarted">Whether any card of it has started.</param>
public sealed record BoardLaneFacts(string State, bool ForReview, bool AnyCardStarted);

/// <summary>
/// The actions each card and lane offers: the one rule the board answers and the routes that act
/// enforce, so the page never offers what a route would refuse. See "The board" in
/// devflow/README.md.
/// </summary>
public static class BoardActions
{
    public const string Start = "start";
    public const string BackToBacklog = "back_to_backlog";
    public const string Hold = "hold";
    public const string Release = "release";
    public const string Review = "review";
    public const string Unreview = "unreview";
    public const string Priority = "priority";
    public const string Merge = "merge";
    public const string SendBack = "send_back";
    public const string Done = "done";

    /// <summary>
    /// What <paramref name="entry"/> offers, in this order: <c>start</c> for an open issue on its
    /// own without the pick-up label, not the owner's step; <c>back_to_backlog</c> for a queued or
    /// held card on its own; <c>hold</c> for a queued card, <c>release</c> for a held one;
    /// <c>review</c> while it is not marked for review, <c>unreview</c> while its own label marks
    /// it, and neither while only its feature's does; <c>priority</c> on its own; <c>merge</c> and
    /// <c>send_back</c> while it waits for the owner's merge; and <c>done</c> for the owner's step.
    /// Nothing in Done, and nothing for a card that has started past <c>review</c>,
    /// <c>unreview</c>, <c>merge</c> and <c>send_back</c>. A card of a feature never offers
    /// <c>start</c>, <c>back_to_backlog</c> or <c>priority</c> on its own: its feature's lane does.
    /// </summary>
    /// <param name="onItsOwn">Whether it is in "On their own" rather than a feature's lane.</param>
    public static IReadOnlyList<string> For(BoardEntry entry, bool onItsOwn)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsDone)
        {
            return [];
        }

        var actions = new List<string>();
        if (!entry.Started)
        {
            if (onItsOwn && entry.State is null && !entry.PickupLabelled && !entry.IsOwnerStep)
            {
                actions.Add(Start);
            }

            if (onItsOwn && entry.State is "queued" or "held")
            {
                actions.Add(BackToBacklog);
            }

            if (entry.State == "queued")
            {
                actions.Add(Hold);
            }

            if (entry.State == "held")
            {
                actions.Add(Release);
            }
        }

        if (entry.ForReview)
        {
            actions.Add(Unreview);
        }
        else if (!entry.FeatureForReview)
        {
            actions.Add(Review);
        }

        if (onItsOwn && !entry.Started)
        {
            actions.Add(Priority);
        }

        if (entry.WaitsForMerge)
        {
            actions.Add(Merge);
        }

        if (entry.WaitsForMerge || entry.WaitsForOwner)
        {
            actions.Add(SendBack);
        }

        if (entry.IsOwnerStep)
        {
            actions.Add(Done);
        }

        return actions;
    }

    /// <summary>
    /// What a feature's lane offers, in this order: <c>start</c> for a lane not started;
    /// <c>back_to_backlog</c> for a feature none of whose cards started; <c>hold</c> for a queued
    /// feature, <c>release</c> for a held one; and <c>review</c> or <c>unreview</c> by its parent's
    /// label. Nothing for a feature merged or closed.
    /// </summary>
    public static IReadOnlyList<string> For(BoardLaneFacts lane)
    {
        ArgumentNullException.ThrowIfNull(lane);
        if (lane.State is "merged" or "closed")
        {
            return [];
        }

        var actions = new List<string>();
        if (lane.State == BoardLanes.NotStarted)
        {
            actions.Add(Start);
        }
        else if (!lane.AnyCardStarted)
        {
            actions.Add(BackToBacklog);
        }

        if (lane.State == "queued")
        {
            actions.Add(Hold);
        }

        if (lane.State == "held")
        {
            actions.Add(Release);
        }

        actions.Add(lane.ForReview ? Unreview : Review);
        return actions;
    }
}