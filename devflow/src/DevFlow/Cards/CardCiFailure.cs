using System.Globalization;
using System.Text.Json;

using Dapper;

using Npgsql;

namespace DevFlow.Cards;

/// <summary>A GitHub Actions job that failed on a head, as a page shows it under "Why CI failed".
/// Every text came from GitHub's log, scrubbed of the project's values, and is shown as text.</summary>
/// <param name="Name">The job's name.</param>
/// <param name="Url">Where a person reads it, the job's address as GitHub answered it; null when it
/// is not on <c>https://github.com/</c>, so the page links nowhere else.</param>
/// <param name="Lines">The lines kept: those that show what failed, or the log's last lines when
/// none was recognised.</param>
/// <param name="Recognised">Whether any line of its log was recognised as a failure.</param>
/// <param name="Answer">What the developer answered of it, its reply to the job's <c>F</c> label,
/// when failed CI sent the card back and the fix ended in its form; null otherwise. An agent's
/// words, shown as text.</param>
public sealed record CardCiFailedJob(string Name, string? Url, string Lines, bool Recognised, string? Answer = null);

/// <summary>Why CI failed for good on one of a card's heads, or of a feature's own, as Dev flow read
/// it from the failed jobs' logs. A head whose logs were not read has none. See "Failed CI is run
/// again once" and "A card's page" in devflow/README.md.</summary>
/// <param name="Commit">The head CI failed on, a full commit id.</param>
/// <param name="Jobs">Each job that failed, those with recognised lines first.</param>
/// <param name="ReadAt">When Dev flow read them.</param>
/// <param name="Current">Whether it is the head merging names now, on a card or a feature that has
/// not merged, so its page shows it with that head's CI rather than only in the history.</param>
public sealed record CardCiFailure(string Commit, IReadOnlyList<CardCiFailedJob> Jobs, DateTimeOffset ReadAt, bool Current);

/// <summary>
/// Reads what <c>ci_failures</c> kept for the pages, through the door as the user: each head read,
/// with jobs, never one still being read or given up on, which shows what it does today.
/// </summary>
public static class CardCiFailures
{
    /// <summary>Where a job's link may point: GitHub alone.</summary>
    public const string GitHub = "https://github.com/";

    /// <summary>The replies of the fix that answered a row, as SQL over <c>ci_failures</c>: the
    /// newest fix of it that succeeded, a card's or a whole feature's, whose report Dev flow checked against the row's labels; null
    /// when none did.</summary>
    private const string Answers = """
        (SELECT (r.report->'replies')::text FROM runs r
         WHERE r.project_id = ci_failures.project_id AND r.fix_ci_failure_id = ci_failures.id
           AND r.kind IN ('fix', 'feature_fix') AND r.result = 'succeeded'
         ORDER BY r.finished_at DESC, r.id DESC LIMIT 1)
        """;

    /// <summary>The heads of <paramref name="of"/> whose failed jobs were read, oldest first, each
    /// <see cref="CardCiFailure.Current"/> when it is <paramref name="head"/>, the head merging
    /// names, null when there is none or it merged.</summary>
    internal static async Task<IReadOnlyList<CardCiFailure>> Of(NpgsqlTransaction transaction, Guid projectId, Merging.CiRerunOf of, string? head, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(of);
        var rows = await transaction.Connection!.QueryAsync<Row>(new CommandDefinition(
            $"""
            SELECT head_commit AS HeadCommit, jobs::text AS Jobs, decided_at AS DecidedAt, {Answers} AS Replies
            FROM ci_failures
            WHERE project_id = @projectId AND (card_number = @card OR feature_number = @feature)
              AND state = 'read' AND jobs <> '[]'
            ORDER BY decided_at, id
            """,
            new { projectId, card = of.CardNumber, feature = of.FeatureNumber },
            transaction,
            cancellationToken: cancellationToken));
        return [.. rows.Select(row => Shown(row, string.Equals(row.HeadCommit, head, StringComparison.Ordinal)))];
    }

    /// <summary>Why CI failed on <paramref name="head"/> of the project, as "Waiting for you" shows
    /// it for an item that waits on it; null when its logs were not read.</summary>
    internal static async Task<CardCiFailure?> AtHead(NpgsqlTransaction transaction, Guid projectId, string head, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            $"""
            SELECT head_commit AS HeadCommit, jobs::text AS Jobs, decided_at AS DecidedAt, {Answers} AS Replies
            FROM ci_failures
            WHERE project_id = @projectId AND head_commit = @head AND state = 'read' AND jobs <> '[]'
            """,
            new { projectId, head },
            transaction,
            cancellationToken: cancellationToken));
        return row is null ? null : Shown(row, current: true);
    }

    /// <summary>A job's address as a link, only when it is on <see cref="GitHub"/>.</summary>
    public static string? Link(string address) =>
        address.StartsWith(GitHub, StringComparison.Ordinal) && Uri.TryCreate(address, UriKind.Absolute, out _) ? address : null;

    private static CardCiFailure Shown(Row row, bool current)
    {
        using var document = JsonDocument.Parse(row.Jobs);
        // Each job's answer is the reply to its label, F1 for the first kept, as its fix brief gave them.
        var answers = Replies(row.Replies);
        var jobs = document.RootElement.EnumerateArray().Select((job, at) => new CardCiFailedJob(
            Text(job, "name"),
            Link(Text(job, "address")),
            Text(job, "lines"),
            job.TryGetProperty("recognised", out var recognised) && recognised.ValueKind == JsonValueKind.True,
            answers.GetValueOrDefault(string.Create(CultureInfo.InvariantCulture, $"F{at + 1}")))).ToList();
        return new CardCiFailure(row.HeadCommit, jobs, new DateTimeOffset(DateTime.SpecifyKind(row.DecidedAt ?? default, DateTimeKind.Utc)), current);
    }

    /// <summary>The replies of a fix, as its report holds them, by the label each names; none when
    /// no fix answered.</summary>
    private static Dictionary<string, string> Replies(string? replies)
    {
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (replies is null)
        {
            return answers;
        }

        using var document = JsonDocument.Parse(replies);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return answers;
        }

        foreach (var reply in document.RootElement.EnumerateArray())
        {
            if (reply.ValueKind == JsonValueKind.Object && Text(reply, "to") is { Length: > 0 } to)
            {
                answers.TryAdd(to, Text(reply, "answer"));
            }
        }

        return answers;
    }

    private static string Text(JsonElement job, string name) =>
        job.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    /// <summary>A row as stored, set by property, as Dapper reads a time as a date and time.</summary>
    private sealed class Row
    {
        public string HeadCommit { get; init; } = "";

        public string Jobs { get; init; } = "[]";

        public DateTime? DecidedAt { get; init; }

        public string? Replies { get; init; }
    }
}