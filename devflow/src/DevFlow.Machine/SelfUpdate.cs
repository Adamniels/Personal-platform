using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>
/// The program updating itself to Dev flow's release, which <c>hello</c> answers. At each hello
/// <see cref="MachineLoop"/> gives it the release: the program's own version, <c>dev</c> as any
/// other, is nothing to do; any other release downloads the program for this machine's runtime
/// into the state folder under <see cref="TemporaryName"/>, checks it against the SHA-256 Dev flow
/// sent, signs it ad hoc on macOS, makes it mode 755 and renames it over the program's own file,
/// which is atomic on one file system and leaves the running program's open file as it was. The
/// loop then exits <see cref="MachineProgram.Updated"/>, and the service manager starts the new
/// one. Nothing here starts, stops or removes a container: the new program finds its workers by
/// their labels.
/// <para>
/// A failure keeps the program's file as it was and the temporary file gone, and is
/// <see cref="Problem"/>, which the next hello says. That release is tried again
/// <see cref="TryAgainAfter"/> later, at a hello, which the loop says each hour anyway, and another
/// release at once. It only ever replaces <see cref="ProgramName"/> in the state folder, where the
/// install command puts it, and only when it runs from there, so a program run from anywhere else,
/// such as a build being tried, never overwrites what started it. See "Updating itself" under "The
/// machine program" in devflow/README.md.
/// </para>
/// </summary>
/// <param name="program">The file the program runs from, its process's.</param>
internal sealed class SelfUpdate(ThisMachine machine, string folder, string? program, MachineClient devFlow, Codesign codesign, TimeProvider time, MachineLog log)
{
    /// <summary>The program's file name in the state folder, as the install command names it.</summary>
    public const string ProgramName = "devflow-machine";

    /// <summary>The download's name until it is renamed over <see cref="ProgramName"/>.</summary>
    public const string TemporaryName = "devflow-machine.update";

    /// <summary>How long a release that failed waits before it is tried again.</summary>
    public static readonly TimeSpan TryAgainAfter = TimeSpan.FromHours(1);

    /// <summary>The release that last failed, and when.</summary>
    private (string Release, DateTimeOffset At)? _failed;

    /// <summary>Why the last update failed, at most
    /// <see cref="MachineHelloRequest.MostUpdateProblem"/> characters; null when none did, or the
    /// program is on Dev flow's release.</summary>
    public string? Problem { get; private set; }

    /// <summary>Compares <paramref name="release"/> with the program's version and updates to it
    /// when they differ and it is due. True when the program's file is now the release's, and the
    /// program is to exit.</summary>
    public async Task<bool> Check(string release, CancellationToken stopping)
    {
        if (string.Equals(release, machine.Version, StringComparison.Ordinal))
        {
            Problem = null;
            _failed = null;
            return false;
        }

        var now = time.GetUtcNow();
        if (_failed is { } failed && failed.Release == release && now - failed.At < TryAgainAfter)
        {
            return false;
        }

        log.Write($"Dev flow is on {release} and this program on {machine.Version}: updating it.");
        if (await Install(release, stopping) is { } problem)
        {
            Problem = problem.Length > MachineHelloRequest.MostUpdateProblem ? problem[..MachineHelloRequest.MostUpdateProblem] : problem;
            _failed = (release, now);
            log.Write($"{Problem} This program keeps running, and tries again in an hour, or at once for another release.");
            return false;
        }

        log.Write($"Updated this program from {machine.Version} to {release}; exiting {MachineProgram.Updated} so the service manager starts the new one.");
        return true;
    }

    /// <summary>Puts the release's program in place of this one. Answers null when it did, or why
    /// not.</summary>
    private async Task<string?> Install(string release, CancellationToken stopping)
    {
        var installed = Path.Combine(folder, ProgramName);
        if (!string.Equals(program, installed, StringComparison.Ordinal))
        {
            return $"This program runs from {program ?? "a file it cannot name"}, not {installed}, where the install command puts it, so it does not replace itself. Install it with a command from \"Add a machine\".";
        }

        if (!MachineApi.ProgramRuntimes.Contains(machine.Runtime))
        {
            return $"Dev flow serves no program for {machine.Runtime}, so this machine cannot update to {release}.";
        }

        var temporary = Path.Combine(folder, TemporaryName);
        try
        {
            // One left by a run that ended half way.
            File.Delete(temporary);
            switch (await devFlow.DownloadProgram(machine.Runtime, temporary, stopping))
            {
                case ProgramDownload.Failed { Problem: var failed }:
                    return $"Downloading the program for {release} failed: {failed}";
                case ProgramDownload.Written { Sent: var sent, Read: var read } when !string.Equals(sent, read, StringComparison.Ordinal):
                    return $"The program downloaded for {release} has SHA-256 {read}, not the {sent} Dev flow sent with it, so it was not installed.";
            }

            if (machine.Os == ThisMachine.MacOs && await codesign.Sign(temporary, stopping) is { } unsigned)
            {
                return $"Signing the program for {release} failed: {unsigned}";
            }

            File.SetUnixFileMode(temporary,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            // rename(2): the program's path names the new file at once, and the running one keeps
            // its own until it exits.
            File.Move(temporary, installed, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Writing the program for {release} in {folder} failed: {e.Message}";
        }
        finally
        {
            // Gone after the rename; otherwise what was downloaded is never left to run.
            try
            {
                File.Delete(temporary);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.Write($"Could not remove {temporary} ({e.Message}); it is removed at the next update.");
            }
        }
    }
}