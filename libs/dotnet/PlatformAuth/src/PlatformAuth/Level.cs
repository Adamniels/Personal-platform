namespace PlatformAuth;

/// <summary>
/// An agent token's level, its <c>lvl</c> claim. Ordered, each including the ones below it:
/// <see cref="Read"/> below <see cref="Change"/> below <see cref="Everything"/>. See "A third
/// way, an agent's token" in "How a feature authenticates" in
/// <c>High-level/docs/feature-contract.md</c>; the C# twin of platform-auth's <c>Level</c>.
/// </summary>
public enum Level
{
    Read,
    Change,
    Everything,
}

public static class LevelExtensions
{
    /// <summary>Whether a token at <paramref name="level"/> may do what <paramref name="required"/> allows.</summary>
    public static bool Includes(this Level level, Level required) => level >= required;

    /// <summary>The level as the token writes it: <c>read</c>, <c>change</c> or <c>everything</c>.</summary>
    public static string Name(this Level level) => level switch
    {
        Level.Read => "read",
        Level.Change => "change",
        Level.Everything => "everything",
        _ => throw new ArgumentOutOfRangeException(nameof(level)),
    };

    /// <summary>The level <paramref name="name"/> writes, exactly, or null for any other text.</summary>
    internal static Level? Parse(string? name) => name switch
    {
        "read" => Level.Read,
        "change" => Level.Change,
        "everything" => Level.Everything,
        _ => null,
    };
}