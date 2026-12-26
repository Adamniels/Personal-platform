using System.Text.RegularExpressions;

using DevFlow.Boards;
using DevFlow.Merging;

using static DevFlow.Tests.Boards.BoardSupport;

namespace DevFlow.Tests.Boards;

/// <summary>
/// <c>BoardPlace.Of</c>: the column, line and tags of each card and issue, by the Settled table of
/// "The board" in devflow/README.md.
/// </summary>
public sealed class BoardPlaceTests
{
    /// <summary>Where the entry is, its tags joined.</summary>
    private static (string Column, string Line, string Tags) Placed(BoardEntry entry, int? subIssueOf = null)
    {
        var placed = BoardPlace.Of(entry, MostRounds, Stockholm, subIssueOf);
        return (placed.Column, placed.Line, Joined(placed.Tags));
    }

    [Fact]
    public void EachStateHasItsColumn()
    {
        var table = new (string What, BoardEntry Entry, string Column, string Line, string[] Tags)[]
        {
            ("an open issue, no pick-up label", Issue(1), "backlog", "Not started", []),
            ("ignored", Card(2, "ignored") with { Reason = "octo-stranger is not a trusted account of this project" }, "backlog", "octo-stranger is not a trusted account of this project", ["Ignored"]),
            ("queued", Card(3), "queued", "Queued", []),
            ("queued, waiting", Card(4) with { Reason = "Waits for #12" }, "queued", "Waits for #12", []),
            ("held", Card(5, "held") with { Reason = "Held by the label devflow-hold" }, "queued", "Held", ["Held"]),
            ("reading", Card(6, "reading"), "in_progress", "Being read", []),
            ("building", Card(7, "building"), "in_progress", "Building", []),
            ("checking", Card(8, "checking"), "in_progress", "Checking", []),
            ("reviewing, after a round", Card(9, "reviewing") with { FixRounds = 2 }, "in_progress", "Review, round 2 of 3", []),
            ("reviewing, before any round", Card(10, "reviewing"), "in_progress", "Review", []),
            ("fixing", Card(11, "fixing") with { FixRounds = 1, FixRound = 1 }, "in_progress", "Fixing, round 1 of 3", []),
            ("fixing the owner's comment", Card(12, "fixing"), "in_progress", "Fixing your comment", []),
            ("waiting for the merge", Card(13, "waiting_for_owner") with { Merge = new BoardMerge(new string('a', 40), 90, "main", 0) }, "needs_you", "Approved. Waits for your merge", []),
            ("waiting, with a reason", Card(14, "waiting_for_owner") with { Reason = "It changes a path you watch" }, "needs_you", "It changes a path you watch", []),
            ("needs answers", Card(15, "needs_answers"), "needs_you", "Waits for your answers", []),
            ("refused", Card(16, "refused"), "needs_you", "Too thin to build: edit or comment on it", []),
            ("stopped", Card(17, "stopped") with { Reason = "The check failed three times" }, "needs_you", "The check failed three times", []),
            ("an owner's step card, blocked", Card(18, "owner_step") with { WaitsFor = ["#12"], OwnerStepLabelled = true }, "queued", "Waits for #12", ["Your step"]),
            ("an owner's step card, free", Card(19, "owner_step") with { OwnerStepLabelled = true }, "needs_you", "Nothing blocks it", ["Your step"]),
            ("an owner's step issue, blocked", Issue(20) with { OwnerStepLabelled = true, WaitsFor = ["#7", "#9"] }, "queued", "Waits for #7 and #9", ["Your step"]),
            ("an owner's step issue, free", Issue(21) with { OwnerStepLabelled = true }, "needs_you", "Nothing blocks it", ["Your step"]),
            ("an owner's step that waits for its feature", Card(25, "owner_step") with { OwnerStepLabelled = true, StepWaits = "Can start when the feature is merged" }, "queued", "Can start when the feature is merged", ["Your step"]),
            ("done", Card(22, "done") with { Open = false, EndedAt = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero) }, "done", "Merged · 1 Dec", []),
            // 23:30 UTC on 29 November is past midnight in Stockholm, the user's zone.
            ("a closed issue", Issue(23) with { Open = false, EndedAt = new DateTimeOffset(2026, 11, 29, 23, 30, 0, TimeSpan.Zero) }, "done", "Closed by hand · 30 Nov", []),
            ("a closed owner's step", Issue(24) with { Open = false, OwnerStepLabelled = true, EndedAt = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero) }, "done", "Closed by hand · 29 Nov", []),
        };

        foreach (var row in table)
        {
            Assert.Equal((row.What, row.Column, row.Line, Joined(row.Tags)), (row.What, Placed(row.Entry).Column, Placed(row.Entry).Line, Placed(row.Entry).Tags));
        }

        // Every state a card can be in is in the table.
        string[] states = ["queued", "reading", "needs_answers", "building", "checking", "reviewing", "fixing", "waiting_for_owner", "done", "stopped", "refused", "held", "ignored", "owner_step"];
        Assert.Empty(states.Except(table.Select(row => row.Entry.State).OfType<string>()));

        // Every card carries the review label's tag, and a priority's, after its own.
        Assert.Equal("For my review, Priority high", Placed(Card(30) with { ForReview = true, Priority = "high" }).Tags);
        Assert.Equal("Held, For my review, Priority low", Placed(Card(31, "held") with { FeatureForReview = true, Priority = "low" }).Tags);
        Assert.Equal("Your step, Sub-issue of #40, Priority high", Placed(Issue(32) with { OwnerStepLabelled = true, Priority = "high" }, subIssueOf: 40).Tags);
    }

    /// <summary>Where the whole feature's card is, for <paramref name="feature"/> with
    /// <paramref name="cards"/>; it carries no tag.</summary>
    private static (string Column, string Line) Whole(BoardFeature feature, params BoardEntry[] cards)
    {
        var placed = BoardPlace.OfFeature(feature, cards, MostFeatureRounds, Stockholm);
        Assert.Empty(placed.Tags);
        return (placed.Column, placed.Line);
    }

    /// <summary>A card of feature 10 at <paramref name="position"/>.</summary>
    private static BoardEntry Of10(int number, int position, string state = "queued") =>
        Card(number, state) with { Feature = 10, Position = position, Open = state != "done", EndedAt = state == "done" ? Now.AddDays(-1) : null };

    [Fact]
    public void TheWholeFeatureWaitsForItsCards()
    {
        // The cards Dev flow builds that are not done, in their order, whatever order they come in;
        // the owner's step, open, is neither named nor holds it.
        BoardEntry[] cards =
        [
            Of10(15, 4),
            Of10(11, 1, "done"),
            Of10(14, 3, "owner_step") with { OwnerStepLabelled = true },
            Of10(12, 2, "building"),
        ];
        Assert.Equal(("queued", "Waits for #12 and #15"), Whole(WholeFeature(10, "building"), cards));
        Assert.Equal(("queued", "Waits for #12 and #15"), Whole(WholeFeature(10, "queued"), cards));
        Assert.Equal(("queued", "Waits for #12 and #15"), Whole(WholeFeature(10, "held"), cards));
        Assert.Equal(("queued", "Waits for #15"), Whole(WholeFeature(10, "building"), [.. cards.Where(card => card.Number != 12)]));

        // With every other card done, only the owner's step left open, it is next.
        BoardEntry[] built = [Of10(11, 1, "done"), Of10(12, 2, "done"), Of10(14, 3, "owner_step") with { OwnerStepLabelled = true }];
        Assert.Equal(("queued", "Its cards are done. Next: the whole feature"), Whole(WholeFeature(10, "building"), built));
    }

    [Fact]
    public void TheWholeFeatureMovesWithItsState()
    {
        var merged = new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
        BoardEntry[] left = [Of10(11, 1, "done"), Of10(12, 2, "building"), Of10(13, 3)];
        BoardEntry[] none = [Of10(11, 1, "done"), Of10(12, 2, "done")];
        var table = new (string What, BoardFeature Feature, BoardEntry[] Cards, string Column, string Line)[]
        {
            ("not started", WholeFeature(10, BoardLanes.NotStarted), [], "backlog", "Waits for its cards"),
            ("ignored", WholeFeature(10, "ignored") with { Reason = "octo-stranger is not a trusted account of this project" }, left, "backlog", "Waits for its cards"),
            ("queued", WholeFeature(10, "queued"), left, "queued", "Waits for #12 and #13"),
            ("held", WholeFeature(10, "held"), left, "queued", "Waits for #12 and #13"),
            ("building, a card left", WholeFeature(10, "building"), left, "queued", "Waits for #12 and #13"),
            ("building, none left", WholeFeature(10, "building"), none, "queued", "Its cards are done. Next: the whole feature"),
            // A state with no row of its own goes where a card's same state goes.
            ("queued, none left", WholeFeature(10, "queued"), [], "queued", "Queued"),
            ("held, none left", WholeFeature(10, "held"), [], "queued", "Held"),
            ("bringing in", WholeFeature(10, "bringing_in"), none, "in_progress", "Bringing in the default branch"),
            ("resolving", WholeFeature(10, "resolving"), none, "in_progress", "Resolving a conflict"),
            ("reviewing, before any round", WholeFeature(10, "reviewing") with { Reason = "To be reviewed as a whole" }, none, "in_progress", "Reviewing"),
            ("reviewing, after a round", WholeFeature(10, "reviewing") with { FixRounds = 1 }, none, "in_progress", "Reviewing, round 1 of 2"),
            ("fixing a round", WholeFeature(10, "fixing") with { FixRounds = 2, FixRound = 2 }, none, "in_progress", "Fixing, round 2 of 2"),
            ("fixing the owner's comment", WholeFeature(10, "fixing") with { FixRounds = 1, Reason = "The developer is answering your comment" }, none, "in_progress", "Fixing"),
            ("waiting for CI to run", WholeFeature(10, "waiting_for_owner") with { Reason = MergeCheck.CiRunning }, none, "in_progress", "Waits for CI"),
            ("waiting for CI to report", WholeFeature(10, "waiting_for_owner") with { Reason = MergeCheck.CiNotYet }, none, "in_progress", "Waits for CI"),
            ("waiting for CI run again", WholeFeature(10, "waiting_for_owner") with { Reason = CiRerun.Running(["build"]) }, none, "in_progress", "Waits for CI"),
            ("ready", WholeFeature(10, "ready"), none, "needs_you", "Approved. Merge it from Needs you"),
            ("waiting for the owner", WholeFeature(10, "waiting_for_owner") with { Reason = "Review rounds used up" }, none, "needs_you", "Review rounds used up"),
            ("CI failed", WholeFeature(10, "waiting_for_owner") with { Reason = "CI failed: build" }, none, "needs_you", "CI failed: build"),
            ("stopped by him", WholeFeature(10, "waiting_for_owner") with { Reason = "You stopped it" }, none, "needs_you", "You stopped it"),
            ("waiting, with no reason", WholeFeature(10, "waiting_for_owner"), none, "needs_you", "Waits for you"),
            ("merged", WholeFeature(10, "merged") with { ChangedAt = merged }, none, "done", "Merged · 13 Dec"),
            ("closed", WholeFeature(10, "closed"), none, "done", "Closed"),
        };

        foreach (var row in table)
        {
            Assert.Equal((row.What, row.Column, row.Line), (row.What, Whole(row.Feature, row.Cards).Column, Whole(row.Feature, row.Cards).Line));
        }

        // Every state a feature can have, as its table allows them, and the board's own, has a row.
        var check = Regex.Match(
            File.ReadAllText(Repository.Path("devflow", "migrations", "0024_features.sql")),
            @"state text NOT NULL CHECK \(state IN \(([^)]*)\)\)");
        Assert.True(check.Success, "the features table's states are read from its CHECK");
        var states = Regex.Matches(check.Groups[1].Value, "'([a-z_]+)'").Select(match => match.Groups[1].Value).Append(BoardLanes.NotStarted).ToList();
        Assert.Equal(13, states.Count);
        Assert.Empty(states.Except(table.Select(row => row.Feature.State)));

        // And a state with no row is refused, never placed somewhere by default.
        Assert.Throws<ArgumentOutOfRangeException>(() => Whole(WholeFeature(10, "dreaming"), none));
    }
}