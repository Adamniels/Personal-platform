using System.Text;
using System.Text.RegularExpressions;

namespace Notifications.Sources;

/// <summary>
/// The limits of what a source sends, the same in each of its routes, see "How a feature sends a
/// notification" in notifications/README.md. Text is counted in characters, Unicode scalar
/// values, as Postgres' <c>char_length</c> counts them, and a source shortens its own.
/// </summary>
internal static partial class Rules
{
    public const int TitleLength = 120;
    public const int BodyLength = 300;
    public const int IdLength = 200;
    public const int SlotLength = 200;
    public const int NameLength = 60;
    public const int DescriptionLength = 200;
    public const int GroupsPerSource = 20;

    /// <summary>How far ahead a notification may be sent.</summary>
    public static readonly TimeSpan Ahead = TimeSpan.FromDays(365);

    /// <summary>What <c>to</c> holds to send to every account that has used notifications.</summary>
    public const string Everyone = "everyone";

    /// <summary>A group's key, and a source's name.</summary>
    [GeneratedRegex("^[a-z0-9-]{1,40}$", RegexOptions.CultureInvariant)]
    public static partial Regex Key();

    /// <summary>The characters in <paramref name="text"/>.</summary>
    public static int Length(string text) => text.EnumerateRunes().Count();

    /// <summary>Why <paramref name="text"/>, required, is refused, or null.</summary>
    public static string? Text(string? text, int limit) => text switch
    {
        null or "" => "is required",
        _ when Length(text) > limit => $"must be at most {limit} characters",
        _ => null,
    };

    /// <summary>Why <paramref name="text"/> is refused as a group's key, or null.</summary>
    public static string? GroupKey(string? text) => text switch
    {
        null or "" => "is required",
        _ when !Key().IsMatch(text) => "must be 1 to 40 of a-z, 0-9 and -",
        _ => null,
    };

    /// <summary>
    /// Why <paramref name="path"/> is refused as where a notification leads, or null: it begins
    /// with exactly one <c>/</c>, and holds no <c>\</c>, no whitespace and no control character,
    /// so no browser reads a host out of it and a notification never leads away from the
    /// platform. The service worker holds a press to the same rule.
    /// </summary>
    public static string? Path(string? path)
    {
        if (path is null or "")
        {
            return "is required";
        }

        if (Length(path) > 2000)
        {
            return "must be at most 2000 characters";
        }

        if (path[0] != '/' || (path.Length > 1 && path[1] == '/'))
        {
            return "must be a path on the platform, beginning with exactly one /, never an address";
        }

        foreach (var rune in path.EnumerateRunes())
        {
            if (rune.Value == '\\' || Rune.IsControl(rune) || Rune.IsWhiteSpace(rune))
            {
                return "must hold no \\, whitespace or control character";
            }
        }

        return null;
    }
}