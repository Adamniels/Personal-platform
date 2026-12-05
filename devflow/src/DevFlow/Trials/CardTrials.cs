using Dapper;

using DevFlow.CodeHost;
using DevFlow.Jobs;
using DevFlow.Protocol;

using PlatformData;

namespace DevFlow.Trials;

/// <summary>What reading whether a card's run changes its recipe comes to.</summary>
public enum RecipeChange
{
    /// <summary>The run is not one a trial checks, or its head changes nothing under
    /// <c>.devflow/</c>: it is checked as before, by the worker that ran it.</summary>
    Unchanged,

    /// <summary>Its head changes <c>.devflow/</c> against its base: a trial of it checks it.</summary>
    Changed,

    /// <summary>The code host did not answer, so the worker is asked to send its result again.</summary>
    Unread,
}

/// <summary>
/// A card whose change touches <c>.devflow/</c>, read from its diff against its base, is checked by
/// a trial of its head rather than by the worker that built it, and the trial's result is the card's
/// check. The card is still built, fixed and rechecked by its project's normal worker: only the
/// check moves. See "The worker" and "The merge check" in devflow/README.md, and "Trying a recipe".
/// </summary>
public static class CardTrials
{
    /// <summary>What a card says while a trial of its head runs its check.</summary>
    public const string Trying = "Its check runs next on a worker built from its own recipe";

    /// <summary>What the card's page and its pull request say of a check a trial ran.</summary>
    public const string OwnRecipe = "Checked on its own recipe";

    /// <summary>Why a card's check failed when no worker could be built from its own recipe.</summary>
    public const string NotBuilt = "No worker could be built from its own recipe, so the check did not run";

    /// <summary>What a card says when the trial of its head was lost and is asked for again: a
    /// lost trial is outside the card, so it never counts against it.</summary>
    public static string LostAgain(string why) => RunStore.Cut($"The trial of its own recipe was lost, so it is tried again: {why}");

    /// <summary>What a card says when the trial of its head was lost a second time in a row, which
    /// stops it, as a setup's does: the owner runs it again as any stopped card.</summary>
    public static string LostTwice(string why) => RunStore.Cut($"The trial of its own recipe was lost twice in a row: {why}");

    /// <summary>Why a card's run ended lost when the trial of its head was lost after the card had
    /// moved on: nothing waits for it, so it is not asked for again.</summary>
    public static string LostNotWaited(string why) => RunStore.Cut($"The trial of its own recipe was lost, and the card no longer waits for it: {why}");

    /// <summary>The kinds of a card's run whose check a trial takes over: those that run the
    /// project's check on the card's branch. A conflict's worker pushes its merge only once its own
    /// check passed, so it has no head to try otherwise, and stays as it is.</summary>
    public static readonly IReadOnlyList<string> Kinds = [Job.Build, Job.Fix, Job.Recheck];

    /// <summary>
    /// Whether the run <paramref name="runId"/>, held by <paramref name="workerId"/>, is a card's
    /// build, fix or recheck that succeeded with a head that changes <c>.devflow/</c> against its
    /// base: read as the app before its result is recorded, never under the project's lock. The
    /// head is the commit a build or a fix pushed, or the merge a recheck was handed; the diff is
    /// the host's comparison of it with its base's tip, <c>base...head</c>, the card's own change,
    /// any path whose first folder is <c>.devflow</c>, a rename's old path included. A comparison
    /// at the host's limit may not list every file, so it counts as a change, the stricter reading.
    /// A base or a commit the host does not have is no change; the host not answering is
    /// <see cref="RecipeChange.Unread"/>.
    /// </summary>
    public static async Task<RecipeChange> Read(UserDb database, ICodeHost host, Guid userId, Guid projectId, Guid runId, Guid workerId, RunResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded || result.Stopped)
        {
            return RecipeChange.Unchanged;
        }

        var held = await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<HeldRun>(new CommandDefinition(
            """
            SELECT r.kind AS Kind, r.base AS Base, r.head_commit AS HeadCommit,
                   p.installation_id AS Installation, p.repository_id AS RepositoryId, p.owner AS Owner, p.name AS Name
            FROM runs r JOIN projects p ON p.id = r.project_id
            WHERE r.id = @runId AND r.project_id = @projectId AND r.worker_id = @workerId AND r.finished_at IS NULL
              AND r.card_number IS NOT NULL
            """,
            new { runId, projectId, workerId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        if (held is null || !Kinds.Contains(held.Kind)
            || (held.Kind == Job.Recheck ? held.HeadCommit : result.HeadCommit) is not { } head)
        {
            return RecipeChange.Unchanged;
        }

        var repository = new Repository(held.Installation, held.RepositoryId, held.Owner, held.Name);
        string tip;
        switch (await host.BranchHead(userId, repository, held.Base, cancellationToken))
        {
            case CodeHostResult<string>.Found { Value: var found }:
                tip = found;
                break;
            case CodeHostResult<string>.NotFound:
                return RecipeChange.Unchanged;
            default:
                return RecipeChange.Unread;
        }

        return await host.ChangedFiles(userId, repository, tip, head, cancellationToken) switch
        {
            CodeHostResult<IReadOnlyList<string>>.Found { Value: var paths } =>
                paths.Count >= ICodeHost.MostChangedFiles || Merging.MergeCheck.FirstUnderDotDevflow([.. paths.Select(path => new ChangedFile(path, null))]) is not null
                    ? RecipeChange.Changed
                    : RecipeChange.Unchanged,
            CodeHostResult<IReadOnlyList<string>>.NotFound => RecipeChange.Unchanged,
            _ => RecipeChange.Unread,
        };
    }

    private sealed record HeldRun(string Kind, string Base, string? HeadCommit, long Installation, long RepositoryId, string Owner, string Name);
}