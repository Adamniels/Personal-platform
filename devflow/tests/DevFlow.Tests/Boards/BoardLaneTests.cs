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
        BoardLanes.Build(features, entries, MostRounds, now ?? Now, Stockholm);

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
        Assert.Equal([2, 1, 1, 0, 1], board.Columns.Select(column => column.Count));
        Assert.Equal([10, 20, null], LaneNumbers(board));

        // A labelled feature: its cards in sub-issue order, its state and how many merged.
        var feature = board.Lanes[0];
        Assert.Equal(("feature", "Feature 10", "https://github.com/Adamniels/Personal-platform/issues/10", "building", false), (feature.Kind, feature.Title, feature.WebUrl, feature.State, feature.Collapsed));
        Assert.Equal(new BoardProgress(1, 3), feature.Progress);
        Assert.Equal([12, 11, 13], feature.Cards.Select(card => card.Number));
        Assert.Equal(["in_progress", "done", "queued"], feature.Cards.Select(card => card.Column));
        Assert.Equal(["review"], feature.Actions);
        // Every one of them is a card, and it has not merged.
        Assert.All(feature.Cards, card => Assert.True(card.Card));
        Assert.Null(feature.MergedOn);

        // An unlabelled issue with sub-issues: a lane not started, its sub-issues in Backlog.
        var notStarted = board.Lanes[1];
        Assert.Equal(("feature", "Issue 20", "not_started", (BoardProgress?)null), (notStarted.Kind, notStarted.Title, notStarted.State, notStarted.Progress));
        Assert.Equal([21, 22], notStarted.Cards.Select(card => card.Number));
        Assert.All(notStarted.Cards, card => Assert.Equal(("backlog", "Not started"), (card.Column, card.Line)));
        Assert.Equal(["start", "review"], notStarted.Actions);
        Assert.All(notStarted.Cards, card => Assert.Equal(["review"], card.Actions));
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
    public void DoneOnTheirOwnIsNewestFirst()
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
                // A feature's Done keeps its sub-issue order.
                Card(11, "done") with { Feature = 10, Position = 1, Open = false, Started = true, EndedAt = Now.AddDays(-4) },
                Card(12, "done") with { Feature = 10, Position = 2, Open = false, Started = true, EndedAt = Now.AddDays(-1) },
            ]);

        var own = board.Lanes[^1];
        // Done under "On their own" by when it ended, newest first; every other cell as before.
        Assert.Equal([6, 2, 3, 1], own.Cards.Where(card => card.Column == "done").Select(card => card.Number));
        Assert.Equal([5, 4], own.Cards.Where(card => card.Column != "done").Select(card => card.Number));
        Assert.Equal([11, 12], board.Lanes[0].Cards.Select(card => card.Number));
    }

    [Fact]
    public void ALabelledSubIssueOfAnUnlabelledParentIsOnItsOwn()
    {
        var board = Build([], [Issue(20) with { SubIssues = 2 }, Card(21) with { Parent = 20 }, Issue(22) with { Parent = 20 }]);

        Assert.Equal([20, null], LaneNumbers(board));
        Assert.Equal([22], board.Lanes[0].Cards.Select(card => card.Number));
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
        Assert.Equal([11, 12], finished.Cards.Select(card => card.Number));
        Assert.Empty(finished.Actions);
        // The day it merged, in the user's zone, which its folded line says.
        Assert.Equal("20 Nov", finished.MergedOn);
        Assert.Equal([13], board.Lanes[1].Cards.Select(card => card.Number));
        // A collapsed lane's cards count in their column.
        Assert.Equal(3, board.Columns.Single(column => column.Key == "done").Count);

        // 14 days after it merged it is not answered at all.
        var later = Build([Feature(10, "merged", startedAt: merged.AddDays(-30), changedAt: merged)], entries, now: merged.AddDays(14));
        Assert.Equal([null], LaneNumbers(later));
        Assert.Equal(0, later.Columns.Single(column => column.Key == "done").Count);
    }
}