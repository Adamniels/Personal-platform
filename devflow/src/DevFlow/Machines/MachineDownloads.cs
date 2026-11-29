using System.Security.Cryptography;

using DevFlow.Protocol;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace DevFlow.Machines;

/// <summary>
/// What a machine downloads before it has a key, from <see cref="FolderName"/> beside the app: the
/// install script, devflow/machine/install.sh, which the app's build copies there, and the machine
/// program for each of <see cref="MachineApi.ProgramRuntimes"/>, which only the <c>machine</c>
/// stage of devflow/Dockerfile publishes there, with the release as its version. Each program's
/// SHA-256 is computed once, at start, by reading the file through; the files are served from
/// disk, since three self-contained programs are too large to hold in memory. A test build and the
/// dev stack have the script and none of the programs. See "Installing it" in devflow/README.md.
/// </summary>
public sealed class MachineDownloads
{
    /// <summary>The folder beside the app that holds the script and the programs.</summary>
    public const string FolderName = "machine";

    /// <summary>The install script's file name in <see cref="FolderName"/>.</summary>
    public const string ScriptName = "install.sh";

    private readonly Dictionary<string, MachineProgramFile> _programs;

    private MachineDownloads(string? script, Dictionary<string, MachineProgramFile> programs)
    {
        Script = script;
        _programs = programs;
    }

    /// <summary>The install script's path, or null when the build holds none.</summary>
    public string? Script { get; }

    /// <summary>The downloads in <see cref="FolderName"/> under <paramref name="appFolder"/>, the
    /// app's own when it runs: the script when it is there, and each program that is, with its
    /// SHA-256.</summary>
    public static MachineDownloads Load(string appFolder)
    {
        var folder = Path.Combine(appFolder, FolderName);
        var script = Path.Combine(folder, ScriptName);
        var programs = new Dictionary<string, MachineProgramFile>(StringComparer.Ordinal);
        foreach (var runtime in MachineApi.ProgramRuntimes)
        {
            var path = Path.Combine(folder, MachineApi.ProgramFile(runtime));
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                programs[MachineApi.ProgramFile(runtime)] = new MachineProgramFile(path, Convert.ToHexStringLower(SHA256.HashData(stream)));
            }
        }

        return new MachineDownloads(File.Exists(script) ? script : null, programs);
    }

    /// <summary>The program served under <paramref name="name"/>, <c>devflow-machine-</c> and one
    /// of the runtimes exactly, when this build holds it.</summary>
    public MachineProgramFile? Program(string name) => _programs.GetValueOrDefault(name);
}

/// <summary>One runtime's program: where it is and its SHA-256 in lowercase hex.</summary>
public sealed record MachineProgramFile(string Path, string Sha256);

/// <summary>
/// The two downloads over HTTP, without a user, a key or a cookie, since a machine has no key
/// before it is enrolled and neither holds a secret; both GETs, which the <c>Origin</c> check lets
/// through. Each answered with <c>Cache-Control: no-store</c>, since both change with every
/// release. Left out of the API's description, like the page and its files, since they are files
/// rather than JSON and only the script reads them. See "Installing it" in devflow/README.md.
/// </summary>
public static class MachineDownloadEndpoints
{
    public static IEndpointRouteBuilder MapMachineDownloads(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet(MachineApi.InstallScriptPath, Results<PhysicalFileHttpResult, ProblemHttpResult> (HttpContext context, [FromServices] MachineDownloads downloads) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return downloads.Script is { } script
                    ? TypedResults.PhysicalFile(script, "text/x-shellscript")
                    : NotFound("No install script", "the install script is not in this build");
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        // install.sh, a literal, is matched before this.
        routes.MapGet(MachineApi.DownloadPrefix + "/{name}", Results<PhysicalFileHttpResult, ProblemHttpResult> (string name, HttpContext context, [FromServices] MachineDownloads downloads) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                if (downloads.Program(name) is not { } program)
                {
                    return NotFound("No such program", $"{name} is not in this build: the machine program is published for {string.Join(", ", MachineApi.ProgramRuntimes)} in Dev flow's image alone");
                }

                context.Response.Headers[MachineApi.ProgramSha256Header] = program.Sha256;
                return TypedResults.PhysicalFile(program.Path, "application/octet-stream");
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        return routes;
    }

    private static ProblemHttpResult NotFound(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: title, detail: detail);
}