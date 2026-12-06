using DevFlow.CodeHost;
using DevFlow.Protocol;

namespace DevFlow.Projects;

/// <summary>
/// Whether GitHub has granted what "Agents may change CI" needs, as a project's settings answer it
/// in <c>ci_grant</c>: the project's installation granting the app <c>workflows: write</c>; and, in
/// the same three words, what "Run failed CI again once" needs, in <c>actions_grant</c>: its
/// granting <c>actions: write</c>. Read, never assumed or stored, each time the settings are asked
/// for, through <see cref="ICodeHost.WorkflowsGranted"/> and <see cref="ICodeHost.ActionsGranted"/>,
/// which keep GitHub's answer for five minutes. See "Settings" in devflow/README.md and "Projects"
/// in devflow/docs/devflow-architecture.md.
/// </summary>
public static class CiGrant
{
    /// <summary>The installation has granted <c>workflows: write</c>.</summary>
    public const string Granted = "granted";

    /// <summary>It has granted <c>read</c> or nothing, or GitHub has no such installation.</summary>
    public const string NotGranted = "not_granted";

    /// <summary>GitHub did not answer, or answered what does not parse.</summary>
    public const string Unread = "unread";

    /// <summary>The values <c>ci_grant</c> and <c>actions_grant</c> take.</summary>
    public static readonly IReadOnlyList<string> Values = [Granted, NotGranted, Unread];

    /// <summary>What <paramref name="repository"/>'s installation has granted, read as the
    /// app.</summary>
    public static async Task<string> Read(ICodeHost host, Guid userId, Repository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        return Of(await host.WorkflowsGranted(userId, repository, cancellationToken));
    }

    /// <summary>Whether <paramref name="repository"/>'s installation has granted the app
    /// <c>actions: write</c>, which running failed CI again needs, read as the app, in the words of
    /// <see cref="Read"/>: <see cref="NotGranted"/> for <c>read</c>, nothing or no such installation,
    /// as <see cref="Merging.CiReruns"/> reads it.</summary>
    public static async Task<string> ReadActions(ICodeHost host, Guid userId, Repository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        return Of(await host.ActionsGranted(userId, repository, cancellationToken));
    }

    private static string Of(CodeHostResult<bool> answer) => answer switch
    {
        CodeHostResult<bool>.Found { Value: true } => Granted,
        CodeHostResult<bool>.Found or CodeHostResult<bool>.NotFound => NotGranted,
        _ => Unread,
    };

    /// <summary>
    /// Whether a run may push changes to its project's <c>.github/workflows/</c>, one of
    /// <see cref="CiChanges.Values"/>, from "Agents may change CI", <paramref name="agentsChangeCi"/>,
    /// and the installation's <paramref name="grant"/> as read when its job is handed out:
    /// <see cref="CiChanges.Allowed"/> only for both, <see cref="CiChanges.NotGranted"/> for the
    /// setting on with the grant not granted or unread, and <see cref="CiChanges.Off"/> otherwise.
    /// </summary>
    public static string ChangesFor(bool agentsChangeCi, string grant) => (agentsChangeCi, grant) switch
    {
        (false, _) => CiChanges.Off,
        (true, Granted) => CiChanges.Allowed,
        _ => CiChanges.NotGranted,
    };
}