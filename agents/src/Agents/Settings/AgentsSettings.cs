using System.Globalization;

namespace Agents.Settings;

/// <summary>
/// A setting that is set and does not parse, which stops the service at startup, its message
/// starting with the setting's name.
/// </summary>
public sealed class StartupException(string message) : Exception(message);

/// <summary>
/// The MCP service's settings, read from the process environment once, at startup, by
/// <see cref="Load"/>. Unset is the default, and a value that is set must parse, so a typo stops
/// the service instead of quietly becoming the default: the rules of review's settings, written
/// again rather than shared, since no service imports from another's directory. It holds no secret:
/// the service keeps no key and has no database. See "Settings" in agents/README.md.
/// </summary>
/// <param name="ListenHost">The host Kestrel binds, an IPv6 address in brackets.</param>
/// <param name="ListenPort">The port Kestrel binds.</param>
/// <param name="CoreUrl">The core's own address, never the proxy's: where a key is exchanged and
/// the key set fetched.</param>
/// <param name="PublicOrigin">The platform's origin as a browser sends it, for the links in the
/// answers and the <c>Origin</c> check.</param>
/// <param name="ReviewUrl">Review's own address, which Review's tools call.</param>
/// <param name="BrainUrl">The brain's own address, which the brain's tools call.</param>
/// <param name="DevFlowUrl">Dev flow's own address, which Dev flow's tools call.</param>
public sealed record AgentsSettings(
    string ListenHost,
    int ListenPort,
    Uri CoreUrl,
    string PublicOrigin,
    Uri ReviewUrl,
    Uri BrainUrl,
    Uri DevFlowUrl)
{
    public const string DefaultListenAddr = "127.0.0.1:8085";
    public const string DefaultCoreUrl = "http://127.0.0.1:8080";
    public const string DefaultPublicOrigin = "https://platform.test";
    public const string DefaultBrainUrl = "http://127.0.0.1:8082";
    public const string DefaultReviewUrl = "http://127.0.0.1:8083";
    public const string DefaultDevFlowUrl = "http://127.0.0.1:8084";

    /// <summary>The address Kestrel listens on.</summary>
    public string ListenUrl => $"http://{ListenHost}:{ListenPort.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// The settings from <paramref name="read"/>, which gives a variable's value or null when it
    /// is unset, as <see cref="Environment.GetEnvironmentVariable(string)"/> does.
    /// </summary>
    /// <exception cref="StartupException">A setting is set and does not parse.</exception>
    public static AgentsSettings Load(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var (host, port) = Setting(read, "AGENTS_LISTEN_ADDR", DefaultListenAddr, ParseListenAddr);
        return new AgentsSettings(
            host,
            port,
            Setting(read, "AGENTS_CORE_URL", DefaultCoreUrl, ParseServiceUrl),
            Setting(read, "AGENTS_PUBLIC_ORIGIN", DefaultPublicOrigin, ParseOrigin),
            Setting(read, "AGENTS_REVIEW_URL", DefaultReviewUrl, ParseServiceUrl),
            Setting(read, "AGENTS_BRAIN_URL", DefaultBrainUrl, ParseServiceUrl),
            Setting(read, "AGENTS_DEVFLOW_URL", DefaultDevFlowUrl, ParseServiceUrl));
    }

    private static T Setting<T>(Func<string, string?> read, string name, string fallback, Func<string, T> parse)
    {
        var value = read(name) ?? fallback;
        try
        {
            return parse(value);
        }
        catch (FormatException refused)
        {
            throw new StartupException($"{name}: {refused.Message}");
        }
    }

    /// <summary>A host and a port, such as <c>127.0.0.1:8085</c>, an IPv6 host in brackets.</summary>
    internal static (string Host, int Port) ParseListenAddr(string text)
    {
        var colon = text.LastIndexOf(':');
        var host = colon < 0 ? "" : text[..colon];
        if (colon < 0 || !IsHost(host) || ParsePort(text[(colon + 1)..]) is not { } port)
        {
            throw new FormatException($"'{text}' is not a host and a port like 127.0.0.1:8085");
        }

        return (host, port);
    }

    /// <summary>A scheme, a host and an optional port, with nothing after it, such as
    /// <c>http://127.0.0.1:8080</c>, so that a path can be appended.</summary>
    internal static Uri ParseServiceUrl(string text)
    {
        if (Split(text) is null)
        {
            throw new FormatException(
                $"'{text}' is not a URL like http://127.0.0.1:8080: scheme, host and optional port, nothing after it");
        }

        return new Uri(text, UriKind.Absolute);
    }

    /// <summary>Only the form a browser sends: scheme and host, lowercase, with a port only when
    /// it is not the scheme's default, and nothing after it. The rule of <c>PublicOrigin::parse</c>
    /// in <c>Core/src/origin.rs</c>.</summary>
    internal static string ParseOrigin(string text)
    {
        if (Split(text) is not { } parts
            || parts.Port == (parts.Scheme == "https" ? 443 : 80)
            || !string.Equals(text, text.ToLowerInvariant(), StringComparison.Ordinal))
        {
            throw new FormatException(
                $"'{text}' is not an origin like https://platform.test: scheme and host, lowercase, no path, no default port");
        }

        return text;
    }

    /// <summary>
    /// <paramref name="text"/> split, if it is exactly <c>scheme://host[:port]</c> with an http or
    /// https scheme: no path, query, fragment, user info, trailing colon or whitespace.
    /// </summary>
    private static (string Scheme, string Host, int? Port)? Split(string text)
    {
        var separator = text.IndexOf("://", StringComparison.Ordinal);
        if (separator < 0)
        {
            return null;
        }

        var scheme = text[..separator].ToLowerInvariant();
        var authority = text[(separator + 3)..];
        if (scheme is not ("http" or "https") || authority.IndexOfAny(['/', '?', '#', '@']) >= 0)
        {
            return null;
        }

        // The port follows the last colon after the host, which for an IPv6 host is after its ']'.
        var colon = authority.LastIndexOf(':');
        if (colon >= 0 && colon < authority.LastIndexOf(']'))
        {
            colon = -1;
        }

        var host = colon < 0 ? authority : authority[..colon];
        if (!IsHost(host))
        {
            return null;
        }

        if (colon < 0)
        {
            return (scheme, host, null);
        }

        return ParsePort(authority[(colon + 1)..]) is { } port ? (scheme, host, port) : null;
    }

    /// <summary>A DNS name, an IPv4 address, or an IPv6 address in brackets.</summary>
    private static bool IsHost(string host) => Uri.CheckHostName(host) switch
    {
        UriHostNameType.Dns or UriHostNameType.IPv4 => true,
        UriHostNameType.IPv6 => host.StartsWith('[') && host.EndsWith(']'),
        _ => false,
    };

    /// <summary>One to five ASCII digits, from 1 to 65535, or null.</summary>
    private static int? ParsePort(string text) =>
        text.Length is >= 1 and <= 5
        && text.All(char.IsAsciiDigit)
        && int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture) is var port and >= 1 and <= 65535
            ? port
            : null;
}