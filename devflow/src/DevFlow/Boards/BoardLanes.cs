namespace DevFlow.Boards;

/// <summary>A column's key and how many cards it holds across every lane.</summary>
public sealed record BoardColumn(string Key, int Count);

/// <summary>What merging a card names and confirms, as "Needs you" says it.</summary>
/// <param name="HeadCommit">The commit its newest build or fix that succeeded built and checked,
/// which merging names.</param>
/// <param name="PullRequestNumber">Its pull request's number.</param>
/// <param name="Base">The branch that run's pull request merges into.</param>
/// <param name="Decisions">How many decisions marked for the owner merging confirms, counted as
/// the merge records them.</param>
public sealed record BoardMerge(string HeadCommit, int PullRequestNumber, string Base, int Decisions);

/// <summary>A card or an issue on the board.</summary>
/// <param name="Number">The issue's number.</param>
/// <param name="Title">The issue's title as last read; plain text to show as text.</param>
/// <param name="WebUrl">Where the issue is on GitHub.</param>
/// <param name="Card">Whether Dev flow holds a card for it, and so a card's page; false for an issue
/// that is no card, and for the whole feature.</param>
/// <param name="WholeFeature">Whether it is the card of a feature's last job, the review and landing
/// of the whole feature, <see cref="BoardLanes.WholeFeature"/>: derived from the feature's state,
/// numbered as the feature, last in its lane, and offering nothing.</param>
/// <param name="Column">The key of its column.</param>
/// <param name="Line">One line of where it is, a sentence.</param>
/// <param name="Tags">Its tags, in order.</param>
/// <param name="Actions">What it offers, by <see cref="BoardActions.For(BoardEntry, bool)"/>.</param>
/// <param name="Merge">What merging it names, only while it waits for the owner's merge.</param>
public sealed record BoardCard(int Number, string Title, string WebUrl, bool Card, bool WholeFeature, string Column, string Line, IReadOnlyList<string> Tags, IReadOnlyList<string> Actions, BoardMerge? Merge);

/// <summary>How many of a feature's cards are done, of all of them.</summary>
public sealed record BoardProgress(int Merged, int Total);

/// <summary>A lane of the board: a feature, labelled or not started, or the cards on their own.</summary>
/// <param name="Kind"><c>feature</c> or <c>own</c>.</param>
/// <param name="Number">The parent issue's number; null for the cards on their own.</param>
/// <param name="Title">The parent's title as last read, or "On their own".</param>
/// <param name="WebUrl">Where the parent is on GitHub; null for the cards on their own.</param>
/// <param name="State">The feature's stored state, <c>not_started</c> for an unlabelled issue with
/// sub-issues; null for the cards on their own.</param>
/// <param name="Progress">How many of a labelled feature's cards are done; null otherwise.</param>
/// <param name="Collapsed">Whether it is a finished feature, shown folded to one line.</param>
/// <param name="MergedOn">The day a finished feature merged, in the user's zone, as <c>2 Dec</c>;
/// null for every other lane.</param>
/// <param name="Actions">What it offers, by <see cref="BoardActions.For(BoardLaneFacts)"/>.</param>
/// <param name="Cards">Its cards, in their order.</param>
public sealed record BoardLane(string Kind, int? Number, string Title, string? WebUrl, string? State, BoardProgress? Progress, bool Collapsed, string? MergedOn, IReadOnlyList<string> Actions, IReadOnlyList<BoardCard> Cards);

/// <summary>What <c>GET /devflow/api/projects/{id}/board</c> answers.</summary>
public sealed record Board(IReadOnlyList<BoardColumn> Columns, IReadOnlyList<BoardLane> Lanes)
{
    /// <summary>The board with Needs you counting <paramref name="count"/>, the project's number in
    /// the list of what needs the owner, <see cref="Reading.WaitingList.CountOf"/>, so the board says
    /// the number the menu and the list say, its feature's decisions among them, which are no card of
    /// its column.</summary>
    public Board WithNeedsYou(int count) =>
        this with { Columns = [.. Columns.Select(column => column.Key == BoardColumns.NeedsYou ? column with { Count = count } : column)] };
}

/// <summary>A labelled feature as the board needs it.</summary>
/// <param name="Number">Its parent issue's number.</param>
/// <param name="Title">The parent's title as last read.</param>
/// <param name="WebUrl">Where the parent is on GitHub.</param>
/// <param name="State">Its stored state.</param>
/// <param name="ForReview">Whether its parent carries the review label.</param>
/// <param name="StartedAt">When its first run, or its first card's, started; null before one.</param>
/// <param name="ChangedAt">When its state last changed: for a merged feature, when it merged.</param>
/// <param name="Reason">Its stored reason, null when there is nothing to say.</param>
/// <param name="FixRounds">The fix rounds its reviews have started, its <c>fix_round</c>.</param>
/// <param name="FixRound">The round a feature being fixed is in, its <c>next_fix_round</c>; null when
/// the owner's comment started the fix, and while it is not fixing.</param>
public sealed record BoardFeature(int Number, string Title, string WebUrl, string State, bool ForReview, DateTimeOffset? StartedAt, DateTimeOffset ChangedAt, string? Reason = null, int FixRounds = 0, int? FixRound = null);

