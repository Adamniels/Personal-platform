namespace DevFlow.Protocol;

/// <summary>
/// Whether a run may push changes to its project's <c>.github/workflows/</c>, as a job carries it in
/// <see cref="Job.CiChanges"/>: decided once when the job is handed out, from the project's setting
/// "Agents may change CI" and whether GitHub has granted the app Workflows, and recorded on the run,
/// so every push key the run is given follows it. See "Jobs" in devflow/README.md and "The
/// program's own writes" in devflow/docs/devflow-architecture.md.
/// </summary>
public static class CiChanges
{
    /// <summary>The setting is on and GitHub has granted the app Workflows to write: the run's push
    /// key may change workflows, and the worker pushes such a change.</summary>
    public const string Allowed = "allowed";

    /// <summary>The setting is on, and GitHub has not granted Workflows, or did not answer: the
    /// worker pushes no change to a workflow, and says to accept the permission.</summary>
    public const string NotGranted = "not_granted";

    /// <summary>The setting is off, or the job is one that is never checked, a conflict's: the
    /// worker pushes no change to a workflow, and says to turn the setting on.</summary>
    public const string Off = "off";

    /// <summary>The values a job and a run take.</summary>
    public static readonly IReadOnlyList<string> Values = [Allowed, NotGranted, Off];

    /// <summary>
    /// Why the worker did not push work that changes <paramref name="path"/>, a file under
    /// <c>.github/workflows/</c>, for a run of <paramref name="ciChanges"/>, a failure in the card:
    /// for <see cref="NotGranted"/>, that GitHub has not granted the app Workflows; for any other,
    /// that the project does not let agents push it.
    /// </summary>
    public static string Refusal(string ciChanges, string path) => ciChanges == NotGranted
        ? $"The work changes {path}, and this project lets agents change CI, but GitHub has not granted this app Workflows for the repository: accept it on the app's installation page"
        : $"The work changes {path}, which this project does not let agents push: turn on \"Agents may change CI\" in the project's settings to allow it";

    /// <summary>
    /// Why a bring in of <paramref name="into"/>, the base, waits for the owner: the base changed
    /// <c>.github/workflows/</c> since the branch parted from it, and GitHub has not granted the app
    /// Workflows, without which it refuses a write that carries them.
    /// </summary>
    public static string BaseChangedCi(string into) =>
        $"{into} changed CI since this card started. Grant the app Workflows on GitHub to bring it in.";

    /// <summary>Whether <paramref name="path"/> is under <c>.github/workflows/</c>: its first two
    /// folders are those two, whatever their case, since a filesystem that ignores case writes into
    /// the folder there is.</summary>
    public static bool IsWorkflow(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var parts = path.Split('/');
        return parts.Length > 2
            && string.Equals(parts[0], ".github", StringComparison.OrdinalIgnoreCase)
            && string.Equals(parts[1], "workflows", StringComparison.OrdinalIgnoreCase);
    }
}