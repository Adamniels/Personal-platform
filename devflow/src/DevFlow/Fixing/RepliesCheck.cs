using System.Text.Json;

using Dapper;

using DevFlow.Protocol;
using DevFlow.Reviews;

using Npgsql;

namespace DevFlow.Fixing;

/// <summary>
/// The check of a fix's replies against what its run was handed, as Settled in the slice "Replies
/// name the finding they answer": one reply to each <c>B</c>, each <c>C</c> and each <c>F</c> label, none to a label
/// that was not handed over, and never two to one label; a nit may go unanswered. A report that
/// fails it does not match its form. What was handed over is read from what the run recorded, the
/// review it answers, the owner's comments and the failed CI, never from the agent's report, and labelled by
/// <see cref="FindingLabels"/>, as the brief labelled it. See "Fixing" in devflow/README.md.
/// </summary>
public static class RepliesCheck
{
    /// <summary>What is wrong with <paramref name="replies"/> against <paramref name="labels"/>, the
    /// labels the fix was handed, naming the label; null when nothing is. The first reply to a label
    /// not handed over or answered twice, in the replies' order, and then the first label owed no
    /// reply, in the labels' order.</summary>
    public static string? Problem(IReadOnlyList<ReportReply> replies, FindingLabels labels)
    {
        ArgumentNullException.ThrowIfNull(replies);
        ArgumentNullException.ThrowIfNull(labels);
        var known = labels.All.ToHashSet(StringComparer.Ordinal);
        var answered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reply in replies)
        {
            if (!known.Contains(reply.To))
            {
                return $"replies: {reply.To} is not a label this fix was given";
            }

            if (!answered.Add(reply.To))
            {
                return $"replies: two replies to {reply.To}";
            }
        }

        return labels.Owed.FirstOrDefault(label => !answered.Contains(label)) is { } missing
            ? $"replies: no reply to {missing}"
            : null;
    }

    /// <summary>
    /// The labels a fix run of <paramref name="kind"/> was handed, read inside
    /// <paramref name="transaction"/>, which runs as its user, from what the run recorded: the
    /// findings of <paramref name="reviewId"/>, the review it answers, none when it answers the
    /// owner's comment alone, from where its kind keeps them, a card's in <c>reviews</c>, a
    /// feature's in <c>feature_reviews</c> and a setup's in its review run's report; and
    /// <paramref name="comments"/>, the owner's comments it recorded as JSON, none when null; and the
    /// jobs of <paramref name="ciFailureId"/>, the <c>ci_failures</c> row of <paramref name="projectId"/>
    /// it answers, none when null.
    /// </summary>
    internal static async Task<FindingLabels> Handed(NpgsqlTransaction transaction, Guid projectId, string kind, Guid? reviewId, string? comments, Guid? ciFailureId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        IReadOnlyList<ReviewFinding> findings = [];
        if (reviewId is { } id)
        {
            findings = kind switch
            {
                Job.Fix => (await ReviewStore.Of(transaction, id, cancellationToken))?.Verdict.Findings,
                Job.FeatureFix => (await FeatureReviewStore.Of(transaction, id, cancellationToken))?.Verdict.Findings,
                _ => await SetupReviewFindings(transaction, id, cancellationToken),
            } ?? [];
        }

        var handed = comments is null ? [] : JsonSerializer.Deserialize<List<string>>(comments) ?? [];
        // The jobs as they were kept, read from the row the run recorded, as its brief read them.
        var jobs = ciFailureId is { } failure ? (await CiFixes.Failed(transaction, projectId, failure, cancellationToken))?.Jobs : null;
        return FindingLabels.Of(findings, handed, jobs);
    }

    /// <summary>The findings of the setup's review run <paramref name="runId"/>, read from its report
    /// as the setup's fix is claimed; null when it has none in its form.</summary>
    private static async Task<IReadOnlyList<ReviewFinding>?> SetupReviewFindings(NpgsqlTransaction transaction, Guid runId, CancellationToken cancellationToken)
    {
        var report = await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "SELECT report::text FROM runs WHERE id = @runId",
            new { runId },
            transaction,
            cancellationToken: cancellationToken));
        if (report is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(report);
        return ReviewVerdict.TryRead(document.RootElement, out var verdict, out _) ? verdict.Findings : null;
    }
}