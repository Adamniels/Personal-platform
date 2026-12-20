using System.Text.Json;
using System.Text.RegularExpressions;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Protocol;
using DevFlow.Values;

using Npgsql;

using PlatformData;

namespace DevFlow.Merging;

/// <summary>A job that failed as <c>ci_failures</c> keeps it: its name, where a person reads it,
/// whether any line of its log was recognised as a failure, and the lines kept, those that show
/// what failed, or its log's last ones when none was recognised.</summary>
public sealed record CiFailureJob(string Name, string Address, bool Recognised, string Lines);

/// <summary>
/// Why CI failed for good on a head, read when <see cref="CiReruns.Answer"/> answers a wait that is
/// not tried again: the logs of the GitHub Actions jobs that failed, read as the app through
/// <see cref="ICodeHost.FailedJobs"/>, scrubbed of the project's values, without GitHub's time
/// stamps, and cut to the lines <see cref="CheckFailures"/> recognises, or the last
/// <see cref="LastLines"/> when it recognises none; kept in <c>ci_failures</c>, once per head, named
/// as the re-run is. A log that cannot be read is tried again each minute for
/// <see cref="TriedFor"/>, the card or the feature saying <see cref="Reading"/> meanwhile, and then
/// its wait is as it was. A repository whose installation has not granted Actions, or a head on
/// which no GitHub Actions job failed, keeps nothing, and its wait is as it was. See "Failed CI is
/// run again once" in devflow/README.md and "The merge check" in
/// devflow/docs/devflow-architecture.md.
/// </summary>
public sealed partial class CiFailures(UserDb database, ICodeHost host, ProjectValues values, TimeProvider time, ILogger<CiFailures> log)
{
    /// <summary>What a card or a feature says while a log cannot be read, tried again.</summary>
    public const string Reading = "Dev flow is reading why CI failed; it tries again each minute";

    /// <summary>How long a log that cannot be read is tried again, from the first try.</summary>
    public static readonly TimeSpan TriedFor = TimeSpan.FromMinutes(10);

    /// <summary>The lines of a log kept when none of them is recognised, its last ones.</summary>
    public const int LastLines = 100;

    private const string ReadingState = "reading";
    private const string ReadState = "read";
    private const string UnreadState = "unread";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>
    /// The wait for CI that failed for good on <paramref name="head"/>, <paramref name="wait"/>,
    /// once what failed is read and kept, or when it cannot be, as the summary says; while a log
    /// cannot be read and <see cref="TriedFor"/> has not passed since the first try,
    /// <see cref="Reading"/>, tried again. A head already read or given up on answers
    /// <paramref name="wait"/> with nothing read.
    /// </summary>
    public async Task<MergeDecision.Wait> Read(Guid userId, Guid projectId, Repository repository, string head, CiRerunOf of, MergeDecision.Wait wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(of);
        ArgumentNullException.ThrowIfNull(wait);
        var row = await database.InUserTransaction(userId, transaction => Row(transaction, projectId, head, cancellationToken), cancellationToken);
        if (row is { State: not ReadingState })
        {
            return wait;
        }

        var reading = new MergeDecision.Wait(Reading, TryAgain: true);
        CodeHostResult<IReadOnlyList<FailedJob>> jobs;
        switch (await host.ActionsGranted(userId, repository, cancellationToken))
        {
            case CodeHostResult<bool>.Found { Value: true }:
                jobs = await host.FailedJobs(userId, repository, head, cancellationToken);
                break;
            case CodeHostResult<bool>.Found or CodeHostResult<bool>.NotFound:
                // Not granted: the names alone, as before Dev flow read logs.
                jobs = new CodeHostResult<IReadOnlyList<FailedJob>>.NotFound();
                break;
            default:
                jobs = new CodeHostResult<IReadOnlyList<FailedJob>>.Unavailable(RetryAt: null);
                break;
        }

        var now = Now();
        switch (jobs)
        {
            case CodeHostResult<IReadOnlyList<FailedJob>>.Found { Value: var found } when found.Count > 0 || row is not null:
                var kept = Kept(found, await values.ScrubFor(userId, projectId, cancellationToken));
                await Settle(userId, projectId, head, of, ReadState, kept, now, cancellationToken);
                LogRead(log, projectId, head, kept.Count);
                return wait;
            case CodeHostResult<IReadOnlyList<FailedJob>>.Found:
                return wait;
            case CodeHostResult<IReadOnlyList<FailedJob>>.NotFound:
                if (row is not null)
                {
                    await Settle(userId, projectId, head, of, UnreadState, [], now, cancellationToken);
                }

                return wait;
            default:
                if (row is null)
                {
                    await Begin(userId, projectId, head, of, now, cancellationToken);
                    return reading;
                }

                if (now.UtcDateTime - DateTime.SpecifyKind(row.FirstTriedAt, DateTimeKind.Utc) < TriedFor)
                {
                    return reading;
                }

                await Settle(userId, projectId, head, of, UnreadState, [], now, cancellationToken);
                LogUnread(log, projectId, head);
                return wait;
        }
    }

