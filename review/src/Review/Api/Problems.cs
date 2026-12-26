using Microsoft.AspNetCore.Http.HttpResults;

using PlatformAuth;

namespace Review.Api;

/// <summary>
/// The answers review's API gives when it does not do what was asked, each an RFC 9457 problem
/// document, <c>application/problem+json</c>, which the page's client reads. See "What it serves"
/// in review/README.md.
/// </summary>
internal static class Problems
{
    /// <summary>An id in the path the user does not have, another user's included: the two are
    /// one answer, so it never says whether the id exists.</summary>
    public static ProblemHttpResult NotFound(string what) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: $"{what} does not exist");

    /// <summary>The request is valid but clashes with what is there.</summary>
    public static ProblemHttpResult Conflict(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: detail);

    /// <summary>Every route under <c>/review/api/</c> that reads or changes a user's data: the
    /// <see cref="PlatformAuthPolicies.Api"/> policy, a 401 with an empty body without a valid
    /// token, and the problems it may answer, named in the schema. Closed to agents: an agent token
    /// is no token here.</summary>
    public static RouteHandlerBuilder UserRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems) =>
        Route(route, PlatformAuthPolicies.Api, name, summary, description, problems);

    /// <summary>A <see cref="UserRoute"/> that also takes an agent token at
    /// <paramref name="level"/> or above, in the <c>Authorization</c> header, and answers one below
    /// it with 403: the routes the MCP service's Review tools call, each at the level of the tool
    /// that calls it. See "Agents" in review/README.md.</summary>
    public static RouteHandlerBuilder AgentRoute(this RouteHandlerBuilder route, Level level, string name, string summary, string description, params int[] problems) =>
        Route(route, PlatformAuthPolicies.ApiAt(level), name, summary, description, problems);

    private static RouteHandlerBuilder Route(RouteHandlerBuilder route, string policy, string name, string summary, string description, int[] problems)
    {
        ArgumentNullException.ThrowIfNull(route);
        route.RequireAuthorization(policy)
            // The app's one tag, as health and whoami have it, rather than the handler's class.
            .WithTags("Review")
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description)
            .Produces(StatusCodes.Status401Unauthorized);
        foreach (var status in problems)
        {
            if (status == StatusCodes.Status422UnprocessableEntity)
            {
                route.ProducesValidationProblem(status);
            }
            else
            {
                route.ProducesProblem(status);
            }
        }

        return route;
    }
}