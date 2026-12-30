using DevFlow.Boards;

using static DevFlow.Tests.Boards.BoardSupport;

namespace DevFlow.Tests.Boards;

/// <summary>
/// <c>BoardLanes.Build</c>: the lanes, their order, their cards' order, and what is kept 14 days; see
/// "The board" in devflow/README.md.
/// </summary>
public sealed class BoardLaneTests
{
    private static BoardFeature Feature(int number, string state, DateTimeOffset? startedAt = null, DateTimeOffset? changedAt = null) =>
        new(number, $"Feature {number}", $"https://github.com/Adamniels/Personal-platform/issues/{number}", state, false, startedAt, changedAt ?? Now.AddDays(-1));

    private static Board Build(IReadOnlyList<BoardFeature> features, IReadOnlyList<BoardEntry> entries, DateTimeOffset? now = null) =>
        BoardLanes.Build(features, entries, MostRounds, MostFeatureRounds, now ?? Now, Stockholm);

    private static int?[] LaneNumbers(Board board) => [.. board.Lanes.Select(lane => lane.Number)];

    [Fact]
    public void AFeatureIsALane()
    {
        var board = Build(
            [Feature(10, "building", startedAt: Now.AddDays(-2))],
            [
                Card(11, "done") with { Feature = 10, Position = 2, Open = false, Started = true, EndedAt = Now.AddDays(-1) },
                Card(12, "building") with { Feature = 10, Position = 1 },
                Card(13) with { Feature = 10, Position = 3 },
                Issue(20) with { SubIssues = 2 },
                Issue(22) with { Parent = 20 },
                Issue(21) with { Parent = 20 },
            ]);

        Assert.Equal(["backlog", "queued", "in_progress", "needs_you", "done"], board.Columns.Select(column => column.Key));
        Assert.Equal([3, 2, 1, 0, 1], board.Columns.Select(column => column.Count));
        Assert.Equal([10, 20, null], LaneNumbers(board));

        // A labelled feature: its cards in sub-issue order, those done after the rest, its state
        // and how many merged.
        var feature = board.Lanes[0];
        Assert.Equal(("feature", "Feature 10", "https://github.com/Adamniels/Personal-platform/issues/10", "building", false), (feature.Kind, feature.Title, feature.WebUrl, feature.State, feature.Collapsed));
        Assert.Equal(new BoardProgress(1, 3), feature.Progress);
        Assert.Equal([12, 13, 11, 10], feature.Cards.Select(card => card.Number));
        Assert.Equal(["in_progress", "queued", "done", "queued"], feature.Cards.Select(card => card.Column));
        Assert.Equal(["review"], feature.Actions);
        // Every one of them but the whole feature is a card, and it has not merged.
        Assert.All(feature.Cards.SkipLast(1), card => Assert.True(card.Card));
        Assert.Null(feature.MergedOn);

        // An unlabelled issue with sub-issues: a lane not started, its sub-issues in Backlog.
        var notStarted = board.Lanes[1];
        Assert.Equal(("feature", "Issue 20", "not_started", (BoardProgress?)null), (notStarted.Kind, notStarted.Title, notStarted.State, notStarted.Progress));
        Assert.Equal([21, 22, 20], notStarted.Cards.Select(card => card.Number));
        Assert.All(notStarted.Cards.SkipLast(1), card => Assert.Equal(("backlog", "Not started"), (card.Column, card.Line)));
        Assert.Equal(["start", "review"], notStarted.Actions);
        Assert.All(notStarted.Cards.SkipLast(1), card => Assert.Equal(["review"], card.Actions));
        // An issue that is no card says so, since it has no card's page.
        Assert.All(notStarted.Cards, card => Assert.False(card.Card));
    }

    [Fact]
    public void CardsOnTheirOwnAreTheLastLane()
    {
        var board = Build(
            [
                Feature(30, "building", startedAt: Now.AddDays(-1)),
                Feature(40, "reviewing", startedAt: Now.AddDays(-3)),
                Feature(50, "queued"),
                Feature(60, "held"),
                Feature(70, "merged", changedAt: Now.AddDays(-1)),
                Feature(80, "merged", changedAt: Now.AddDays(-2)),
            ],
            [
                Issue(55) with { SubIssues = 1 },
                Card(5) with { Priority = "low" },
                Card(3),
                Card(7) with { Priority = "high" },
                Card(4) with { Priority = "high" },
                Card(2),
                Issue(9),
            ]);

        // Started features by when they started, then those not started, newest issue first, then
        // finished ones, then the cards on their own.
        Assert.Equal([40, 30, 60, 55, 50, 70, 80, null], LaneNumbers(board));
        var own = board.Lanes[^1];
        Assert.Equal(("own", "On their own", (string?)null, (string?)null, (BoardProgress?)null, false), (own.Kind, own.Title, own.WebUrl, own.State, own.Progress, own.Collapsed));
        Assert.Empty(own.Actions);

        // In the order they are handed out: high, normal, low, each oldest first.
        Assert.Equal([4, 7, 2, 3, 9, 5], own.Cards.Select(card => card.Number));
    }

