using System.Text.RegularExpressions;

namespace Notifications.Devices;

/// <summary>
/// Whether a subscription's endpoint is a push service's, the only addresses the service ever
/// sends to, so a caller cannot make it call anything else: <c>https</c>, without a port, a user
/// or a password, on one of <see cref="Hosts"/>, compared by whole host labels, so
/// <c>evilpush.apple.com</c> and <c>web.push.apple.com.example</c> are refused. An IP address and
/// <c>localhost</c> are refused, since neither is a push service's name. Checked when a device is
/// turned on, and again before every send. See "Devices" in notifications/README.md.
/// </summary>
public static partial class PushAddress
{
    /// <summary>The push services of Safari, Chrome and Edge on Android and elsewhere, Firefox
    /// and Edge on Windows. <c>*.</c> is one or more labels before the rest.</summary>
    public static readonly IReadOnlyList<string> Hosts =
        ["*.push.apple.com", "fcm.googleapis.com", "*.push.services.mozilla.com", "*.notify.windows.com"];

    public const int Max = 2000;

    // The whole address: https://, a host of lower case letters, digits, dots and hyphens and
    // nothing else in the authority, so no port, user, password or IPv6 literal, then a path and
    // query of printable ASCII without a backslash, which a parser could read as a slash.
    [GeneratedRegex(@"^https://(?<host>[a-z0-9.-]+)(?<rest>[/?][\x21-\x5B\x5D-\x7E]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    /// <summary>Why <paramref name="endpoint"/> is refused, or null when it is a push service's.</summary>
    public static string? Refusal(string? endpoint)
    {
        if (string.IsNullOrEmpty(endpoint))
        {
            return "is required";
        }

        if (endpoint.Length > Max)
        {
            return $"must be at most {Max} characters";
        }

        var shape = Shape().Match(endpoint);
        if (!shape.Success)
        {
            return "must be an https address with no port, user or password";
        }

        var host = shape.Groups["host"].Value;
        var labels = host.Split('.');
        if (labels.Any(label => label.Length == 0 || label.Length > 63 || label.StartsWith('-') || label.EndsWith('-')))
        {
            return "must name a host";
        }

        return Hosts.Any(allowed => Matches(labels, allowed))
            ? null
            : $"must be a push service's address, on {string.Join(", ", Hosts)}";
    }

    private static bool Matches(string[] labels, string allowed)
    {
        var wildcard = allowed.StartsWith("*.", StringComparison.Ordinal);
        var want = (wildcard ? allowed[2..] : allowed).Split('.');
        if (wildcard ? labels.Length <= want.Length : labels.Length != want.Length)
        {
            return false;
        }

        return labels.AsSpan(labels.Length - want.Length).SequenceEqual(want);
    }
}