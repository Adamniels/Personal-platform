using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

using PlatformAuth;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// Agents are kept out as another user is: no route of the notification service names an agent
/// level, so every agent token, at every level, is answered as no token, a page with the way to
/// log in and an API route with 401. Each route the app maps is sent one, a route added later
/// included, as the MCP service would send it, in the <c>Authorization</c> header with no cookie
/// and no <c>Origin</c>. See "Agents" in notifications/README.md.
/// </summary>
public sealed partial class IsolationTests
{
    public static TheoryData<Level> EveryLevel() => [Level.Read, Level.Change, Level.Everything];

    /// <summary>Each route's method, a path it answers, a parameter filled with a made up value,
    /// and whether it takes no token at all.</summary>
    private static List<(string Method, string Path, bool Anonymous)> Routes(Harness service) =>
    [
        .. from route in service.Routes
           let methods = route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]
           let anonymous = route.Metadata.GetMetadata<IAllowAnonymous>() is not null
               || route.Metadata.GetMetadata<IAuthorizeData>() is null
           from method in methods
           select (method, "/" + string.Join('/', route.RoutePattern.PathSegments.Select(segment =>
               string.Concat(segment.Parts.Select(part => part is RoutePatternLiteralPart literal
                   ? literal.Content
                   : "01900000-0000-7000-8000-000000000001")))), anonymous),
    ];

    [Theory]
    [MemberData(nameof(EveryLevel))]
    public async Task Every_agent_token_is_refused_on_every_route(Level level)
    {
        await using var service = await Harness.Start();
        var routes = Routes(service);
        Assert.Contains(routes, route => route.Path == "/notifications");
        Assert.Contains(routes, route => route.Path == "/notifications/api/whoami");

        foreach (var (method, path, anonymous) in routes)
        {
            var asAgent = await service.Send(method, path, token: null, ("Authorization", $"Bearer {Contract.Agent(level)}"));
            // Without a token as a browser sends it, with the platform's Origin, so a route that
            // changes state is compared on the token and not refused by the Origin check first.
            var withNone = await service.Send(method, path, token: null, ("Origin", Harness.Defaults.PublicOrigin));

            // A route that takes no token at all, health, answers an agent as it answers anyone.
            if (!anonymous)
            {
                Assert.True(
                    asAgent.Response.StatusCode is StatusCodes.Status401Unauthorized or StatusCodes.Status303SeeOther,
                    $"{method} {path} answered an agent token at {level.Name()} with {asAgent.Response.StatusCode}");
            }

            Assert.Equal(withNone.Response.StatusCode, asAgent.Response.StatusCode);
        }

        // And the owner's own token is taken on each, so the refusal is the agent's.
        Assert.Equal(StatusCodes.Status200OK, (await service.Get("/notifications/api/whoami", Contract.Token)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (await service.Get("/notifications", Contract.Token)).Response.StatusCode);
    }

    [Fact]
    public async Task An_agent_token_in_the_cookie_is_no_token()
    {
        await using var service = await Harness.Start();

        var response = await service.Get("/notifications/api/whoami", Contract.Agent(Level.Everything));

        Assert.Equal(StatusCodes.Status401Unauthorized, response.Response.StatusCode);
    }
}