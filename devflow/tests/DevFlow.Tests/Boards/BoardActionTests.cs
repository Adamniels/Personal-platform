using DevFlow.Boards;

using static DevFlow.Tests.Boards.BoardSupport;

namespace DevFlow.Tests.Boards;

/// <summary>
/// <c>BoardActions.For</c>: what each card and lane offers, by the one rule of "The board" in
/// devflow/README.md.
/// </summary>
public sealed class BoardActionTests
{
    [Fact]
    public void ActionsFollowTheRule()
    {
        var head = new string('a', 40);
        var cards = new (string What, BoardEntry Entry, bool OnItsOwn, string[] Actions)[]
        {
            ("an open issue", Issue(1), true, ["start", "review", "priority"]),
            ("an open issue, labelled", Issue(2) with { PickupLabelled = true }, true, ["review", "priority"]),
            ("an open issue, marked for review", Issue(3) with { ForReview = true }, true, ["start", "unreview", "priority"]),
            ("an owner's step issue", Issue(4) with { OwnerStepLabelled = true }, true, ["review", "priority", "done"]),
            ("a closed issue", Issue(5) with { Open = false, EndedAt = Now }, true, []),
            ("queued", Card(6), true, ["back_to_backlog", "hold", "review", "priority"]),
            ("queued, marked for review", Card(7) with { ForReview = true }, true, ["back_to_backlog", "hold", "unreview", "priority"]),
            ("held", Card(8, "held"), true, ["back_to_backlog", "release", "review", "priority"]),
            ("ignored", Card(9, "ignored"), true, ["review", "priority"]),
            ("an owner's step card", Card(10, "owner_step"), true, ["review", "priority", "done"]),
            ("building", Card(11, "building"), true, ["review"]),
            ("queued again after a send back", Card(12) with { Started = true }, true, ["review"]),
            ("needs answers", Card(13, "needs_answers"), true, ["review"]),
            ("waiting for the merge", Card(14, "waiting_for_owner") with { Merge = new BoardMerge(head, 90, "main", 0) }, true, ["review", "merge", "send_back"]),
            ("waiting for the merge, marked", Card(15, "waiting_for_owner") with { Merge = new BoardMerge(head, 90, "main", 0), ForReview = true }, true, ["unreview", "merge", "send_back"]),
            ("waiting, with no merge offered", Card(16, "waiting_for_owner"), true, ["review"]),
            ("stopped", Card(17, "stopped"), true, ["review"]),
            ("done", Card(18, "done") with { Open = false, EndedAt = Now }, true, []),
            ("a feature's queued card", Card(19) with { Feature = 100, Position = 1 }, false, ["hold", "review"]),
            ("a feature's held card", Card(20, "held") with { Feature = 100, Position = 1 }, false, ["release", "review"]),
            ("a card marked only through its feature", Card(21) with { Feature = 100, Position = 1, FeatureForReview = true }, false, ["hold"]),
            ("a feature's owner's step", Card(22, "owner_step") with { Feature = 100, Position = 1 }, false, ["review", "done"]),
            ("a feature's card waiting for the merge", Card(23, "waiting_for_owner") with { Feature = 100, Position = 1, Merge = new BoardMerge(head, 90, "main", 0) }, false, ["review", "merge", "send_back"]),
            ("an issue in a lane not started", Issue(24) with { Parent = 200 }, false, ["review"]),
        };
        foreach (var row in cards)
        {
            Assert.Equal((row.What, Joined(row.Actions)), (row.What, Joined(BoardActions.For(row.Entry, row.OnItsOwn))));
        }

        var lanes = new (string What, BoardLaneFacts Lane, string[] Actions)[]
        {
            ("not started", new(BoardLanes.NotStarted, false, false), ["start", "review"]),
            ("not started, marked", new(BoardLanes.NotStarted, true, false), ["start", "unreview"]),
            ("queued, no card started", new("queued", false, false), ["back_to_backlog", "hold", "review"]),
            ("held, no card started", new("held", false, false), ["back_to_backlog", "release", "review"]),
            ("ignored", new("ignored", false, false), ["back_to_backlog", "review"]),
            ("building", new("building", false, true), ["review"]),
            ("waiting for the owner, marked", new("waiting_for_owner", true, true), ["unreview"]),
            ("merged", new("merged", false, true), []),
            ("closed", new("closed", false, true), []),
        };
        foreach (var row in lanes)
        {
            Assert.Equal((row.What, Joined(row.Actions)), (row.What, Joined(BoardActions.For(row.Lane))));
        }
    }
}