    [Fact]
    public void DoneIsNewestFirstInEveryLane()
    {
        var board = Build(
            [Feature(10, "building", startedAt: Now.AddDays(-5))],
            [
                Card(1, "done") with { Open = false, Started = true, EndedAt = Now.AddDays(-3), Priority = "high" },
                Card(2, "done") with { Open = false, Started = true, EndedAt = Now.AddDays(-1) },
                Issue(3) with { Open = false, EndedAt = Now.AddDays(-2) },
                Card(4) with { Priority = "low" },
                Card(5),
                Card(6, "done") with { Open = false, Started = true, EndedAt = Now.AddHours(-1), Priority = "low" },
                // A feature's Done is newest first too, so the two the page shows are the latest.
                Card(11, "done") with { Feature = 10, Position = 1, Open = false, Started = true, EndedAt = Now.AddDays(-4) },
                Card(12, "done") with { Feature = 10, Position = 2, Open = false, Started = true, EndedAt = Now.AddDays(-1) },
            ]);

        var own = board.Lanes[^1];
        // Done by when it ended, newest first, in every lane; every other cell as before.
        Assert.Equal([6, 2, 3, 1], own.Cards.Where(card => card.Column == "done").Select(card => card.Number));
        Assert.Equal([5, 4], own.Cards.Where(card => card.Column != "done").Select(card => card.Number));
        Assert.Equal([12, 11, 10], board.Lanes[0].Cards.Select(card => card.Number));
    }

    [Fact]
    public void ALabelledSubIssueOfAnUnlabelledParentIsOnItsOwn()
    {
        var board = Build([], [Issue(20) with { SubIssues = 2 }, Card(21) with { Parent = 20 }, Issue(22) with { Parent = 20 }]);

        Assert.Equal([20, null], LaneNumbers(board));
        Assert.Equal([22, 20], board.Lanes[0].Cards.Select(card => card.Number));
        var own = Assert.Single(board.Lanes[1].Cards);
        Assert.Equal((21, "queued", "Sub-issue of #20"), (own.Number, own.Column, Joined(own.Tags)));
    }

    [Fact]
    public void AFinishedFeatureCollapsesAndLeaves()
    {
        var merged = Now.AddDays(-13);
        IReadOnlyList<BoardEntry> entries =
        [
            // Landed long before the feature merged: kept with it, collapsed.
            Card(11, "done") with { Feature = 10, Position = 1, Open = false, Started = true, EndedAt = merged.AddDays(-20) },
            Card(12, "done") with { Feature = 10, Position = 2, Open = false, Started = true, EndedAt = merged },
            // Done on their own: kept 14 days.
            Card(13, "done") with { Open = false, Started = true, EndedAt = Now.AddDays(-13) },
            Issue(14) with { Open = false, EndedAt = Now.AddDays(-15) },
        ];

        var board = Build([Feature(10, "merged", startedAt: merged.AddDays(-30), changedAt: merged)], entries);

        Assert.Equal([10, null], LaneNumbers(board));
        var finished = board.Lanes[0];
        Assert.True(finished.Collapsed);
        Assert.Equal(("merged", new BoardProgress(2, 2)), (finished.State, finished.Progress));
        Assert.Equal([12, 11, 10], finished.Cards.Select(card => card.Number));
        Assert.Empty(finished.Actions);
        // The day it merged, in the user's zone, which its folded line says.
        Assert.Equal("20 Nov", finished.MergedOn);
        Assert.Equal([13], board.Lanes[1].Cards.Select(card => card.Number));
        // A collapsed lane's cards count in their column.
        Assert.Equal(4, board.Columns.Single(column => column.Key == "done").Count);

        // 14 days after it merged it is not answered at all.
        var later = Build([Feature(10, "merged", startedAt: merged.AddDays(-30), changedAt: merged)], entries, now: merged.AddDays(14));
        Assert.Equal([null], LaneNumbers(later));
        Assert.Equal(0, later.Columns.Single(column => column.Key == "done").Count);
    }

