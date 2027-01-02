using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;

using PlatformAuth;

namespace Notifications.Api;

/// <summary>
/// Who calls the API and the answers it gives when it does not do what was asked, each an RFC 9457
/// problem document, <c>application/problem+json</c>, as review's API answers. See "What it serves"
/// in notifications/README.md.
/// </summary>
internal static class Problems
{
    /// <summary>The verified token's <c>sub</c>, the user id every query runs as, through the
    /// door.</summary>
    public static Guid UserId(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Features.GetRequiredFeature<IPlatformToken>().Claims.AccountId;
    }

    /// <summary>An id in the path the user does not have, another user's included: the two are
    /// one answer, so it never says whether the id exists.</summary>
    public static ProblemHttpResult NotFound(string what) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: $"{what} does not exist");

    /// <summary>The request is valid but clashes with what is there.</summary>
    public static ProblemHttpResult Conflict(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: detail);

    /// <summary>A service the request needed did not do its part.</summary>
    public static ProblemHttpResult BadGateway(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status502BadGateway, title: "Bad gateway", detail: detail);

    /// <summary>The 422: each field that breaks a rule in <c>errors</c>, and all of them in
    /// <c>detail</c>.</summary>
    public static ProblemHttpResult Invalid(IReadOnlyDictionary<string, string> fields) =>
        TypedResults.Problem(new HttpValidationProblemDetails(fields.ToDictionary(pair => pair.Key, pair => new[] { pair.Value }))
        {
            Status = StatusCodes.Status422UnprocessableEntity,
            Title = "The request breaks a rule",
            Detail = string.Join("; ", fields.Select(pair => $"{pair.Key} {pair.Value}")),
        });

    /// <summary>The source may not do this, such as sending to everyone.</summary>
    public static ProblemHttpResult Forbidden(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden", detail: detail);

    /// <summary>Every route under <c>/notifications/api/source/</c>: the source's key and nothing
    /// else, <see cref="Sources.SourceAuthentication.Policy"/>, a 401 with an empty body without
    /// one, what it answers when it does what was asked, and the problems it may answer.</summary>
    public static RouteHandlerBuilder SourceRoute(this RouteHandlerBuilder route, string name, string summary, string description, int success, params int[] problems)
    {
        ArgumentNullException.ThrowIfNull(route);
        route.RequireAuthorization(Sources.SourceAuthentication.Policy)
            .WithTags("Sources")
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description)
            .Produces(success)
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

    /// <summary>Every route under <c>/notifications/api/</c> that reads or changes a user's data:
    /// the <see cref="PlatformAuthPolicies.Api"/> policy, a 401 with an empty body without a valid
    /// token, and the problems it may answer, named in the schema. Closed to agents: an agent
    /// token is no token here.</summary>
    public static RouteHandlerBuilder UserRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems)
    {
        ArgumentNullException.ThrowIfNull(route);
        route.RequireAuthorization(PlatformAuthPolicies.Api)
            // The app's one tag, as health and whoami have it, rather than the handler's class.
            .WithTags("Notifications")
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