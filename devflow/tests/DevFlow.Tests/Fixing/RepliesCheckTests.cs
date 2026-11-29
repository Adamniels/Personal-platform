using DevFlow.Fixing;
using DevFlow.Protocol;

namespace DevFlow.Tests.Fixing;

/// <summary>
/// A fix's replies checked against what the run was handed, as Settled in the slice "Replies name
/// the finding they answer": one reply to every <c>B</c> and <c>C</c> label, none to a label that
/// was not handed over and never two to one label; a nit may go unanswered. A reply that fails is a
/// report that does not match its form, with the reason naming the label. See "Fixing" in
/// devflow/README.md.
/// </summary>
public sealed class RepliesCheckTests
{
    [Fact]
    public void EveryBlockingFindingAndCommentNeedsOneReply()
    {
        // A review of a nit, two blocking findings and a nit, and two of the owner's comments:
        // N1, B1, B2, N2, C1 and C2.
        var labels = FindingLabels.Of(
            [Finding(false, "A name reads oddly"), Finding(true, "The empty state is read once"),
             Finding(true, "No test empties the list"), Finding(false, "A comment is stale")],
            ["Name it EmptyList.", "Keep the old order."]);

        // Every B and C answered once, and a nit answered or not, passes.
        Assert.Null(RepliesCheck.Problem(Replies("B1", "B2", "C1", "C2"), labels));
        Assert.Null(RepliesCheck.Problem(Replies("N1", "B1", "B2", "N2", "C1", "C2"), labels));

        // A missing B or C reply fails, naming it.
        Assert.Equal("replies: no reply to B2", RepliesCheck.Problem(Replies("B1", "C1", "C2"), labels));
        Assert.Equal("replies: no reply to C2", RepliesCheck.Problem(Replies("B1", "B2", "C1"), labels));

        // A reply to a label that was not handed over fails, naming it.
        Assert.Equal("replies: B3 is not a label this fix was given", RepliesCheck.Problem(Replies("B1", "B2", "B3", "C1", "C2"), labels));
        Assert.Equal("replies: N3 is not a label this fix was given", RepliesCheck.Problem(Replies("B1", "B2", "N3", "C1", "C2"), labels));

        // Two replies to one label fail, a nit's as much as a blocking finding's.
        Assert.Equal("replies: two replies to B1", RepliesCheck.Problem(Replies("B1", "B1", "B2", "C1", "C2"), labels));
        Assert.Equal("replies: two replies to N1", RepliesCheck.Problem(Replies("N1", "N1", "B1", "B2", "C1", "C2"), labels));

        // A fix from the owner's comment alone owes C1 and has no B to answer.
        var comment = FindingLabels.Of([], ["Name it EmptyList."]);
        Assert.Null(RepliesCheck.Problem(Replies("C1"), comment));
        Assert.Equal("replies: no reply to C1", RepliesCheck.Problem(Replies(), comment));
        Assert.Equal("replies: B1 is not a label this fix was given", RepliesCheck.Problem(Replies("B1", "C1"), comment));
    }

    private static ReviewFinding Finding(bool blocking, string what) => new(blocking, "web/src/list.tsx", 1, what, "It matters.");

    private static ReportReply[] Replies(params string[] labels) => [.. labels.Select(label => new ReportReply(label, "Answered."))];
}