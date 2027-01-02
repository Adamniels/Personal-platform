using System.Buffers;
using System.Security.Cryptography;
using System.Text;

using PlatformData;

namespace Notifications.Settings;

/// <summary>
/// The key of each source that may send a notification, one setting per source,
/// <c>NOTIFICATIONS_KEY_&lt;SOURCE&gt;</c>, each <c>ntf_</c> followed by 48 lowercase hex
/// characters. Every one is required, and no two may be the same, since the key names its source.
/// Only each key's SHA-256 is kept, made as the service starts, and a presented key is compared
/// with every one in constant time, so neither the keys nor how far a guess matched stays in the
/// process. See "Sources" in notifications/README.md.
/// </summary>
public sealed class SourceKeys
{
    /// <summary>Each source's name, the setting that holds its key, in the order checked, and
    /// whether it may send to <c>everyone</c>, every account that has used notifications: only the
    /// platform's own sources, the backup and the release program, whose news is every account's,
    /// as the backup line on Home is shown to every account. A feature's source sends to one user,
    /// its own data's.</summary>
    public static readonly IReadOnlyList<(string Source, string Setting, bool ToEveryone)> Entries =
    [
        ("devflow", "NOTIFICATIONS_KEY_DEVFLOW", false),
        ("backup", "NOTIFICATIONS_KEY_BACKUP", true),
        ("release", "NOTIFICATIONS_KEY_RELEASE", true),
    ];

    /// <summary>Each source's name and the setting that holds its key, in the order checked.</summary>
    public static readonly IReadOnlyList<(string Source, string Setting)> Settings =
        [.. Entries.Select(entry => (entry.Source, entry.Setting))];

    /// <summary>Whether <paramref name="source"/> may send to <c>everyone</c>, see
    /// <see cref="Entries"/>.</summary>
    public static bool MaySendToEveryone(string source) =>
        Entries.Any(entry => entry.ToEveryone && string.Equals(entry.Source, source, StringComparison.Ordinal));

    /// <summary>How a key is made, as the refusals and infra/hosted/.env.example say.</summary>
    public const string HowToMake = "printf 'ntf_%s\\n' \"$(openssl rand -hex 24)\"";

    private const string Prefix = "ntf_";
    private const int HexLength = 48;
    private static readonly SearchValues<char> LowerHex = SearchValues.Create("0123456789abcdef");

    private readonly IReadOnlyList<(string Source, byte[] Hash)> _hashes;

    private SourceKeys(IReadOnlyList<(string Source, byte[] Hash)> hashes) => _hashes = hashes;

    /// <summary>The sources, by name, in the order of <see cref="Settings"/>.</summary>
    public IEnumerable<string> Sources => _hashes.Select(entry => entry.Source);

    /// <summary>Each source's key from <paramref name="read"/>, hashed.</summary>
    /// <exception cref="StartupException">A key is unset, malformed, or the same as another's; the
    /// message starts with the setting's name and never holds a key.</exception>
    public static SourceKeys Load(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var hashes = new List<(string Source, byte[] Hash)>();
        var settingOf = new List<string>();
        foreach (var (source, setting) in Settings)
        {
            var key = read(setting)
                ?? throw new StartupException($"{setting}: is not set, and {source} could not send a notification; make one with {HowToMake}");
            if (!IsWellFormed(key))
            {
                throw new StartupException($"{setting}: is not ntf_ followed by 48 lowercase hex characters; make one with {HowToMake}");
            }

            var hash = SHA256.HashData(Encoding.ASCII.GetBytes(key));
            for (var i = 0; i < hashes.Count; i++)
            {
                if (CryptographicOperations.FixedTimeEquals(hashes[i].Hash, hash))
                {
                    throw new StartupException($"{setting}: is the same as {settingOf[i]}, and each source needs a key of its own, since the key names it");
                }
            }

            hashes.Add((source, hash));
            settingOf.Add(setting);
        }

        return new SourceKeys(hashes);
    }

    /// <summary>The source whose key <paramref name="presented"/> is, or null. Every source's hash
    /// is compared, whichever matches, so the time taken says nothing about the key.</summary>
    public string? SourceOf(string presented)
    {
        ArgumentNullException.ThrowIfNull(presented);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        string? found = null;
        foreach (var (source, known) in _hashes)
        {
            if (CryptographicOperations.FixedTimeEquals(known, hash))
            {
                found = source;
            }
        }

        return found;
    }

    /// <summary>The sources' names, never a key or its hash.</summary>
    public override string ToString() => $"[{string.Join(", ", Sources)}]";

    private static bool IsWellFormed(string key) =>
        key.Length == Prefix.Length + HexLength
        && key.StartsWith(Prefix, StringComparison.Ordinal)
        && !key.AsSpan(Prefix.Length).ContainsAnyExcept(LowerHex);
}