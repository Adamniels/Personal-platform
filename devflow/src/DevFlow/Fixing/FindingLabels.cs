using System.Globalization;

using DevFlow.Merging;
using DevFlow.Protocol;

namespace DevFlow.Fixing;

/// <summary>A review's finding under its label, <c>B&lt;n&gt;</c> when it blocks and
/// <c>N&lt;n&gt;</c> when it is a nit.</summary>
public sealed record LabelledFinding(string Label, ReviewFinding Finding);

/// <summary>One of the owner's comments under its label, <c>C&lt;n&gt;</c>, exactly as he wrote
/// it.</summary>
public sealed record LabelledComment(string Label, string Text);

/// <summary>A GitHub Actions job that failed under its label, <c>F&lt;n&gt;</c>, as
/// <c>ci_failures</c> kept it.</summary>
public sealed record LabelledJob(string Label, CiFailureJob Job);

/// <summary>
/// The labels of what a fix answers, as Settled in the slice "Replies name the finding they answer":
/// <c>B1, B2, …</c> for the review's blocking findings and <c>N1, N2, …</c> for its nits, each in the
/// order the review lists them, <c>C1, C2, …</c> for the owner's comments in the order they are
/// handed over, and <c>F1, F2, …</c> for the jobs that failed in CI, in the order they were kept,
/// when failed CI started the round. This is the one place they are made, so the fix brief that
/// hands them over, the check of the fix's replies, the re-review's <c>earlier.json</c> and the
/// card's page always agree. A reply names one by its <c>to</c>. See "Fixing" in devflow/README.md.
/// </summary>
/// <param name="Findings">Every finding of the review, in its order, each under its label.</param>
/// <param name="Comments">Every comment, in its order, each under its label.</param>
/// <param name="Jobs">Every failed job, in its order, each under its label.</param>
public sealed record FindingLabels(IReadOnlyList<LabelledFinding> Findings, IReadOnlyList<LabelledComment> Comments, IReadOnlyList<LabelledJob> Jobs)
{
    /// <summary>The labels a fix must answer, each exactly once: every blocking finding's, then every
    /// comment's, then every failed job's. A nit may go unanswered.</summary>
    public IReadOnlyList<string> Owed =>
        [.. Findings.Where(finding => finding.Finding.Blocking).Select(finding => finding.Label), .. Comments.Select(comment => comment.Label), .. Jobs.Select(job => job.Label)];

    /// <summary>Every label there is, in the order they are listed: the findings', the comments',
    /// then the jobs'.</summary>
    public IReadOnlyList<string> All => [.. Findings.Select(finding => finding.Label), .. Comments.Select(comment => comment.Label), .. Jobs.Select(job => job.Label)];

    /// <summary>The labels of <paramref name="findings"/>, a review's in its order, none when the fix
    /// answers no review, of <paramref name="comments"/>, the owner's in the order they are handed
    /// over, and of <paramref name="jobs"/>, the jobs that failed in CI as they were kept, none when
    /// null.</summary>
    public static FindingLabels Of(IReadOnlyList<ReviewFinding> findings, IReadOnlyList<string> comments, IReadOnlyList<CiFailureJob>? jobs = null)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(comments);
        var blocking = 0;
        var nits = 0;
        var labelled = new List<LabelledFinding>(findings.Count);
        foreach (var finding in findings)
        {
            labelled.Add(new LabelledFinding(
                finding.Blocking ? Label('B', ++blocking) : Label('N', ++nits),
                finding));
        }

        return new FindingLabels(
            labelled,
            [.. comments.Select((comment, index) => new LabelledComment(Label('C', index + 1), comment))],
            [.. (jobs ?? []).Select((job, index) => new LabelledJob(Label('F', index + 1), job))]);
    }

    private static string Label(char kind, int number) => string.Create(CultureInfo.InvariantCulture, $"{kind}{number}");
}