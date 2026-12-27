using System.Text;

using DevFlow.CodeHost;
using DevFlow.Protocol;
using DevFlow.Setup;

namespace DevFlow.Jobs;

/// <summary>
/// Handing a copy of a feature its one run: the job of kind <see cref="Job.Try"/>, to the worker of
/// the copy's try slot alone, built from the copy's commit. See "Trying a feature" in
/// devflow/README.md.
/// </summary>
public sealed partial class Dispatcher
{
    /// <summary>
    /// Hands the worker of a try slot its copy's run: the commit's own <c>.devflow/project.json</c>
    /// is read as the app for its <c>start</c> and <c>url</c>, a key that only fetches is made, and
    /// the run is taken under the project's lock with the project's values, the only secret it
    /// carries. A copy is no work, so no pause, schedule, budget, limit or watch holds it, and it
    /// carries no Claude login. A commit whose file is missing, not valid or names nothing to start
    /// ends the copy failed, saying so. No work when the code host did not answer.
    /// </summary>
    private async Task<NextJob> HandOutTry(Workers.WorkerCaller caller, Guid workerId, Copies.DueCopy copy, CancellationToken cancellationToken)
    {
        var (userId, projectId) = (caller.UserId, caller.ProjectId);
        if (await workers.RepositoryOf(caller, cancellationToken) is not { } repository
            || await host.DefaultBranch(userId, repository, cancellationToken) is not CodeHostResult<string>.Found { Value: var defaultBranch }
            || await host.CloneAddress(userId, repository, cancellationToken) is not CodeHostResult<Uri>.Found { Value: var clone }
            || await host.AppCommitter(userId, repository, cancellationToken) is not CodeHostResult<Committer>.Found { Value: var committer })
        {
            LogNotRead(log, projectId, "what a copy needs");
            return new NextJob.None();
        }

        ProjectFile project;
        switch (await host.File(userId, repository, ProjectFilePath, copy.Commit, cancellationToken))
        {
            case CodeHostResult<byte[]>.Found { Value: var bytes }:
                if (!ProjectFile.TryRead(Encoding.UTF8.GetString(bytes), out var read, out var error))
                {
                    await copies.Unusable(userId, copy.Id, $"{ProjectFilePath} at {copy.Commit} is not valid: {error}", cancellationToken);
                    return new NextJob.None();
                }

                if (read.Start.Trim().Length == 0 || read.Url.Length == 0)
                {
                    await copies.Unusable(userId, copy.Id, $"{ProjectFilePath} at {copy.Commit} has no start or no url, so there is nothing to start", cancellationToken);
                    return new NextJob.None();
                }

                project = read;
                break;
            case CodeHostResult<byte[]>.NotFound:
                await copies.Unusable(userId, copy.Id, $"There is no {ProjectFilePath} at {copy.Commit}, so there is nothing to start", cancellationToken);
                return new NextJob.None();
            default:
                LogNotRead(log, projectId, ProjectFilePath);
                return new NextJob.None();
        }

        // A key that fetches and does nothing else: the copy's code is no one's approved work.
        if (await Key(projectId, userId, repository, WritePurpose.Fetch, cancellationToken) is not { } key)
        {
            return new NextJob.None();
        }

        var now = Now();
        var (runId, carried) = await database.InUserTransaction<(Guid?, IReadOnlyList<JobValue>)>(userId, async transaction =>
        {
            if (!await Placements.WorkerSlots.Lock(transaction, projectId, cancellationToken)
                || await Copies.CopyStore.Claim(transaction, projectId, userId, workerId, copy, defaultBranch, project.Url, now, cancellationToken) is not { } taken)
            {
                return (null, []);
            }

            // The project's start runs the project's code, so it carries the project's values, as a
            // check does, and nothing else of the user's.
            return (taken, await values.Open(transaction, userId, projectId, cancellationToken));
        }, cancellationToken);
        if (runId is not { } run)
        {
            return new NextJob.None();
        }

        LogCopyHandedOut(log, copy.Commit, projectId, run);
        var branch = copy.Branch.Length > 0 ? copy.Branch : defaultBranch;
        return new NextJob.Handed(new Job(
            run,
            Job.Try,
            null,
            new JobRepository(repository.Owner, repository.Name, clone, defaultBranch),
            branch,
            defaultBranch,
            "",
            NoSchema,
            "",
            null,
            key.Value,
            key.ExpiresAt,
            new JobCommitter(committer.Name, committer.Email),
            new JobLimits(0, 0, Copies.CopyStore.RunMinutes),
            "",
            Start: project.Start,
            Url: project.Url,
            Values: carried,
            ToTry: new JobTry(copy.Commit, copy.Origin)));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Handed out the copy of commit {Commit} of project {ProjectId} as run {RunId}")]
    private static partial void LogCopyHandedOut(ILogger logger, string commit, Guid projectId, Guid runId);
}
