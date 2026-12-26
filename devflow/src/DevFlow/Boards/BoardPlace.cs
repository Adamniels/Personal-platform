using System.Globalization;

using DevFlow.Cards;

namespace DevFlow.Boards;

/// <summary>Where a card or issue is on the board: its column's key, its line, and its tags.</summary>
public sealed record BoardPlacement(string Column, string Line, IReadOnlyList<string> Tags);

/// <summary>
/// The column, the line and the tags of each card and issue, by the table in "The board" in
/// devflow/README.md: one pure function, so the page and the actions read the same place.
/// </summary>
public static class BoardPlace
{
    public const string Ignored = "Ignored";
    public const string Held = "Held";
    public const string YourStep = "Your step";
    public const string ForMyReview = "For my review";

    /// <summary>Where <paramref name="entry"/> is. Its tags are its state's, the parent it is a
    /// sub-issue of when <paramref name="subIssueOf"/> names one, the review label's and a
    /// priority's, in that order.</summary>
    /// <param name="mostRounds">The fix rounds the project gives a card.</param>
    /// <param name="zone">The user's zone, which a date is said in.</param>
    /// <param name="subIssueOf">The parent to name, for a sub-issue on its own; null otherwise.</param>
    public static BoardPlacement Of(BoardEntry entry, int mostRounds, TimeZoneInfo zone, int? subIssueOf = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(zone);
        var (column, line, tag) = Where(entry, mostRounds, zone);
        List<string> tags = tag is null ? [] : [tag];
        if (subIssueOf is { } parent)
        {
            tags.Add(string.Create(CultureInfo.InvariantCulture, $"Sub-issue of #{parent}"));
        }

        if (entry.ForReview || entry.FeatureForReview)
        {
            tags.Add(ForMyReview);
        }

        switch (entry.Priority)
        {
            case "high":
                tags.Add("Priority high");
                break;
            case "low":
                tags.Add("Priority low");
                break;
        }

        return new BoardPlacement(column, line, tags);
    }

    private static (string Column, string Line, string? Tag) Where(BoardEntry entry, int mostRounds, TimeZoneInfo zone)
    {
        if (entry.IsOwnerStep)
        {
            // Only a step that can be done now needs him; any other is in Queued, with what it
            // waits for by OwnerSteps, the words the list of what needs him says it in.
            var waits = entry.StepWaits ?? (entry.WaitsFor.Count > 0 ? $"Waits for {CardPicker.Listed(entry.WaitsFor)}" : null);
            return waits is not null
                ? (BoardColumns.Queued, waits, YourStep)
                : (BoardColumns.NeedsYou, "Nothing blocks it", YourStep);
        }

        if (entry.State is null)
        {
            return entry.Open
                ? (BoardColumns.Backlog, "Not started", null)
                : (BoardColumns.Done, $"Closed by hand · {Day(entry, zone)}", null);
        }

        return entry.State switch
        {
            "ignored" => (BoardColumns.Backlog, entry.Reason ?? Ignored, Ignored),
            "queued" => (BoardColumns.Queued, entry.Reason ?? "Queued", null),
            "held" => (BoardColumns.Queued, Held, Held),
            "reading" => (BoardColumns.InProgress, "Being read", null),
            "building" => (BoardColumns.InProgress, "Building", null),
            "checking" => (BoardColumns.InProgress, "Checking", null),
            // A review reads what the last fix round left, so it carries that round's number; the
            // first, before any round, has none.
            "reviewing" => (BoardColumns.InProgress, entry.FixRounds > 0 ? Rounds("Review", entry.FixRounds, mostRounds) : "Review", null),
            "fixing" => (BoardColumns.InProgress, entry.FixRound is { } round ? Rounds("Fixing", round, mostRounds) : "Fixing your comment", null),
            // Dev flow's turn while its merge check is due, its recheck waits or runs, or its
            // conflict is an agent's: in progress, its reason the line.
            "waiting_for_owner" when entry.DevFlowsTurn => (BoardColumns.InProgress, entry.Reason ?? Merging.MergeCheck.Checking, null),
            "waiting_for_owner" => (BoardColumns.NeedsYou, entry.Reason ?? "Approved. Waits for your merge", null),
            "needs_answers" => (BoardColumns.NeedsYou, "Waits for your answers", null),
            "refused" => (BoardColumns.NeedsYou, "Too thin to build: edit or comment on it", null),
            "stopped" => (BoardColumns.NeedsYou, entry.Reason ?? "Stopped", null),
            "done" => (BoardColumns.Done, $"Merged · {Day(entry, zone)}", null),
            _ => throw new ArgumentOutOfRangeException(nameof(entry), entry.State, "not a card's state"),
        };
    }

