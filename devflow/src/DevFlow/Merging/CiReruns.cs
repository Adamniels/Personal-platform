using Dapper;

using DevFlow.CodeHost;
using DevFlow.Projects;

using PlatformData;

namespace DevFlow.Merging;

/// <summary>
/// The one caller of <see cref="CiRerun.Decide"/>, shared by a card's merge check,
/// <see cref="MergeChecker"/>, and a feature's readiness, <see cref="Features.FeatureReadiness"/>:
/// given CI that failed on a head, it reads what the decision needs, records a re-run in
/// <c>ci_reruns</c> before it posts one, posts it as the app, and answers the wait the card or the
/// feature takes; and it records how a re-run came out. Once per head, also concurrently: only the
/// caller whose insert made the row posts. See "Failed CI is run again once" in devflow/README.md
/// and "The merge check" in devflow/docs/devflow-architecture.md.
/// </summary>
public sealed partial class CiReruns(UserDb database, ICodeHost host, TimeProvider time, ILogger<CiReruns> log)
{
    /// <summary>
    /// The wait a card or a feature takes for CI that failed on <paramref name="head"/>, with
    /// <paramref name="failed"/> the names that failed, as <see cref="MergeCheck.FailedChecks"/>
    /// read them, at least one. A head run again already answers by how that went: still running
    /// it failed again now, and is recorded <c>failed</c>; <c>failed</c> stays so; <c>not_run</c>
    /// says it could not be run again; and <c>passed</c>, CI failing on the head again since, is
    /// today's reason. A head not run again is run again when <see cref="CiRerun.Decide"/> says so,
    /// tried again while it runs, and otherwise answers today's reason. A read of the grant or the
    /// workflow runs that failed decides nothing: it answers <see cref="CiRerun.Unread"/>, tried
    /// again, as a read that failed is everywhere in the merge check, so the head keeps its re-run.
    /// A re-run is recorded as <paramref name="of"/>'s, whose page lists it.
    /// </summary>
    public async Task<MergeDecision.Wait> Answer(Guid userId, Guid projectId, Repository repository, string head, IReadOnlyList<string> failed, CiRerunOf of, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(of);
        ArgumentException.ThrowIfNullOrEmpty(head);
        ArgumentNullException.ThrowIfNull(failed);
        if (failed.Count == 0)
        {
            throw new ArgumentException("CI that failed names what failed", nameof(failed));
        }

        var first = failed[0];
        var plain = new MergeDecision.Wait(MergeCheck.CiFailed(first), TryAgain: false);
        var unread = new MergeDecision.Wait(CiRerun.Unread, TryAgain: true);
        var (settingOn, outcome) = await database.InUserTransaction(userId, async transaction =>
        {
            var settings = await RunSettings.Read(transaction, projectId, cancellationToken);
            var recorded = await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                "SELECT outcome FROM ci_reruns WHERE project_id = @projectId AND head_commit = @head",
                new { projectId, head },
                transaction,
                cancellationToken: cancellationToken));
            return (settings?.RerunFailedCi ?? false, recorded);
        }, cancellationToken);

        if (outcome is not null)
        {
            if (outcome == Running)
            {
                await Decided(userId, projectId, head, Failed, cancellationToken);
                LogFailedAgain(log, projectId, head);
            }

            return outcome switch
            {
                Running or Failed => new MergeDecision.Wait(CiRerun.FailedAgain(first), TryAgain: false),
                NotRun => new MergeDecision.Wait(CiRerun.NotRun(first), TryAgain: false),
                _ => plain,
            };
        }

        bool? granted = null;
        IReadOnlyList<WorkflowRun>? runs = null;
        if (settingOn)
        {
            switch (await host.ActionsGranted(userId, repository, cancellationToken))
            {
                case CodeHostResult<bool>.Found { Value: var value }:
                    granted = value;
                    break;
                case CodeHostResult<bool>.NotFound:
                    granted = false;
                    break;
                default:
                    return unread;
            }

            if (granted == true)
            {
                switch (await host.WorkflowRuns(userId, repository, head, cancellationToken))
                {
                    case CodeHostResult<IReadOnlyList<WorkflowRun>>.Found { Value: var value }:
                        runs = value;
                        break;
                    case CodeHostResult<IReadOnlyList<WorkflowRun>>.NotFound:
                        runs = [];
                        break;
                    default:
                        return unread;
                }
            }
        }

        if (CiRerun.Decide(new RerunFacts(failed, settingOn, RunAgainAlready: false, granted, runs)) is not RerunDecision.Rerun { RunIds: var ids })
        {
            return plain;
        }

        var running = new MergeDecision.Wait(CiRerun.Running(failed), TryAgain: true);
        if (!await Insert(userId, projectId, head, ids, failed, of, cancellationToken))
        {
            // Another check of the same head made the row a moment ago, and it posts.
            return running;
        }

        // Each is posted, whatever the one before answered; one GitHub did not take leaves the head
        // the owner's.
        var taken = true;
        foreach (var id in ids)
        {
            var result = await host.RerunFailedJobs(userId, repository, id, cancellationToken);
            if (result is not WriteResult<long>.Written)
            {
                taken = false;
                LogNotRun(log, projectId, head, id, result is WriteResult<long>.Refused { Status: var status } ? status : null);
            }
        }

        if (!taken)
        {
            await Decided(userId, projectId, head, NotRun, cancellationToken);
            return new MergeDecision.Wait(CiRerun.NotRun(first), TryAgain: false);
        }

        LogRunning(log, projectId, head, ids.Count);
        return running;
    }

    /// <summary>CI passed on <paramref name="head"/>: a re-run of it still running is recorded
    /// <c>passed</c>; nothing else changes.</summary>
    public Task Passed(Guid userId, Guid projectId, string head, CancellationToken cancellationToken) =>
        Decided(userId, projectId, head, "passed", cancellationToken);

    private const string Running = "running";
    private const string Failed = "failed";
    private const string NotRun = "not_run";

    /// <summary>The re-run of <paramref name="head"/> recorded as <paramref name="of"/>'s, in a
    /// transaction of its own, before anything is posted; false when a row for the head was there
    /// already, which its maker posts.</summary>
    private async Task<bool> Insert(Guid userId, Guid projectId, string head, IReadOnlyList<long> ids, IReadOnlyList<string> failed, CiRerunOf of, CancellationToken cancellationToken)
    {
        var now = Now();
        return await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ci_reruns (id, project_id, user_id, head_commit, run_ids, checks, requested_at, card_number, feature_number)
            VALUES (@id, @projectId, @userId, @head, @ids, @failed, @now, @card, @feature)
            ON CONFLICT (project_id, head_commit) DO NOTHING
            """,
            new { id = Guid.CreateVersion7(now), projectId, userId, head, ids = ids.ToArray(), failed = failed.ToArray(), now, card = of.CardNumber, feature = of.FeatureNumber },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken) == 1;
    }

    /// <summary>A re-run of <paramref name="head"/> still running recorded with
    /// <paramref name="outcome"/>, once.</summary>
    private async Task Decided(Guid userId, Guid projectId, string head, string outcome, CancellationToken cancellationToken)
    {
        var now = Now();
        await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE ci_reruns SET outcome = @outcome, decided_at = @now
            WHERE project_id = @projectId AND head_commit = @head AND outcome = 'running'
            """,
            new { projectId, head, outcome, now },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
    }

    /// <summary>The time, as Postgres keeps it, to the microsecond.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ran the failed jobs of {Count} workflow runs on {Head} of project {Project} again")]
    private static partial void LogRunning(ILogger logger, Guid project, string head, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "CI failed again on {Head} of project {Project} after Dev flow ran its failed jobs again")]
    private static partial void LogFailedAgain(ILogger logger, Guid project, string head);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub did not run workflow run {Run} on {Head} of project {Project} again, with status {Status}")]
    private static partial void LogNotRun(ILogger logger, Guid project, string head, long run, int? status);
}