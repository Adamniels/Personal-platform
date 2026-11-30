using System.ComponentModel;
using System.Diagnostics;

namespace DevFlow.Machine;

/// <summary>
/// Signs a program ad hoc, <c>codesign --force --sign - &lt;file&gt;</c>, as the install script
/// does: macOS kills an unsigned arm64 program at its first instruction, and Dev flow's release is
/// built on Linux, which cannot sign one. An ad hoc signature needs no certificate, and every Mac
/// has <c>codesign</c>. <paramref name="command"/> is the one on <c>PATH</c>, or a test's fake. See
/// "Updating itself" under "The machine program" in devflow/README.md.
/// </summary>
internal sealed class Codesign(string command = "codesign")
{
    /// <summary>How long signing may take; it reads the file once.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);

    /// <summary>Signs <paramref name="file"/> in place. Answers null when it did, or why not: the
    /// first line of what <c>codesign</c> wrote to standard error, or its exit code.</summary>
    public async Task<string?> Sign(string file, CancellationToken stopping)
    {
        var start = new ProcessStartInfo(command)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "--force", "--sign", "-", file })
        {
            start.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new Win32Exception();
        }
        catch (Win32Exception)
        {
            return "codesign was not found on PATH";
        }

        using (process)
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            ending.CancelAfter(Limit);
            var stdout = process.StandardOutput.ReadToEndAsync(ending.Token);
            var stderr = process.StandardError.ReadToEndAsync(ending.Token);
            try
            {
                await process.WaitForExitAsync(ending.Token);
                await stdout;
                var error = await stderr;
                return process.ExitCode == 0
                    ? null
                    : error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
                        ?? $"codesign exited {process.ExitCode}";
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                stopping.ThrowIfCancellationRequested();
                return $"codesign did not end in {Limit.TotalSeconds:0} seconds";
            }
        }
    }
}