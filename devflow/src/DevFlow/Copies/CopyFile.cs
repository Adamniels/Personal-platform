using System.Text;

using DevFlow.CodeHost;
using DevFlow.Setup;

namespace DevFlow.Copies;

/// <summary>
/// What a commit's <c>.devflow/project.json</c> is for a copy, which is started by its <c>start</c>
/// and opened at its <c>url</c>: read and judged in this one place, so asking for a copy and handing
/// out its run never disagree on which commit can be tried, nor say it in different words. See
/// "Trying a feature" in devflow/README.md.
/// </summary>
public abstract record CopyFile
{
    private CopyFile()
    {
    }

    /// <summary>The file, with something to start and somewhere to open.</summary>
    public sealed record Usable(ProjectFile File) : CopyFile;

    /// <summary>The commit cannot be tried, for <paramref name="Why"/>, in words, which reading it
    /// again finds the same.</summary>
    public sealed record Unusable(string Why) : CopyFile;

    /// <summary>The code host did not answer.</summary>
    public sealed record NotRead : CopyFile;

    /// <summary>The file at <paramref name="commit"/> of <paramref name="repository"/>, read as the
    /// app: usable only when it is there, valid, and has a <c>start</c> and a <c>url</c> that are
    /// more than spaces.</summary>
    public static async Task<CopyFile> Read(ICodeHost host, Guid userId, Repository repository, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(commit);
        var at = $"{ProjectFile.Path} at {commit[..12]}";
        switch (await host.File(userId, repository, ProjectFile.Path, commit, cancellationToken))
        {
            case CodeHostResult<byte[]>.Found { Value: var bytes }:
                if (!ProjectFile.TryRead(Encoding.UTF8.GetString(bytes), out var file, out var error))
                {
                    return new Unusable($"{at} is not valid: {error}");
                }

                if (file.Start.Trim().Length == 0)
                {
                    return new Unusable($"{at} has no start, so there is nothing to start");
                }

                return file.Url.Trim().Length == 0 ? new Unusable($"{at} has no url, so there is nothing to open") : new Usable(file);
            case CodeHostResult<byte[]>.NotFound:
                return new Unusable($"{at} is missing, so there is nothing to start");
            default:
                return new NotRead();
        }
    }
}