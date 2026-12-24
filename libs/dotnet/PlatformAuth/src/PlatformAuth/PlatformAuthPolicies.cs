namespace PlatformAuth;

/// <summary>
/// The requirements a route takes, as authorization policies. A missing token, an expired one, one
/// that fails verification, and a core that cannot be reached with no key cached are the same to
/// every one: the service never decides between refreshing and logging in, the core does, see
/// "The refresh endpoint is the one place that decides between refreshing and logging in" in
/// <c>Core/docs/core-architecture.md</c>.
///
/// <see cref="Page"/> and <see cref="Api"/> take only a user's token: an agent's is answered as
/// no token, so a route is closed to agents unless it names the level it requires with one of the
/// <c>ApiAt</c> policies. What the owner never lets an agent do is simply never given a level.
/// </summary>
public static class PlatformAuthPolicies
{
    /// <summary>
    /// For a page a browser loads: without a valid token, a <c>303</c> to the core's refresh
    /// endpoint with the way back, which refreshes or sends the browser to log in, and back here
    /// either way.
    /// </summary>
    public const string Page = "PlatformAuth.Page";

    /// <summary>
    /// For a route a script calls: without a valid token, <c>401</c> with an empty body, the same
    /// whatever the reason, and the frontend refreshes and retries.
    /// </summary>
    public const string Api = "PlatformAuth.Api";

    /// <summary><see cref="Api"/>, open as well to an agent token at <see cref="Level.Read"/> or above.</summary>
    public const string ApiAtRead = "PlatformAuth.Api.Read";

    /// <summary><see cref="Api"/>, open as well to an agent token at <see cref="Level.Change"/> or above.</summary>
    public const string ApiAtChange = "PlatformAuth.Api.Change";

    /// <summary><see cref="Api"/>, open as well to an agent token at <see cref="Level.Everything"/>.</summary>
    public const string ApiAtEverything = "PlatformAuth.Api.Everything";

    /// <summary>
    /// The policy open to agent tokens at <paramref name="level"/> and above. Each takes a user's
    /// token too, from the header or the cookie, and an agent token only from the
    /// <c>Authorization</c> header. A valid agent token below the level gets <c>403</c> with a
    /// plain body naming the level required, rather than the <c>401</c> that would send a caller
    /// to refresh.
    /// </summary>
    public static string ApiAt(Level level) => level switch
    {
        Level.Read => ApiAtRead,
        Level.Change => ApiAtChange,
        Level.Everything => ApiAtEverything,
        _ => throw new ArgumentOutOfRangeException(nameof(level)),
    };
}