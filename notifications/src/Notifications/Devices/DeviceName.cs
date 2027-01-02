namespace Notifications.Devices;

/// <summary>
/// A device's name, made from the browser and the system its <c>User-Agent</c> names when it is
/// turned on, such as "iPhone" or "Chrome on Mac", so the owner tells his devices apart. An iPhone
/// and an iPad are named alone, since every browser there is Safari underneath and a Home Screen
/// app has no browser to name. It cannot be changed yet. See "Devices" in
/// notifications/README.md.
/// </summary>
public static class DeviceName
{
    public static string From(string? userAgent)
    {
        var agent = userAgent ?? "";
        if (Has(agent, "iPhone") || Has(agent, "iPod"))
        {
            return "iPhone";
        }

        if (Has(agent, "iPad"))
        {
            return "iPad";
        }

        var browser =
            Has(agent, "Edg/") || Has(agent, "EdgA/") ? "Edge"
            : Has(agent, "Firefox/") ? "Firefox"
            : Has(agent, "OPR/") ? "Opera"
            : Has(agent, "Chrome/") || Has(agent, "Chromium/") ? "Chrome"
            : Has(agent, "Safari/") ? "Safari"
            : null;
        var system =
            Has(agent, "Android") ? "Android"
            : Has(agent, "CrOS") ? "ChromeOS"
            : Has(agent, "Windows") ? "Windows"
            : Has(agent, "Macintosh") || Has(agent, "Mac OS X") ? "Mac"
            : Has(agent, "Linux") ? "Linux"
            : null;
        return (browser, system) switch
        {
            (not null, not null) => $"{browser} on {system}",
            (not null, null) => browser,
            (null, not null) => $"A browser on {system}",
            _ => "A browser",
        };
    }

    private static bool Has(string agent, string part) => agent.Contains(part, StringComparison.Ordinal);
}