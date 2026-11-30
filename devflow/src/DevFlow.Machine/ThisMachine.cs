using System.Reflection;
using System.Runtime.InteropServices;

namespace DevFlow.Machine;

/// <summary>
/// What the program says of the machine it runs on: its name, its host name; its OS, <c>macos</c>
/// or <c>linux</c>; its architecture, <c>arm64</c> or <c>x64</c>; and the program's version,
/// Dev flow's release it was built for, <c>dev</c> unless the build named one. Tests give their
/// own.
/// </summary>
internal sealed record ThisMachine(string Name, string Os, string Arch, string Version)
{
    public const string MacOs = "macos";
    public const string Linux = "linux";

    /// <summary>The machine the program runs on, or null on an OS or architecture Dev flow does
    /// not take, with <paramref name="problem"/> saying which.</summary>
    public static ThisMachine? Here(out string? problem)
    {
        var os = OperatingSystem.IsMacOS() ? MacOs : OperatingSystem.IsLinux() ? Linux : null;
        var arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X64 => "x64",
            _ => null,
        };
        if (os is null || arch is null)
        {
            problem = $"devflow-machine runs on macOS or Linux, on arm64 or x64; this is {RuntimeInformation.OSDescription} on {RuntimeInformation.OSArchitecture}.";
            return null;
        }

        problem = null;
        return new ThisMachine(Environment.MachineName, os, arch, ProgramVersion);
    }

    /// <summary>The .NET runtime the program for this machine is published for, such as
    /// <c>osx-arm64</c>, and so the one it downloads to update itself.</summary>
    public string Runtime => $"{(Os == MacOs ? "osx" : "linux")}-{Arch}";

    /// <summary>The program's version, its <c>InformationalVersion</c>, the MSBuild property
    /// <c>DevFlowRelease</c>.</summary>
    public static string ProgramVersion { get; } =
        typeof(ThisMachine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";

    /// <summary>Dev flow's address as an origin, an http or https scheme, a host and maybe a port
    /// and nothing more, as the worker's <c>DEVFLOW_URL</c> is; null for anything else, since the
    /// program's calls carry their own paths and a path here would be dropped silently.</summary>
    public static Uri? Origin(string address) =>
        Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0
            ? uri
            : null;

    /// <summary>Whether calls to <paramref name="origin"/> carry the key in the clear beyond this
    /// machine: <c>http</c> to a host that is not loopback. Allowed, since the local command of "Add
    /// a machine" names <c>DEVFLOW_LOCAL_URL</c>, which may be such an address, but warned of.</summary>
    public static bool InTheClear(Uri origin) =>
        origin.Scheme == Uri.UriSchemeHttp && !origin.IsLoopback;
}