    /// <summary>
    /// What is kept of <paramref name="jobs"/>, in their order but those with recognised lines
    /// first: each name, address and log scrubbed by <paramref name="scrub"/>, the log whole, before
    /// anything is cut from it; GitHub's time stamps and a tool's colours removed; then the lines
    /// <see cref="CheckFailures.Of"/> recognises, or the last <see cref="LastLines"/>, each line at
    /// most <see cref="CheckFailures.MostLineCharacters"/>, and at most
    /// <see cref="CheckFailures.MostCharacters"/> in all.
    /// </summary>
    public static IReadOnlyList<CiFailureJob> Kept(IReadOnlyList<FailedJob> jobs, ValueScrub scrub)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(scrub);
        return [.. jobs.Select(job =>
        {
            var text = Colour().Replace(Stamp().Replace(scrub.Scrub(job.Log), ""), "");
            var excerpt = CheckFailures.Of(text);
            var recognised = excerpt.Length > 0;
            return new CiFailureJob(
                scrub.Scrub(job.Name),
                scrub.Scrub(job.Address.ToString()),
                recognised,
                CheckFailures.Cut(recognised ? excerpt : Last(text)));
        }).OrderBy(job => job.Recognised ? 0 : 1)];
    }

    /// <summary>The last <see cref="LastLines"/> lines of <paramref name="text"/>, each cut as
    /// <see cref="CheckFailures"/> cuts one.</summary>
    private static string Last(string text)
    {
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Concat(lines.TakeLast(LastLines).Select(line =>
            (line.Length > CheckFailures.MostLineCharacters ? $"{line[..CheckFailures.MostLineCharacters]}…" : line) + "\n"));
    }

    /// <summary>The time stamp GitHub puts before each line of a job's log, and the mark that may
    /// begin the log.</summary>
    [GeneratedRegex(@"^﻿?\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z ?", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Stamp();

    /// <summary>A terminal's colour or other escape a tool prints.</summary>
    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.CultureInvariant)]
    private static partial Regex Colour();

    /// <summary>The head's row as recorded, null when there is none.</summary>
    private static async Task<Recorded?> Row(NpgsqlTransaction transaction, Guid projectId, string head, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<Recorded>(new CommandDefinition(
            "SELECT state AS State, first_tried_at AS FirstTriedAt FROM ci_failures WHERE project_id = @projectId AND head_commit = @head",
            new { projectId, head },
            transaction,
            cancellationToken: cancellationToken));

    /// <summary>A row as recorded, set by property, as Dapper reads a time as a date and time.</summary>
    private sealed class Recorded
    {
        public string State { get; init; } = "";

        public DateTime FirstTriedAt { get; init; }
    }

    /// <summary>The first try that could not read, recorded so the next ones know when it began;
    /// nothing when another check of the head recorded it first.</summary>
    private Task<int> Begin(Guid userId, Guid projectId, string head, CiRerunOf of, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ci_failures (id, project_id, user_id, head_commit, card_number, feature_number, state, first_tried_at)
            VALUES (@id, @projectId, @userId, @head, @card, @feature, 'reading', @now)
            ON CONFLICT (project_id, head_commit) DO NOTHING
            """,
            new { id = Guid.CreateVersion7(now), projectId, userId, head, card = of.CardNumber, feature = of.FeatureNumber, now },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>The head read, or given up on, with <paramref name="jobs"/>: written once, a row
    /// another check settled first being left as it is.</summary>
    private Task<int> Settle(Guid userId, Guid projectId, string head, CiRerunOf of, string state, IReadOnlyList<CiFailureJob> jobs, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ci_failures (id, project_id, user_id, head_commit, card_number, feature_number, state, jobs, first_tried_at, decided_at)
            VALUES (@id, @projectId, @userId, @head, @card, @feature, @state, @jobs::jsonb, @now, @now)
            ON CONFLICT (project_id, head_commit) DO UPDATE SET state = EXCLUDED.state, jobs = EXCLUDED.jobs, decided_at = EXCLUDED.decided_at
            WHERE ci_failures.state = 'reading'
            """,
            new { id = Guid.CreateVersion7(now), projectId, userId, head, card = of.CardNumber, feature = of.FeatureNumber, state, jobs = JsonSerializer.Serialize(jobs, Json), now },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>The time, as Postgres keeps it, to the microsecond.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Read why CI failed on {Head} of project {Project}: {Count} jobs kept")]
    private static partial void LogRead(ILogger logger, Guid project, string head, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read why CI failed on {Head} of project {Project} in ten minutes; it waits with the names alone")]
    private static partial void LogUnread(ILogger logger, Guid project, string head);
}