    /// <summary>
    /// Where the card of <paramref name="feature"/>'s last job, the review and landing of the whole
    /// feature, is, by the table in "The board" in devflow/README.md. It waits in Queued for the
    /// cards Dev flow builds that are not done, by <paramref name="cards"/>, the feature's, named in
    /// their order; the owner's step is neither named nor waited for, since a feature is reviewed
    /// and landed without it. It carries no tag: its lane's header says the rest.
    /// </summary>
    /// <param name="cards">The feature's cards, in any order.</param>
    /// <param name="mostRounds">The fix rounds the project gives a whole feature.</param>
    /// <param name="zone">The user's zone, which a date is said in.</param>
    /// <exception cref="ArgumentOutOfRangeException">A state with no row in the table.</exception>
    public static BoardPlacement OfFeature(BoardFeature feature, IEnumerable<BoardEntry> cards, int mostRounds, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(zone);
        List<string> left = [.. cards
            .Where(card => card.State != "done" && !card.IsOwnerStep)
            .OrderBy(card => card.Position)
            .ThenBy(card => card.Number)
            .Select(card => string.Create(CultureInfo.InvariantCulture, $"#{card.Number}"))];
        var waits = left.Count > 0 ? $"Waits for {CardPicker.Listed(left)}" : null;
        var (column, line) = feature.State switch
        {
            BoardLanes.NotStarted or "ignored" => (BoardColumns.Backlog, "Waits for its cards"),
            "queued" => (BoardColumns.Queued, waits ?? feature.Reason ?? "Queued"),
            "held" => (BoardColumns.Queued, waits ?? Held),
            "building" => (BoardColumns.Queued, waits ?? "Its cards are done. Next: the whole feature"),
            "bringing_in" => (BoardColumns.InProgress, "Bringing in the default branch"),
            "resolving" => (BoardColumns.InProgress, "Resolving a conflict"),
            // As a card's review, it carries the round the last fix left, and none before any.
            "reviewing" => (BoardColumns.InProgress, feature.FixRounds > 0 ? Rounds("Reviewing", feature.FixRounds, mostRounds) : "Reviewing"),
            "fixing" => (BoardColumns.InProgress, feature.FixRound is { } round ? Rounds("Fixing", round, mostRounds) : "Fixing"),
            "waiting_for_owner" when WaitsForCi(feature.Reason) => (BoardColumns.InProgress, "Waits for CI"),
            "waiting_for_owner" => (BoardColumns.NeedsYou, feature.Reason ?? "Waits for you"),
            "ready" => (BoardColumns.NeedsYou, "Approved. Merge it from Needs you"),
            "merged" => (BoardColumns.Done, $"Merged · {Day(feature.ChangedAt, zone)}"),
            "closed" => (BoardColumns.Done, "Closed"),
            _ => throw new ArgumentOutOfRangeException(nameof(feature), feature.State, "not a feature's state"),
        };
        return new BoardPlacement(column, line, []);
    }

    /// <summary>Whether a feature waiting for the owner waits only for CI on its head: CI running,
    /// not reported yet, or its failed jobs running again. Everything else is the owner's.</summary>
    private static bool WaitsForCi(string? reason) =>
        reason is Merging.MergeCheck.CiRunning or Merging.MergeCheck.CiNotYet
        || (reason?.EndsWith(Merging.CiRerun.RunningAgain, StringComparison.Ordinal) ?? false);

    private static string Rounds(string what, int round, int most) =>
        string.Create(CultureInfo.InvariantCulture, $"{what}, round {round} of {most}");

    /// <summary>The day it ended, in the user's zone, as <c>1 Dec</c>.</summary>
    private static string Day(BoardEntry entry, TimeZoneInfo zone) =>
        entry.EndedAt is { } at
            ? Day(at, zone)
            : throw new ArgumentException("a card or issue in Done has when it ended", nameof(entry));

    /// <summary>A day in the user's zone, as <c>1 Dec</c>, the way every date on the board is said.</summary>
    /// <param name="at">The moment.</param>
    /// <param name="zone">The user's zone.</param>
    public static string Day(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("d MMM", CultureInfo.InvariantCulture);
}