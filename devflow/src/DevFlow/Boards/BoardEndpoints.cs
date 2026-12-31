using DevFlow.Api;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Boards;

/// <summary>A project's board over HTTP, under the <c>Api</c> policy. See "The board" in
/// devflow/README.md.</summary>
public static class BoardEndpoints
{
    public static IEndpointRouteBuilder MapBoard(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/devflow/api/projects/{id:guid}/board", async Task<Results<Ok<Board>, ProblemHttpResult>> (Guid id, HttpContext context, [FromServices] UserDb database, [FromServices] TimeProvider time, [FromServices] Reading.WaitingStore waiting) =>
                await BoardStore.Read(database, context.UserId(), id, time.GetUtcNow(), context.RequestAborted) is { } board
                    ? TypedResults.Ok(board.WithNeedsYou((await waiting.For(context.UserId(), context.RequestAborted)).CountOf(id)))
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such project", detail: "the project does not exist"))
            .RequireAuthorization(PlatformAuthPolicies.ApiAtRead)
            .WithName("getBoard")
            .WithSummary("The project's board")
            .WithDescription("The project's board as its last read found it: columns, each column's key, backlog, queued, in_progress, needs_you and done in that order, and count, its cards across every lane, collapsed ones included, except needs_you's, which is the project's number in GET /devflow/api/waiting, every item of it that is the project's, its features' decisions and the owner's steps among them, so the board says what the menu and the list say; and lanes, started features first by when they started, then features not started, newest issue first, then finished features, merged, collapsed, until 14 days after they merged, but one with an owner step still open not collapsed and kept until it is closed, then the lane on their own, always last. A lane has its kind, feature or own, number, title and web_url, its parent's, null for own, whose title is \"On their own\", state, the feature's stored state, not_started for an unlabelled issue with sub-issues, null for own, progress, merged and total of a labelled feature's cards, null otherwise, collapsed, merged_on, the day a finished feature merged in the user's zone, as 2 Dec, null otherwise, actions, and cards: a feature's in sub-issue order, then its sub-issues that are no card; on their own in the order cards are handed out, high, none, low, each oldest first. A card has its number, title and web_url, card, whether Dev flow holds a card for it, false for an issue that is no card, column, its column's key, line, one sentence of where it is, tags, actions, what it offers, of start, back_to_backlog, hold, release, review, unreview, priority, merge, send_back and done, and merge, with head_commit, the commit merging it names, only while it waits for the owner's merge, null otherwise. Done holds cards and issues of the last 14 days. Read from what Dev flow stored, never from GitHub; every text from GitHub is to be shown as text. 404 for a project the caller does not have. Without a valid token, 401 with an empty body.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }
}