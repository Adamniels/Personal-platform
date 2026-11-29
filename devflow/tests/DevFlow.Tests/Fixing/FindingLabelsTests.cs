using DevFlow.Fixing;
using DevFlow.Protocol;

namespace DevFlow.Tests.Fixing;

/// <summary>
/// The labels a fix's replies name, as Settled in the slice "Replies name the finding they answer":
/// <c>B1, B2, …</c> for a review's blocking findings and <c>N1, N2, …</c> for its nits, each in the
/// order the review lists them, and <c>C1, C2, …</c> for the owner's comments in the order they are
/// handed over, made in one place so the brief, the check and the re-review agree. See "Fixing" in
/// devflow/README.md.
/// </summary>
public sealed class FindingLabelsTests
{
    [Fact]
    public void LabelsBlockingNitsAndCommentsInTheirOrder()
    {
        ReviewFinding[] findings =
        [
            Finding(false, "A name reads oddly"),
            Finding(true, "The empty state is read once"),
            Finding(true, "No test empties the list"),
            Finding(false, "A comment is stale"),
        ];

        var labels = FindingLabels.Of(findings, ["Name it EmptyList.", "Keep the old order."]);

        // Each finding keeps its place in the review, blocking and nits counted apart.
        Assert.Equal(
            [("N1", "A name reads oddly"), ("B1", "The empty state is read once"), ("B2", "No test empties the list"), ("N2", "A comment is stale")],
            labels.Findings.Select(finding => (finding.Label, finding.Finding.What)));
        Assert.Equal(
            [("C1", "Name it EmptyList."), ("C2", "Keep the old order.")],
            labels.Comments.Select(comment => (comment.Label, comment.Text)));

        // What must be answered: every blocking finding and every comment, never a nit.
        Assert.Equal(["B1", "B2", "C1", "C2"], labels.Owed);

        // A fix from an owner's comment alone has only C labels.
        var comment = FindingLabels.Of([], ["Name it EmptyList."]);
        Assert.Empty(comment.Findings);
        Assert.Equal(["C1"], comment.Owed);
        Assert.Equal(["C1"], comment.Comments.Select(labelled => labelled.Label));
    }

    private static ReviewFinding Finding(bool blocking, string what) => new(blocking, "web/src/list.tsx", 1, what, "It matters.");
}