using DevFlow.Protocol;
using DevFlow.Worker.Agents;

namespace DevFlow.Worker.Build;

/// <summary>
/// A recheck job, as Settled in the slice "A brought in card is checked again and keeps its review":
/// once Dev flow brought a card's base into its branch cleanly, the merge commit is checked as a
/// recipe check's commit is. Root clones the repository with the job's key, which only fetches, into
/// its own bare repository and names the commit it was handed as the card's branch there, in its own
/// repository, which never pushes; the project's check, the one the job carries from the default
/// branch's <c>project.json</c>, runs as <c>agent</c> on a clean clone of that commit, for at most the
/// project's check minutes. The result is the check's exit code and its last 200 lines. No agent runs, no push key is
/// asked for, nothing is pushed, and no pictures are taken, since the card's pictures are of its own
/// work. Whatever stops the check from running is a failure outside the card, never a verdict on it.
/// See "Jobs" and "The worker" in devflow/README.md.
/// </summary>
internal sealed partial class BuildJob
{
    /// <summary>Runs the recheck job to its end and sends its result. Only stopping ends it early,
    /// with the folders removed and no result, so Dev flow finds the run lost and hands the recheck
    /// out again.</summary>
    private async Task RunRecheck(Job job, JobRecheck toRecheck, CancellationToken stopping)
    {
        await using var sending = Sending(job);
        Log.Write($"Checking card #{job.Card!.Number} again at {toRecheck.Commit} of {job.Branch}, {job.Base} brought in, job {job.JobId}.");
        var started = Time.GetTimestamp();
        AgentFailure? failure = null;
        CheckResult? check = null;
        if (RecheckRefusal(job, toRecheck) is { } refused)
        {
            Log.Write($"Refused: {refused}.");
            failure = new AgentFailure(FailureSide.OutsideCard, refused);
        }
        else
        {
            var paths = Tools.Folders.For(job.JobId);
            try
            {
                await FetchCommit(job, toRecheck.Commit, paths, "it was not checked", stopping);
                Log.Write($"Checking {job.Branch} at {toRecheck.Commit}.");
                await Progress(job, stopping);
                check = await Check(job, paths, stopping);
            }
            catch (StoppedByOwner)
            {
                failure = StoppedFailure;
            }
            catch (StepFailed failed)
            {
                Log.Write($"The job ended: {failed.Message}.");
                failure = new AgentFailure(FailureSide.OutsideCard, failed.Message);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Whatever went wrong, Dev flow hears of it, so the recheck is not left running.
                failure = new AgentFailure(FailureSide.OutsideCard, $"The worker failed: {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                await Remove(paths);
            }
        }

        // A recheck that ran succeeds whatever its exit code, which is the verdict; nothing is
        // pushed, so the result names no commit, and no pictures are taken.
        await Send(job, sending, failure, null, failure is null ? check : null, null, Time.GetElapsedTime(started), stopping);
    }

    /// <summary>Why the recheck job is refused before anything runs, or null: it names no card, its
    /// branch is the repository's default branch or its base, either is not a branch name the worker
    /// takes, or its commit is not a full commit id.</summary>
    internal static string? RecheckRefusal(Job job, JobRecheck toRecheck)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(toRecheck);
        if (job.Card is null || job.Branch == job.Repository.DefaultBranch || job.Branch == job.Base || !SafeBranch(job.Branch) || !SafeBranch(job.Base))
        {
            return "The recheck's branch is not a card's branch, so Dev flow and the worker disagree on the protocol";
        }

        return CommitId().IsMatch(toRecheck.Commit)
            ? null
            : "The recheck's commit is not a full commit id, so Dev flow and the worker disagree on the protocol";
    }
}