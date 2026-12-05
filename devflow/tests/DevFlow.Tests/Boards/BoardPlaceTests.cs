using DevFlow.Boards;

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
            ("an owner's step card, blocked", Card(18, "owner_step") with { WaitsFor = ["#12"], OwnerStepLabelled = true }, "backlog", "Waits for #12", ["Your step"]),
            ("an owner's step card, free", Card(19, "owner_step") with { OwnerStepLabelled = true }, "needs_you", "Nothing blocks it", ["Your step"]),
            ("an owner's step issue, blocked", Issue(20) with { OwnerStepLabelled = true, WaitsFor = ["#7", "#9"] }, "backlog", "Waits for #7 and #9", ["Your step"]),
            ("an owner's step issue, free", Issue(21) with { OwnerStepLabelled = true }, "needs_you", "Nothing blocks it", ["Your step"]),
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
}