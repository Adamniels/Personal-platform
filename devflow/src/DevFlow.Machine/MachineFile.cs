using System.Globalization;
using System.Text.Json;

using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>What enrolling gave the machine, kept in <c>machine.json</c>: Dev flow's address, the
/// machine's id and its key.</summary>
internal sealed record Enrolled(Uri Address, Guid MachineId, string Key)
{
    /// <summary>Everything but the key.</summary>
    public override string ToString() => $"Enrolled {{ Address = {Address}, MachineId = {MachineId}, Key = (set) }}";
}

/// <summary>
/// Where the program keeps its state: <c>~/Library/Application Support/devflow-machine/</c> on
/// macOS, and <c>$XDG_DATA_HOME/devflow-machine/</c>, by default
/// <c>~/.local/share/devflow-machine/</c>, on Linux, as the XDG base directories have it. Read from
/// the environment given, so a test chooses its own. See "The machine program" in
/// devflow/README.md.
/// </summary>
internal static class StateFolder
{
    public const string Name = "devflow-machine";

    /// <summary>The folder, or null with <paramref name="problem"/> saying why there is none: no
    /// <c>HOME</c>.</summary>
    public static string? For(string os, Func<string, string?> environment, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (environment("HOME") is not { } home || !Path.IsPathRooted(home))
        {
            problem = "HOME is not set to a folder, so there is nowhere to keep the machine's key.";
            return null;
        }

        problem = null;
        if (os == ThisMachine.MacOs)
        {
            return Path.Combine(home, "Library", "Application Support", Name);
        }

        // XDG: a relative value is invalid and is ignored.
        var data = environment("XDG_DATA_HOME") is { } xdg && Path.IsPathRooted(xdg) ? xdg : Path.Combine(home, ".local", "share");
        return Path.Combine(data, Name);
    }
}

/// <summary>
/// <c>machine.json</c>, <c>{"address", "machine_id", "key"}</c>, in the state folder: written with
/// mode 600 in a folder of mode 700, through a file of its own renamed over the last, so a machine
/// enrolled again holds the new key and never half a file. Read only while no one but its user may
/// read it, as SSH treats a private key. See "The machine program" in devflow/README.md.
/// </summary>
internal sealed class MachineFile(string folder)
{
    public const string FileName = "machine.json";

    /// <summary>The modes no one but the file's user may have: any of the group's or others'.</summary>
    private const UnixFileMode Others =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    private const UnixFileMode Folder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public string Path { get; } = System.IO.Path.Combine(folder, FileName);

    /// <summary>Writes <paramref name="enrolled"/>, replacing what the file held.</summary>
    public void Save(Enrolled enrolled)
    {
        ArgumentNullException.ThrowIfNull(enrolled);
        Directory.CreateDirectory(folder, Folder);
        // A folder made before, by hand or another program, is made the user's alone too.
        File.SetUnixFileMode(folder, Folder);
        var json = JsonSerializer.SerializeToUtf8Bytes(new Stored(enrolled.Address.GetLeftPart(UriPartial.Authority), enrolled.MachineId, enrolled.Key), WorkerApi.Json);
        var temporary = Path + ".new";
        File.Delete(temporary);
        // Created with mode 600, so the key is never in a file others could read, even for a moment.
        using (var stream = new FileStream(temporary, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            UnixCreateMode = Private,
        }))
        {
            stream.Write(json);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, Path, overwrite: true);
    }

    /// <summary>What the file holds, or null with <paramref name="problem"/> naming the file and
    /// what is wrong: missing, readable by others, or not what enrolling writes. The key is never
    /// in the problem.</summary>
    public Enrolled? Load(out string? problem)
    {
        if (!File.Exists(Path))
        {
            problem = $"{Path} does not exist: this machine is not enrolled. Run devflow-machine enroll <address> <code> with a code from \"Add a machine\" in Dev flow.";
            return null;
        }

        var mode = File.GetUnixFileMode(Path);
        if ((mode & Others) != 0)
        {
            problem = string.Create(CultureInfo.InvariantCulture,
                $"{Path} has mode {Octal(mode)}, so others than its user may read it, and it holds the machine's key. Make it the user's alone with chmod 600 '{Path}', then remove the machine in Dev flow and enroll it again, since the key may have been read.");
            return null;
        }

        Stored? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Stored>(File.ReadAllBytes(Path), WorkerApi.Json);
        }
        catch (JsonException)
        {
            stored = null;
        }

        if (stored is not { Address: { } address, MachineId: { } id, Key: { } key }
            || id == Guid.Empty || string.IsNullOrWhiteSpace(key)
            || ThisMachine.Origin(address) is not { } origin)
        {
            problem = $"{Path} is not what enrolling writes. Enroll the machine again with devflow-machine enroll <address> <code>.";
            return null;
        }

        problem = null;
        return new Enrolled(origin, id, key);
    }

    /// <summary>The mode as <c>ls</c> and <c>chmod</c> write it, such as <c>644</c>.</summary>
    private static string Octal(UnixFileMode mode) => Convert.ToString((int)mode & 0x1FF, 8);

    private sealed record Stored(string? Address, Guid? MachineId, string? Key);
}