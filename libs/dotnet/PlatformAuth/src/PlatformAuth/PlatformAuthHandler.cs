using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using NSec.Cryptography;

namespace PlatformAuth;

/// <summary>How a scheme answers a request without a valid token.</summary>
internal sealed class PlatformAuthSchemeOptions : AuthenticationSchemeOptions
{
    public bool RedirectToRefresh { get; set; }

    /// <summary>
    /// The level the scheme's routes require, which opens them to an agent token at that level or
    /// above. Null for <see cref="PlatformAuthPolicies.Page"/> and <see cref="PlatformAuthPolicies.Api"/>,
    /// which take no agent token.
    /// </summary>
    public Level? Level { get; set; }
}

/// <summary>
/// Who is asking, at a service's edge: the token read from the request, verified against the
/// core's keys, and what a request without a valid one gets. The rules are in "How a feature
/// authenticates" in <c>High-level/docs/feature-contract.md</c>; the C# twin of platform-auth's
/// <c>auth.py</c>. Registered by <see cref="PlatformAuthServiceCollectionExtensions.AddPlatformAuth"/>
/// once per policy: <c>Page</c> and <c>Api</c> differ only in their challenge and take no agent
/// token, and each level's scheme is <c>Api</c> that takes one, from the header alone.
/// </summary>
internal sealed partial class PlatformAuthHandler(
    IOptionsMonitor<PlatformAuthSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    KeyCache keys,
    TimeProvider time)
    : AuthenticationHandler<PlatformAuthSchemeOptions>(options, logger, encoder)
{
    /// <summary>Set by the core at login and refresh, see "The session" in <c>Core/docs/core-architecture.md</c>.</summary>
    public const string AccessCookie = "__Host-access";

    /// <summary>The core's deciding endpoint. Relative, since every service sits on the platform's one origin.</summary>
    public const string RefreshPath = "/auth/refresh";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        Verified? verified;
        try
        {
            // The time is read once here, at the edge, and passed down.
            verified = await VerifyRequestAsync(
                Request, keys, time.GetUtcNow().ToUnixTimeSeconds(), Context.RequestAborted).ConfigureAwait(false);
        }
        catch (Refused refused)
        {
            LogRefused(Logger, refused.Reason);
            return AuthenticateResult.Fail(refused);
        }

        if (verified is null)
        {
            return AuthenticateResult.NoResult();
        }

        // Closed by default: an agent token is taken only from the header, and only on a route
        // that names a level. Anywhere else it is answered exactly as no token.
        var (token, claims, fromHeader) = verified;
        if (claims.IsAgent && !(fromHeader && Options.Level is not null))
        {
            return AuthenticateResult.NoResult();
        }

        Context.Features.Set<IPlatformToken>(new PlatformToken(token, claims));
        List<Claim> identity =
        [
            new Claim("sub", claims.AccountId.ToString("D")),
            new Claim("jti", claims.TokenId.ToString("D")),
            new Claim("iat", claims.IssuedAt.ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
            new Claim("exp", claims.ExpiresAt.ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
            new Claim("kid", claims.KeyId),
        ];
        if (claims.FamilyId is { } familyId)
        {
            identity.Add(new Claim("sid", familyId.ToString("D")));
        }

        if (claims.AgentKeyId is { } agentKeyId && claims.Level is { } level)
        {
            identity.Add(new Claim("akid", agentKeyId.ToString("D")));
            identity.Add(new Claim("lvl", level.Name()));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(identity, Scheme.Name, nameType: "sub", roleType: null));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    /// <summary>
    /// The request's token, verified at <paramref name="now"/>, and whether it came in the
    /// <c>Authorization</c> header; null when the request carries none. The claims may be an
    /// agent's from either place: what a route takes is decided by its caller.
    /// </summary>
    /// <exception cref="Refused">For a token that is carried and not accepted, a malformed header
    /// among them, and for one whose key the core cannot give.</exception>
    internal static async Task<Verified?> VerifyRequestAsync(
        HttpRequest request, KeyCache keys, long now, CancellationToken cancellationToken)
    {
        if (!TryReadToken(request, out var token, out var fromHeader))
        {
            throw new Refused(RefusalReason.Invalid);
        }

        if (token is null)
        {
            return null;
        }

        // Reading the kid here only picks which key to fetch, so a token with no usable one costs
        // no key set request. Verify makes the same check and is the one that decides.
        if (TokenVerifier.ReadKeyId(token) is not { } keyId)
        {
            throw new Refused(RefusalReason.Invalid);
        }

        var key = await keys.FindAsync(keyId, cancellationToken).ConfigureAwait(false);
        var known = key is null
            ? new Dictionary<string, PublicKey>()
            : new Dictionary<string, PublicKey> { [keyId] = key };
        return new Verified(token, TokenVerifier.Verify(token, known, now), fromHeader);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Options.RedirectToRefresh)
        {
            Response.StatusCode = StatusCodes.Status303SeeOther;
            Response.Headers.Location = RefreshLocation(Context);
        }
        else
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// A valid agent token below the level a route requires: <c>403</c>, with a plain body naming
    /// the level, so the agent knows it is not a token to refresh.
    /// </summary>
    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        if (Options.Level is not { } level)
        {
            return Task.CompletedTask;
        }

        Response.ContentType = "text/plain; charset=utf-8";
        return Response.WriteAsync(
            $"Forbidden: this route requires an agent token at level {level.Name()} or above.\n",
            Context.RequestAborted);
    }

    /// <summary>
    /// Whether <paramref name="user"/>, as this handler authenticated it, may use a route that
    /// requires <paramref name="required"/>: a user's token always, an agent's at that level or
    /// above.
    /// </summary>
    internal static bool Allows(ClaimsPrincipal user, Level required)
    {
        var levels = user.FindAll("lvl").ToList();
        return levels.Count switch
        {
            0 => true,
            1 => LevelExtensions.Parse(levels[0].Value) is { } level && level.Includes(required),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the request is authenticated by a valid agent token in its <c>Authorization</c>
    /// header, verified with the service's key cache. False for every other request, and in a
    /// service that registered no <see cref="KeyCache"/>.
    /// </summary>
    internal static async Task<bool> CarriesAnAgentTokenAsync(HttpContext context)
    {
        var services = context.RequestServices;
        if (services?.GetService<KeyCache>() is not { } keys)
        {
            return false;
        }

        var now = (services.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds();
        try
        {
            var verified = await VerifyRequestAsync(context.Request, keys, now, context.RequestAborted).ConfigureAwait(false);
            return verified is { FromHeader: true, Claims.IsAgent: true };
        }
        catch (Refused)
        {
            return false;
        }
    }

    /// <summary>
    /// The token the request carries in <paramref name="token"/>, null when it carries none, and
    /// in <paramref name="fromHeader"/> whether it came in the header rather than the cookie.
    /// False when it carries one that could not be valid. An <c>Authorization</c> header, when
    /// there is one, is the only place looked: a header that is present but malformed is a
    /// refusal, never a reason to fall back to the cookie, and so are two of them.
    /// </summary>
    internal static bool TryReadToken(HttpRequest request, out string? token, out bool fromHeader)
    {
        token = null;
        fromHeader = false;
        var headers = request.Headers.Authorization;
        if (headers.Count > 0)
        {
            if (headers.Count != 1 || headers[0] is not { } header)
            {
                return false;
            }

            var space = header.IndexOf(' ', StringComparison.Ordinal);
            if (space < 0
                || !header.AsSpan(0, space).Equals("Bearer", StringComparison.OrdinalIgnoreCase)
                || header.Length == space + 1
                || header.IndexOf(' ', space + 1) >= 0)
            {
                return false;
            }

            token = header[(space + 1)..];
            fromHeader = true;
            return true;
        }

        token = request.Cookies[AccessCookie] is { Length: > 0 } cookie ? cookie : null;
        return true;
    }

    /// <summary>
    /// <c>/auth/refresh</c> with the path and query exactly as the browser sent them, encoded once
    /// more as <c>return_to</c>. The service does not judge the path; the core checks it once,
    /// after decoding.
    /// </summary>
    internal static string RefreshLocation(HttpContext context)
    {
        var raw = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (string.IsNullOrEmpty(raw) || raw[0] != '/')
        {
            // A server that keeps no raw target, or one in absolute form: rebuilt from the parts,
            // each in the escaped form it arrived in.
            var request = context.Request;
            raw = request.PathBase.ToUriComponent() + request.Path.ToUriComponent() + request.QueryString.ToUriComponent();
        }

        return $"{RefreshPath}?return_to={Uri.EscapeDataString(raw)}";
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Token refused: {Reason}")]
    private static partial void LogRefused(ILogger logger, RefusalReason reason);
}

/// <summary>A token the request carried, verified, and whether it came in the <c>Authorization</c> header.</summary>
internal sealed record Verified(string Token, Claims Claims, bool FromHeader);