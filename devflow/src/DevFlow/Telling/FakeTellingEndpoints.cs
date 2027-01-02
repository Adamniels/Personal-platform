using Dapper;

using DevFlow.Api;
using DevFlow.CodeHost;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Telling;

/// <summary>What <c>POST /devflow/api/fake/told-age</c> takes.</summary>
/// <param name="Minutes">How many minutes earlier what the caller's looks saw is to have been first
/// seen.</param>
public sealed record FakeToldAge(int? Minutes);

/// <summary>
/// Two addresses for a browser test of telling the owner, so it neither waits for the loop's next
/// look nor for the minute before something is told: a look at the caller now, and what the
/// caller's looks saw made older. Mapped only in the fake mode, under the <c>Api</c> policy and
/// the origin check, each acting on the caller alone, and <c>404</c> when Dev flow tells nothing.
/// Left out of contracts/devflow/openapi.json. See "Telling the owner" in devflow/README.md.
/// </summary>
public static class FakeTellingEndpoints
{
    public static IEndpointRouteBuilder MapFakeTelling(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var fake = routes.MapGroup("/devflow/api/fake")
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .ExcludeFromDescription();

        // One look at the caller, as the loop makes it, answered once it is done.
        fake.MapPost("/look", async Task<Results<NoContent, ProblemHttpResult>> (HttpContext context, IServiceProvider services) =>
        {
            if (services.GetService<Teller>() is not { } teller)
            {
                return Off();
            }

            await teller.LookFor(context.UserId(), context.RequestAborted);
            return TypedResults.NoContent();
        });

        // Moves when the caller's looks first saw each thing back, so the next look tells what
        // has not been told.
        fake.MapPost("/told-age", async Task<Results<NoContent, ProblemHttpResult>> (HttpContext context, IServiceProvider services, [FromServices] UserDb database) =>
        {
            if (services.GetService<Teller>() is null)
            {
                return Off();
            }

            var (body, error) = await FakeJson.Read<FakeToldAge>(context.Request.Body, context.RequestAborted);
            error ??= body is { Minutes: null } ? new Malformed("minutes", "is required") : null;
            error ??= body is { Minutes: < 0 } ? new Malformed("minutes", "must not be negative") : null;
            if (error is not null)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "The age is malformed", detail: error.ToString());
            }

            await database.InUserTransaction(context.UserId(), transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "UPDATE told_items SET first_seen_at = first_seen_at - make_interval(mins => @minutes)",
                new { minutes = body!.Minutes },
                transaction,
                cancellationToken: context.RequestAborted)), context.RequestAborted);
            return TypedResults.NoContent();
        });

        return routes;
    }

    private static ProblemHttpResult Off() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nothing is told", detail: "Dev flow has no DEVFLOW_NOTIFICATIONS_KEY");
}