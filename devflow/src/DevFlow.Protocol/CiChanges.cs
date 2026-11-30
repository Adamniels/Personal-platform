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
}