    /// <summary>The owner's step left open after the merge keeps its feature's lane unfolded, past
    /// the 14 days, with the step in Needs you, not among the done cards; closed, the lane folds and
    /// leaves as any finished feature's.</summary>
    [Fact]
    public void AMergedFeatureWithAnOpenStepStaysUnfolded()
    {
        var merged = Now.AddDays(-20);
        var feature = Feature(10, "merged", startedAt: merged.AddDays(-30), changedAt: merged);
        BoardEntry built = Card(11, "done") with { Feature = 10, Position = 1, Open = false, Started = true, EndedAt = merged };
        BoardEntry step = Card(12, "owner_step") with { Feature = 10, Position = 2 };

        var board = Build([feature], [built, step]);

        Assert.Equal([10, null], LaneNumbers(board));
        var lane = board.Lanes[0];
        Assert.False(lane.Collapsed);
        Assert.Equal("needs_you", lane.Cards.Single(card => card.Number == 12 && !card.WholeFeature).Column);
        Assert.Equal("done", lane.Cards.Single(card => card.Number == 11).Column);

        // Closed by the owner, its card goes and the lane leaves with the 14 days passed.
        Assert.Equal([null], LaneNumbers(Build([feature], [built])));
    }

    [Fact]
    public void AFeatureHasACardForTheWholeOfIt()
    {
        var board = Build(
            [
                Feature(10, "building", startedAt: Now.AddDays(-2)),
                Feature(20, "queued"),
                Feature(30, "reviewing", startedAt: Now.AddDays(-3)),
                Feature(40, "ready", startedAt: Now.AddDays(-4)),
                Feature(50, "merged", changedAt: Now.AddDays(-1)),
            ],
            [
                Card(11, "building") with { Feature = 10, Position = 1 },
                Card(12) with { Feature = 10, Position = 2 },
                Card(21) with { Feature = 20, Position = 1 },
                Card(31, "done") with { Feature = 30, Position = 1, Open = false, Started = true, EndedAt = Now.AddDays(-1) },
                Card(41, "done") with { Feature = 40, Position = 1, Open = false, Started = true, EndedAt = Now.AddDays(-1) },
                Card(51, "done") with { Feature = 50, Position = 1, Open = false, Started = true, EndedAt = Now.AddDays(-2) },
                Issue(60) with { SubIssues = 1 },
                Issue(61) with { Parent = 60 },
                Card(70),
                Issue(71),
            ]);

        Assert.Equal([40, 30, 10, 60, 20, 50, null], LaneNumbers(board));
        foreach (var lane in board.Lanes.Where(lane => lane.Kind == "feature"))
        {
            // Exactly one, last, the feature's number, no card's page and nothing to act on.
            var whole = Assert.Single(lane.Cards, card => card.WholeFeature);
            Assert.Same(whole, lane.Cards[^1]);
            Assert.Equal((lane.Number, "The whole feature", lane.WebUrl, false), (whole.Number, whole.Title, whole.WebUrl, whole.Card));
            Assert.Empty(whole.Actions);
            Assert.Empty(whole.Tags);
            Assert.Null(whole.Merge);
        }

        Assert.Equal(
            [("needs_you", "Approved. Merge it from Needs you"), ("in_progress", "Reviewing"), ("queued", "Waits for #11 and #12"), ("backlog", "Waits for its cards"), ("queued", "Waits for #21"), ("done", "Merged · 2 Dec")],
            board.Lanes.Where(lane => lane.Kind == "feature").Select(lane => (lane.Cards[^1].Column, lane.Cards[^1].Line)));
        Assert.DoesNotContain(board.Lanes[^1].Cards, card => card.WholeFeature);
        Assert.Equal([70, 71], board.Lanes[^1].Cards.Select(card => card.Number));

        // The lane's progress stays its own cards.
        Assert.Equal(new BoardProgress(0, 2), board.Lanes[2].Progress);
        Assert.Equal(new BoardProgress(1, 1), board.Lanes[0].Progress);
    }

    [Fact]
    public void TheColumnsCountTheWholeFeature()
    {
        IReadOnlyList<BoardEntry> done =
        [
            Card(11, "done") with { Feature = 10, Position = 1, Open = false, Started = true, EndedAt = Now.AddDays(-1) },
            Card(12, "done") with { Feature = 10, Position = 2, Open = false, Started = true, EndedAt = Now.AddDays(-1) },
        ];
        foreach (var state in new[] { "reviewing", "fixing" })
        {
            var board = Build([Feature(10, state, startedAt: Now.AddDays(-2))], done);
            Assert.Equal([0, 0, 1, 0, 2], board.Columns.Select(column => column.Count));
        }
    }
}