using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

using Notifications.Settings;

namespace Notifications.Sources;

/// <summary>The source a request's key names, which the scheme sets.</summary>
/// <param name="Name">The source's name, as <see cref="SourceKeys.Settings"/> has it, such as
/// <c>devflow</c>.</param>
public sealed record SourceCaller(string Name)
{
    /// <summary>Whether the source may send to <c>everyone</c>: only the platform's own sources,
    /// the backup and the release program, see <see cref="SourceKeys.MaySendToEveryone"/>.</summary>
    public bool MaySendToEveryone => SourceKeys.MaySendToEveryone(Name);
}

/// <summary>
/// The second way a request to the notification service authenticates, beside
/// <c>PlatformAuth</c>: a source's key, in <c>Authorization: Bearer ntf_…</c>, which names the
/// source, as Dev flow's workers' keys do. A source route takes <see cref="Policy"/> and nothing
/// else, and a user's route only the user's token, so neither stands in for the other: a user's
/// token is not a key, and a key is not a token the core signed. The cookie is never read, so a
/// browser's session cannot reach a source route, and source routes sit outside the
/// <c>Origin</c> check, since no browser sends that header by itself. See "Sources" in
/// notifications/README.md and "How a feature authenticates" in
/// <c>High-level/docs/feature-contract.md</c>.
/// </summary>
public static class SourceAuthentication
{
    /// <summary>The scheme, and the policy a source route requires.</summary>
    public const string Policy = "Notifications.Source";

    /// <summary>Where every source route is, and the one path the <c>Origin</c> check leaves
    /// out.</summary>
    public const string RoutePrefix = "/notifications/api/source";

    public static IServiceCollection AddSourceAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, SourceAuthenticationHandler>(Policy, configureOptions: null);
        services.AddAuthorizationBuilder().AddPolicy(Policy, policy => policy
            .AddAuthenticationSchemes(Policy)
            .RequireAuthenticatedUser());
        return services;
    }

    /// <summary>Whether <paramref name="path"/> is a source route's, which the <c>Origin</c> check
    /// leaves out. Matched as written, case and all, so a path that only routes the same way is
    /// still checked; nothing but source routes is under the prefix.</summary>
    public static bool IsSourcePath(PathString path) =>
        path.StartsWithSegments(RoutePrefix, StringComparison.Ordinal);

    /// <summary>The source making the request, which the scheme set.</summary>
    public static SourceCaller Source(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Features.GetRequiredFeature<SourceCaller>();
    }
}

/// <summary>
/// Reads the key from the one <c>Authorization</c> header and nowhere else, finds its source
/// through <see cref="SourceKeys.SourceOf"/>, and answers anything else, no header included, with
/// <c>401</c> and an empty body, the same whatever the reason. Its failure messages are fixed
/// phrases, so the key never reaches a log through them.
/// </summary>
internal sealed class SourceAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    SourceKeys keys)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string Bearer = "Bearer ";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var headers = Request.Headers.Authorization;
        if (headers.Count == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (headers.Count != 1 || headers[0] is not { } header || !header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(AuthenticateResult.Fail("unreadable Authorization header"));
        }

        if (keys.SourceOf(header[Bearer.Length..]) is not { } source)
        {
            return Task.FromResult(AuthenticateResult.Fail("source key refused"));
        }

        Context.Features.Set(new SourceCaller(source));
        var identity = new ClaimsIdentity([new Claim("source", source)], Scheme.Name, nameType: "source", roleType: null);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}