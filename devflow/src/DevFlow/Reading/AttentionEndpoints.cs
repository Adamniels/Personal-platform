using System.Text.Json.Serialization;

using DevFlow.Api;
using DevFlow.ClaudeLogin;
using DevFlow.Jobs;

using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Reading;

/// <summary>
/// <c>GET /devflow/api/attention</c>, Dev flow's answer to the nav bar: whether something here needs
/// the caller, and how many things, by page: what waits for the caller on Waiting for you,
/// <c>/devflow</c>, the number on Dev flow's row, and the workers busy on Running now,
/// <c>/devflow/running</c>. Read from the stored snapshot, the runs and the Claude login alone, as
/// <c>GET /devflow/api/waiting</c> is, so it answers quickly and never waits on the code host. A
/// page with none is left out, so with nothing to count the answer is <c>{"attention": false}</c>
/// as it was before it carried counts. See "The attention endpoint" in
/// High-level/docs/feature-contract.md, and "What it serves" in devflow/README.md.
/// </summary>
public static class AttentionEndpoints
{
    public static IEndpointRouteBuilder MapAttention(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/devflow/api/attention", async (HttpContext context, [FromServices] WaitingStore store, [FromServices] ClaudeLogins logins, [FromServices] UserDb database) =>
                TypedResults.Ok(Attention.From(
                    await store.For(context.UserId(), context.RequestAborted),
                    await logins.Status(context.UserId(), context.RequestAborted),
                    await RunningStore.BusyWorkers(database, context.UserId(), context.RequestAborted))))
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .WithName("getAttention")
            .WithSummary("Whether something needs the caller, and how many, for the nav bar")
            .WithDescription("Read from what Dev flow stored and never from GitHub. attention is true when count of GET /devflow/api/waiting is above 0, what waits for the caller there, or the caller's Claude login is due for renewal within a month or past it, and false otherwise. counts, left out when it holds nothing, gives a whole number from 1 by the path of the page it belongs to: /devflow, Waiting for you, that same count, and /devflow/running, Running now, busy_workers of GET /devflow/api/running; a page with none is left out, so a Claude login that is due alone is attention true without counts. The nav bar asks it with the session's cookie. Without a valid token, 401 with an empty body.")
            .Produces(StatusCodes.Status401Unauthorized);

        return routes;
    }
}

/// <summary>What Dev flow tells the nav bar.</summary>
/// <param name="Value">Whether something here needs the caller.</param>
/// <param name="Counts">How many things each of Dev flow's pages has, by its path, each from 1, or
/// null, left out of the answer, when no page has any.</param>
public sealed record Attention(
    [property: JsonPropertyName("attention")] bool Value,
    [property: JsonPropertyName("counts")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, int>? Counts = null)
{
    /// <summary>Waiting for you's path, whose number is Dev flow's in the menu.</summary>
    public const string WaitingPath = "/devflow";

    /// <summary>Running now's path.</summary>
    public const string RunningPath = "/devflow/running";

    /// <summary>Whether anything is the owner's to act on, what a waiting list's <c>count</c>
    /// counts or a Claude login that is due, with that count on Waiting for you and
    /// <paramref name="busyWorkers"/> on Running now, each left out when it is 0. So the number on
    /// Dev flow's row is the one its page shows, and never stands beside no dot.</summary>
    public static Attention From(WaitingList list, ClaudeLoginStatus login, int busyWorkers)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(login);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (list.Count > 0)
        {
            counts[WaitingPath] = list.Count;
        }

        if (busyWorkers > 0)
        {
            counts[RunningPath] = busyWorkers;
        }

        return new(list.Count > 0 || login.NeedsYou, counts.Count > 0 ? counts : null);
    }
}