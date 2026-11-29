using System.Security.Cryptography;

namespace DevFlow.Machines;

/// <summary>
/// The worker's base image's build context, as the <c>worker-context</c> stage of
/// devflow/Dockerfile packs it beside the app, <see cref="FileName"/>: devflow/worker.Dockerfile
/// and what it copies, at their paths in the repository, gzipped, with fixed times and owners so
/// the same commit packs the same bytes. Read once at start, with its SHA-256, and served to a
/// machine at <see cref="Protocol.MachineApi.BaseContextPath"/>, so each machine builds the base
/// image itself. None in a test build or on the dev stack, which build the base image themselves.
/// See "The base image" in devflow/README.md.
/// </summary>
/// <param name="bytes">The packed context; null when there is none.</param>
public sealed class BaseContext(byte[]? bytes)
{
    /// <summary>The file the context is packed in, beside the app.</summary>
    public const string FileName = "worker-context.tar.gz";

    /// <summary>No packed context.</summary>
    public static readonly BaseContext None = new(null);

    /// <summary>Whether there is a packed context to serve.</summary>
    public bool Packed => bytes is not null;

    /// <summary>The packed context; empty when there is none.</summary>
    public ReadOnlyMemory<byte> Bytes => bytes;

    /// <summary>The SHA-256 of <see cref="Bytes"/>, in lowercase hex; null when there is
    /// none.</summary>
    public string? Sha256 { get; } = bytes is null ? null : Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The context in <paramref name="folder"/>, the app's own when it runs, or
    /// <see cref="None"/> when there is no <see cref="FileName"/> there.</summary>
    public static BaseContext Load(string folder)
    {
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? new BaseContext(File.ReadAllBytes(path)) : None;
    }
}