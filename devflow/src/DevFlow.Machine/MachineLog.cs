using System.Globalization;

namespace DevFlow.Machine;

/// <summary>
/// The program's log: one line per event, its time in UTC first, to standard output, where launchd
/// and systemd keep it. The format of the worker's <c>WorkerLog</c>, so both read alike. Nothing
/// secret is ever written to it: no key and no code.
/// </summary>
internal sealed class MachineLog(TextWriter output, TimeProvider time)
{
    public void Write(string message) =>
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{time.GetUtcNow():yyyy-MM-ddTHH:mm:ssZ} {message}"));
}