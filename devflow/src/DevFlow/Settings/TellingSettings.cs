using System.Globalization;

using PlatformData;

namespace DevFlow.Settings;

/// <summary>
/// Where Dev flow tells the owner what waits for him, and with which key: the notification
/// service's own address, <c>DEVFLOW_NOTIFICATIONS_URL</c>, and Dev flow's source key there,
/// <c>DEVFLOW_NOTIFICATIONS_KEY</c>. Without the key, set and empty included, as the hosted copy
/// passes it when its .env has none, there is nothing to tell with, and Dev flow tells nothing. See
/// "Telling the owner" in devflow/README.md.
/// </summary>
/// <param name="Url">The service's own address, never Caddy's: a scheme, a host and an optional
/// port.</param>
/// <param name="Key">Dev flow's key, <c>ntf_</c> and 48 lowercase hex characters. It is secret, so
/// <see cref="ToString"/> leaves it out.</param>
public sealed record TellingSettings(Uri Url, string Key)
{
    public const string UrlSetting = "DEVFLOW_NOTIFICATIONS_URL";
    public const string KeySetting = "DEVFLOW_NOTIFICATIONS_KEY";

    /// <summary>The service's own listener on the dev stack, which Dev flow's start names.</summary>
    public const string DefaultUrl = "http://127.0.0.1:8086";

    /// <summary>The settings from <paramref name="read"/>, or null without a key.</summary>
    /// <exception cref="StartupException">A setting is set and does not parse; the message starts
    /// with its name and never shows the key.</exception>
    public static TellingSettings? Load(Func<string, string?> read, Func<string, Uri> parseUrl)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(parseUrl);
        var key = read(KeySetting);
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        if (!IsKey(key))
        {
            throw new StartupException($"{KeySetting}: is not ntf_ followed by 48 lowercase hex characters");
        }

        var url = read(UrlSetting);
        try
        {
            return new TellingSettings(parseUrl(string.IsNullOrEmpty(url) ? DefaultUrl : url), key);
        }
        catch (FormatException refused)
        {
            throw new StartupException($"{UrlSetting}: {refused.Message}");
        }
    }

    /// <summary>The form every source's key has, as the service makes them: <c>ntf_</c> and 48 of
    /// <c>0-9a-f</c>.</summary>
    internal static bool IsKey(string text) =>
        text.Length == 52
        && text.StartsWith("ntf_", StringComparison.Ordinal)
        && text[4..].All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    /// <summary>What the record prints, without the key.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"TellingSettings {{ Url = {Url} }}");
}