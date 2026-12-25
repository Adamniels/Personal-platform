using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

using PlatformAuth;

namespace Agents.Keys;

/// <summary>
/// The one way into <c>/mcp</c>: exactly one <c>Authorization: Bearer pak_…</c> header, a key the
/// core exchanges for a token. The request's user then carries <c>sub</c>, <c>lvl</c> and
/// <c>akid</c>, and its features the <see cref="AgentToken"/>, for the tools' calls. Anything else
/// is 401 with <c>WWW-Authenticate: Bearer</c>, and a core that does not answer 503, saying so.
/// </summary>
internal sealed class AgentKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    KeyExchange exchange)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AgentKey";

    public const string LevelClaim = "lvl";

    private static readonly object CoreDown = new();

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var headers = Request.Headers.Authorization;
        if (headers.Count != 1
            || headers[0] is not { } header
            || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            || header[7..] is not { } key
            || !KeyExchange.LooksLikeAKey(key))
        {
            return AuthenticateResult.NoResult();
        }

        var (outcome, token) = await exchange.Exchange(key, Context.RequestAborted);
        switch (outcome)
        {
            case ExchangeOutcome.Token:
                var claims = token!.Claims;
                Context.Features.Set(token);
                var identity = new ClaimsIdentity(
                    [
                        new Claim("sub", claims.AccountId.ToString()),
                        new Claim(LevelClaim, claims.Level!.Value.Name()),
                        new Claim("akid", claims.AgentKeyId!.Value.ToString()),
                    ],
                    SchemeName);
                return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
            case ExchangeOutcome.CoreDown:
                Context.Items[CoreDown] = true;
                return AuthenticateResult.Fail("the core did not exchange the key");
            default:
                return AuthenticateResult.Fail("the core refused the key");
        }
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Context.Items.ContainsKey(CoreDown))
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            Response.Headers.RetryAfter = "5";
            await Response.WriteAsync("The platform's core did not answer, so the key could not be checked. Try again shortly.\n");
            return;
        }

        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
    }
}

/// <summary>The request's agent, for a tool: the token the request's key was exchanged for.</summary>
public sealed class AgentCaller(IHttpContextAccessor accessor)
{
    /// <exception cref="InvalidOperationException">Outside a request that came in with a key.</exception>
    public AgentToken Current =>
        accessor.HttpContext?.Features.Get<AgentToken>()
        ?? throw new InvalidOperationException("no agent token: a tool runs only inside a request with a key");
}