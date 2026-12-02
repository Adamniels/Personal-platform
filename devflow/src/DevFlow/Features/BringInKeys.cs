using DevFlow.CodeHost;
using DevFlow.Projects;
using DevFlow.Protocol;

namespace DevFlow.Features;

/// <summary>
/// What a bring in is asked with, decided from what the base changed since it parted from the
/// branch: one of a closed set, as the code host's results are, so a <c>switch</c> over the three is
/// complete.
/// </summary>
public abstract record BringInKey
{
    private BringInKey()
    {
    }

    /// <summary>Asked with a key for <paramref name="Purpose"/>, <see cref="WritePurpose.Merge"/>
    /// or <see cref="WritePurpose.MergeCi"/>.</summary>
    public sealed record Use(WritePurpose Purpose) : BringInKey;

    /// <summary>Not asked, and the card or feature waits for the owner with
    /// <paramref name="Reason"/>.</summary>
    public sealed record Waits(string Reason) : BringInKey;

    /// <summary>The code host did not answer <paramref name="What"/>, so nothing is asked now and
    /// the next minute reads it again.</summary>
    public sealed record NotRead(string What) : BringInKey;
}

/// <summary>
/// The key a bring in is asked with, the same for a feature's end and a card's merge check. GitHub
/// refuses a write that changes <c>.github/workflows/</c> unless its key has <c>workflows: write</c>,
/// and bringing a base in carries whatever the base changed. So the base's changes since the merge
/// base are read first, by the code host's compare of the branch's head with the base's tip: with a
/// workflow among them, the bring in is asked with <see cref="WritePurpose.MergeCi"/> when the
/// installation has granted the app Workflows, read as <see cref="CiGrant.Read"/> reads it and kept
/// five minutes, and otherwise waits for the owner with <see cref="CiChanges.BaseChangedCi"/>; with
/// none, it is asked with <see cref="WritePurpose.Merge"/>, as always. GitHub makes the merge commit
/// with no agent, so a clean bring in is the base's changes by construction and needs no check of
/// its tree. "Agents may change CI" is not read: it decides what an agent's own work may push, and
/// a bring in adds none. See "The program's own writes" in devflow/docs/devflow-architecture.md.
/// </summary>
public static class BringInKeys
{
    /// <summary>
    /// The key for bringing <paramref name="into"/>, at <paramref name="tip"/>, into a branch at
    /// <paramref name="head"/>, both full commit ids, as the app. A compare listing as many files as
    /// the code host lists at most, <see cref="ICodeHost.MostChangedFiles"/>, may not name every
    /// file, so it is read as though it named a workflow when the grant is there, and asked with the
    /// merging key otherwise, which GitHub refuses if it does carry one, a refusal that waits for the
    /// owner.
    /// </summary>
    public static async Task<BringInKey> For(ICodeHost host, Guid userId, Repository repository, string head, string tip, string into, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (await host.ChangedFiles(userId, repository, head, tip, cancellationToken) is not CodeHostResult<IReadOnlyList<string>>.Found { Value: var changed })
        {
            return new BringInKey.NotRead($"the files {into} changed");
        }

        var carries = changed.Any(CiChanges.IsWorkflow);
        if (!carries && changed.Count < ICodeHost.MostChangedFiles)
        {
            return new BringInKey.Use(WritePurpose.Merge);
        }

        return await CiGrant.Read(host, userId, repository, cancellationToken) switch
        {
            CiGrant.Granted => new BringInKey.Use(WritePurpose.MergeCi),
            CiGrant.NotGranted when carries => new BringInKey.Waits(CiChanges.BaseChangedCi(into)),
            CiGrant.NotGranted => new BringInKey.Use(WritePurpose.Merge),
            _ => new BringInKey.NotRead("whether GitHub granted the app Workflows"),
        };
    }
}