/// <summary>
/// The board's lanes, from the project's features, cards and issues: started features first, then
/// those not started, then finished ones, collapsed, then "On their own". One pure function; see
/// "The board" in devflow/README.md.
/// </summary>
public static class BoardLanes
{
    /// <summary>The state of a lane for an unlabelled issue with sub-issues.</summary>
    public const string NotStarted = "not_started";

    /// <summary>The title of the card each feature's lane holds last for its last job, the review
    /// and landing of the whole feature.</summary>
    public const string WholeFeature = "The whole feature";

    /// <summary>The title of the last lane.</summary>
    public const string OnTheirOwn = "On their own";

    /// <summary>How long a finished feature, and a card or issue in Done, stays on the board.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(14);

    /// <summary>The states of a feature that has not started, which picking sets.</summary>
    private static readonly string[] FeatureNotStarted = ["queued", "held", "ignored"];

    /// <summary>
    /// The board. Its lanes, in order:
    /// <list type="bullet">
    /// <item>Started features, by when they started: each labelled feature past what picking sets,
    /// with its cards in sub-issue order, then its sub-issues that are no card, closed ones, by
    /// number.</item>
    /// <item>Features not started, newest issue first: a labelled feature picking set, and an open
    /// issue with sub-issues that is no card and has no pick-up label, state
    /// <see cref="NotStarted"/>, with its sub-issues that are no card, by number. A card among its
    /// sub-issues is on its own.</item>
    /// <item>Finished features, merged, newest merge first, collapsed, with all their cards; not at
    /// all once <see cref="Kept"/> has passed since they merged; but one with an owner's step still
    /// open, his to do after the merge, is not collapsed and stays until he closes it.</item>
    /// <item>"On their own", last, always: every other card and issue, in the order cards are
    /// handed out, high, none, low, each oldest first by number, except those in Done, which come
    /// after the rest by when they ended, newest first.</item>
    /// </list>
    /// A card or issue in Done is kept for <see cref="Kept"/> after it ended, except in a finished
    /// feature. Each feature's lane, labelled or not started, holds last a card for the whole
    /// feature, placed by <see cref="BoardPlace.OfFeature"/>, which "On their own" never holds. Each
    /// column's count counts its cards across every lane, collapsed ones and the whole feature's
    /// included; a lane's progress counts only its cards.
    /// </summary>
    /// <param name="features">The project's labelled features.</param>
    /// <param name="entries">Its cards, and its stored issues that are neither a card nor a
    /// labelled feature.</param>
    /// <param name="mostRounds">The fix rounds the project gives a card.</param>
    /// <param name="mostFeatureRounds">The fix rounds the project gives a whole feature.</param>
    /// <param name="now">Now, which what is kept for 14 days is counted from.</param>
    /// <param name="zone">The user's zone, which dates are said in.</param>
    public static Board Build(IReadOnlyList<BoardFeature> features, IReadOnlyList<BoardEntry> entries, int mostRounds, int mostFeatureRounds, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(entries);
        var labelled = features.Select(feature => feature.Number).ToHashSet();
        var steps = OwnerSteps.Of(features, entries);
        entries = [.. entries.Select(entry => steps.TryGetValue(entry.Number, out var waits) ? entry with { StepWaits = waits } : entry)];
        var cards = entries.Where(entry => entry.State is not null).ToList();
        var issues = entries.Where(entry => entry.State is null && !labelled.Contains(entry.Number)).ToList();
        var notStarted = issues.Where(issue => issue.Open && issue.SubIssues > 0 && !issue.PickupLabelled).ToList();
        var lanesOfIssues = notStarted.Select(issue => issue.Number).ToHashSet();
        var loose = issues.Where(issue => !lanesOfIssues.Contains(issue.Number)).ToList();

        bool Recent(BoardEntry entry) => !entry.IsDone || entry.EndedAt > now - Kept;

        // Done comes after the rest, newest end first, so a folded Done shows the latest; every
        // other cell keeps its order.
        static IEnumerable<BoardCard> DoneLast(IReadOnlyList<(BoardEntry Entry, BoardCard Card)> cards) =>
            cards.Where(pair => pair.Card.Column != BoardColumns.Done)
                .Concat(cards.Where(pair => pair.Card.Column == BoardColumns.Done)
                    .OrderByDescending(pair => pair.Entry.EndedAt)
                    .ThenByDescending(pair => pair.Entry.Number))
                .Select(pair => pair.Card);
        BoardCard Shown(BoardEntry entry, bool onItsOwn)
        {
            var placed = BoardPlace.Of(entry, mostRounds, zone, onItsOwn ? entry.Parent : null);
            return new BoardCard(
                entry.Number, entry.Title, entry.WebUrl, entry.State is not null, false, placed.Column, placed.Line, placed.Tags,
                BoardActions.For(entry, onItsOwn),
                entry.WaitsForMerge ? entry.Merge : null);
        }

        // The last job of a feature, as a card of its lane, from its stored state each read.
        BoardCard Whole(BoardFeature feature, IReadOnlyList<BoardEntry> own)
        {
            var placed = BoardPlace.OfFeature(feature, own, mostFeatureRounds, zone);
            return new BoardCard(feature.Number, WholeFeature, feature.WebUrl, false, true, placed.Column, placed.Line, placed.Tags, [], null);
        }

        var started = new List<(BoardFeature Feature, BoardLane Lane)>();
        var waiting = new List<(int Number, BoardLane Lane)>();
        var finished = new List<(BoardFeature Feature, BoardLane Lane)>();
        foreach (var feature in features)
        {
            var isFinished = feature.State == "merged";
            var own = cards.Where(card => card.Feature == feature.Number).OrderBy(card => card.Position).ThenBy(card => card.Number).ToList();
            var closedSubs = loose.Where(issue => issue.Parent == feature.Number).OrderBy(issue => issue.Number);
            // The owner's step left open after the merge is his to do: its lane stays, unfolded,
            // until he closes it, so it never hides among the feature's done cards.
            var stepLeft = own.Concat(closedSubs).Any(entry => entry.IsOwnerStep);
            if (isFinished && !stepLeft && now >= feature.ChangedAt + Kept)
            {
                continue;
            }

            var lane = new BoardLane(
                "feature", feature.Number, feature.Title, feature.WebUrl, feature.State,
                new BoardProgress(own.Count(card => card.State == "done"), own.Count),
                isFinished && !stepLeft,
                isFinished ? BoardPlace.Day(feature.ChangedAt, zone) : null,
                BoardActions.For(new BoardLaneFacts(feature.State, feature.ForReview, own.Any(card => card.Started))),
                [.. DoneLast([.. own.Concat(closedSubs).Where(entry => isFinished || Recent(entry)).Select(entry => (Entry: entry, Card: Shown(entry, onItsOwn: false)))]), Whole(feature, own)]);
            if (isFinished)
            {
                finished.Add((feature, lane));
            }
            else if (FeatureNotStarted.Contains(feature.State, StringComparer.Ordinal))
            {
                waiting.Add((feature.Number, lane));
            }
            else
            {
                started.Add((feature, lane));
            }
        }

        foreach (var parent in notStarted)
        {
            waiting.Add((parent.Number, new BoardLane(
                "feature", parent.Number, parent.Title, parent.WebUrl, NotStarted, null, false, null,
                BoardActions.For(new BoardLaneFacts(NotStarted, parent.ForReview, false)),
                [
                    .. loose.Where(issue => issue.Parent == parent.Number && Recent(issue)).OrderBy(issue => issue.Number).Select(issue => Shown(issue, onItsOwn: false)),
                    Whole(new BoardFeature(parent.Number, parent.Title, parent.WebUrl, NotStarted, parent.ForReview, null, now), []),
                ])));
        }

        // A card is on its own unless it is a feature's; an issue unless its parent has a lane.
        var onTheirOwn = cards.Where(card => card.Feature is null)
            .Concat(loose.Where(issue => issue.Parent is not { } parent || !(labelled.Contains(parent) || lanesOfIssues.Contains(parent))))
            .Where(Recent)
            .OrderBy(entry => Rank(entry.Priority))
            .ThenBy(entry => entry.Number)
            .Select(entry => (Entry: entry, Card: Shown(entry, onItsOwn: true)))
            .ToList();
        var ownCards = DoneLast(onTheirOwn);

        List<BoardLane> lanes =
        [
            .. started.OrderBy(pair => pair.Feature.StartedAt ?? pair.Feature.ChangedAt).ThenBy(pair => pair.Feature.Number).Select(pair => pair.Lane),
            .. waiting.OrderByDescending(pair => pair.Number).Select(pair => pair.Lane),
            .. finished.OrderByDescending(pair => pair.Feature.ChangedAt).ThenByDescending(pair => pair.Feature.Number).Select(pair => pair.Lane),
            new BoardLane("own", null, OnTheirOwn, null, null, null, false, null, [], [.. ownCards]),
        ];
        var shown = lanes.SelectMany(lane => lane.Cards).ToList();
        return new Board([.. BoardColumns.All.Select(key => new BoardColumn(key, shown.Count(card => card.Column == key)))], lanes);
    }

    /// <summary>Where a priority comes in the order cards are handed out.</summary>
    private static int Rank(string priority) => priority switch
    {
        "high" => 0,
        "low" => 2,
        _ => 1,
    };
}