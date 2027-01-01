using DevFlow.Api;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

namespace DevFlow.Tailscale;

/// <summary>What the page sends to give Dev flow the Tailscale key.</summary>
public sealed record TailscaleKeyRequest(string? Key);

/// <summary>
/// The Tailscale key over HTTP, the user's three routes under the <c>Api</c> policy and the origin
/// check: giving or replacing it, removing it, and reading whether one is set. None of them ever
/// answers the key. See "Trying a feature" in devflow/README.md.
/// </summary>
public static class TailscaleKeyEndpoints
{
    public const string Path = "/devflow/api/tailscale-key";

    public static IEndpointRouteBuilder MapTailscaleKey(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet(Path, async (HttpContext context, [FromServices] TailscaleKeys keys) =>
                TypedResults.Ok(await keys.Status(context.UserId(), context.RequestAborted)))
            .UserRoute("getTailscaleKey", "The caller's Tailscale key, for trying features",
                "Whether one is set and when it was given. Never the key or any part of it.");

        routes.MapPut(Path, async Task<Results<Ok<TailscaleKeyStatus>, ProblemHttpResult>> (TailscaleKeyRequest request, HttpContext context, [FromServices] TailscaleKeys keys) =>
            {
                if (TailscaleKeys.AsKey(request.Key) is not { } key)
                {
                    // The field alone is named, never what was sent.
                    var errors = new Dictionary<string, string[]>
                    {
                        ["key"] = [$"must be the secret of a Tailscale OAuth client, {TailscaleKeys.Prefix} followed by letters, digits and dashes, at most {TailscaleKeys.MaxLength} characters"],
                    };
                    return TypedResults.Problem(new HttpValidationProblemDetails(errors)
                    {
                        Status = StatusCodes.Status422UnprocessableEntity,
                        Title = "That is not a Tailscale OAuth client's secret",
                        Detail = $"key {errors["key"][0]}",
                    });
                }

                return TypedResults.Ok(await keys.Set(context.UserId(), key, context.RequestAborted));
            })
            .UserRoute("setTailscaleKey", "Give Dev flow the caller's Tailscale key, for trying features",
                "The secret of an OAuth client made in Tailscale whose tag is tag:try, sealed in the vault and replacing any before it, given now. The space around it is dropped. Answers the status it leaves, never the key. 422 naming key for anything that is not tskey-client- followed by letters, digits and dashes, an auth key among them, and nothing is stored; Dev flow does not ask Tailscale whether it works, and a copy it is refused for fails saying so.",
                StatusCodes.Status422UnprocessableEntity);

        routes.MapDelete(Path, async (HttpContext context, [FromServices] TailscaleKeys keys) =>
            {
                await keys.Remove(context.UserId(), context.RequestAborted);
                return TypedResults.NoContent();
            })
            .UserRoute("removeTailscaleKey", "Remove the caller's Tailscale key",
                "Forgets the key and its sealed secret, so no new copy can be asked for until another is given. A node that joined already stays in the caller's network. 204, whether or not there was one.");

        return routes;
    }

    /// <summary>A user's route, under the <c>Api</c> policy, named in the schema with the
    /// problems it may answer, as the API key's routes are.</summary>
    private static RouteHandlerBuilder UserRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems)
    {
        route.RequireAuthorization(PlatformAuthPolicies.Api)
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description + " Without a valid token, 401 with an empty body; a change from another origin, 403.")
            .Produces(StatusCodes.Status401Unauthorized);
        foreach (var status in problems)
        {
            route.ProducesValidationProblem(status);
        }

        return route;
    }
}