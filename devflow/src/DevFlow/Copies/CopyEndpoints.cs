using System.Text;

using DevFlow.Api;
using DevFlow.CodeHost;
using DevFlow.Setup;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

namespace DevFlow.Copies;

/// <summary>
/// A copy of a feature over HTTP, every route the user's: asking for one, reading the one they
/// have, and closing it. Asking and closing are changes, origin checked, under the <c>Api</c>
/// policy, so an agent's token gets no level on them and an agent never starts one; reading is
/// open to it at <c>read</c>. See "Trying a feature" in devflow/README.md.
/// </summary>
public static class CopyEndpoints
{
    public static IEndpointRouteBuilder MapCopies(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapPost("/devflow/api/projects/{id:guid}/features/{number:int}/copy", Ask)
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .WithName("askForCopy")
            .WithSummary("Ask for a copy of a feature, to try it")
            .WithDescription("Asks for a copy of the feature at the commit its branch is at as Dev flow last recorded it, which never moves, and answers it as getCopy does, 200, keeping the commit's title and when it was committed, which GitHub not answering leaves out, and the login of its .devflow/project.json. A copy the caller has of the same feature at the same commit is answered as it is; any other they have, of any project, ends, so they have one at a time. Its place: among the caller's machines online, the one with the most room for the project's memory per worker, Docker's memory less every wanted slot's and less what it keeps free, also one with no worker of the project; else the place of one of the project's own workers, an idle one's before a busy one's, which finishes its card first and gets its place back when the copy ends; never another project's. A copy is not work: a pause, the schedules, the daily budget or a usage limit hold none. 404 for a project the caller does not have or a feature it does not have. 409 with why, as detail, while the caller has given no Tailscale key, saying where to give it, for a feature that cannot be tried, merged, closed, with no branch or nothing on it, for a commit whose .devflow/project.json is missing, not valid, or has no start or no url, and for no place anywhere, no machine online or too little memory on every one with no worker of the project to lend its place; nothing changes then. 503 when the code host did not answer. Without a valid token, 401 with an empty body; a change from another origin, 403.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        routes.MapGet("/devflow/api/copy", async Task<Results<Ok<Copy>, NoContent>> (HttpContext context, [FromServices] CopyStore store) =>
                await store.Read(context.UserId(), context.RequestAborted) is { } copy ? TypedResults.Ok(copy) : TypedResults.NoContent())
            .RequireAuthorization(PlatformAuthPolicies.ApiAtRead)
            .WithName("getCopy")
            .WithSummary("The caller's copy of a feature")
            .WithDescription("The caller's copy, the one not ended, or else the newest they asked for: its id, project_id, project, the repository's name, feature, its number, feature_title, commit, machine, the name of the machine chosen for it, null once that was removed, borrows, whether it takes the place of one of the project's workers, waits_for_place, whether it waits for that worker to finish its card and be gone, state, waiting, building, starting, up, failed or ended, address, where it opens once up, problem, why it failed, or why it ended when it was not closed, and asked_at, up_at, close_at, when it closes by itself, and ended_at, RFC 3339; commit_title, the first line of its commit's message, and commit_at, when that was committed, both null when GitHub did not answer them when it was asked for; and login, the made up account user and password its project's start creates, from the commit's .devflow/project.json, null for a project that names none; and latest_close_at, the latest it may close, eight hours after it was up, however much more time is given, null before. 204 when the caller never asked for one. Without a valid token, 401 with an empty body.")
            .Produces(StatusCodes.Status401Unauthorized);

        routes.MapDelete("/devflow/api/copy", async Task<Results<NoContent, ProblemHttpResult>> (HttpContext context, [FromServices] CopyStore store) =>
                await store.Close(context.UserId(), context.RequestAborted)
                    ? TypedResults.NoContent()
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No copy", detail: "you have no copy open"))
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .WithName("closeCopy")
            .WithSummary("Close the caller's copy")
            .WithDescription("Ends the caller's copy that has not ended, and gives its place back: a worker it borrowed from is wanted again as its project's placements say now. 204. 404 when they have none open. Without a valid token, 401 with an empty body; a change from another origin, 403.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        routes.MapPost("/devflow/api/copy/more-time", async Task<Results<Ok<Copy>, ProblemHttpResult>> (HttpContext context, [FromServices] CopyStore store) =>
                await store.GiveMoreTime(context.UserId(), context.RequestAborted) switch
                {
                    MoreTimeGiven.Given { Copy: var copy } => TypedResults.Ok(copy),
                    MoreTimeGiven.NotUp => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Not up", detail: "It is not up yet, so it has no end to move"),
                    MoreTimeGiven.AtMost => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "At most", detail: "It already closes eight hours after it was up, the longest a copy stays open"),
                    _ => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No copy", detail: "you have no copy open"),
                })
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .WithName("giveCopyMoreTime")
            .WithSummary("Keep the caller's copy open two more hours")
            .WithDescription("Moves the end of the caller's copy that is up two hours later, never later than eight hours after it was up, its latest_close_at, and answers it as getCopy does, 200. 404 when they have none open; 409 with why, as detail, while it is not up yet, and when it already closes at the latest it may. Without a valid token, 401 with an empty body; a change from another origin, 403.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return routes;
    }

    private static async Task<Results<Ok<Copy>, ProblemHttpResult>> Ask(Guid id, int number, HttpContext context, [FromServices] CopyStore store, [FromServices] ICodeHost host, [FromServices] Tailscale.TailscaleKeys tailscale)
    {
        var userId = context.UserId();
        var cancellationToken = context.RequestAborted;
        switch (await store.Target(userId, id, number, cancellationToken))
        {
            case CopyTarget.NoProject:
                return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such project", detail: "the project does not exist");
            case CopyTarget.NoFeature:
                return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such feature", detail: "the project has no such feature");
            case CopyTarget.NotTryable { Why: var why }:
                return CannotTry(why);
            case CopyTarget.Found found:
                // Without the key no copy gets an address, and one on the platform's own name would be
                // sent the owner's session, so none is made.
                if (!(await tailscale.Status(userId, cancellationToken)).Set)
                {
                    return CannotTry(Tailscale.TailscaleKeys.WhereToGive);
                }

                var (missing, file) = await Missing(host, userId, found, cancellationToken);
                if (missing is not null)
                {
                    return missing;
                }

                // Which commit it is, by its title and age, is only shown: a code host that does not
                // answer leaves it out, and the copy is asked for all the same.
                var summary = await host.Commit(userId, found.Repository, found.Commit, cancellationToken) is CodeHostResult<CommitSummary>.Found { Value: var read }
                    ? read
                    : null;
                return await store.Ask(userId, id, found.FeatureId, found.Commit, cancellationToken, file?.Url, file?.Login, summary) switch
                {
                    CopyAsked.Asked { Copy: var copy } => TypedResults.Ok(copy),
                    CopyAsked.NoPlace { Why: var why } => CannotTry(why),
                    _ => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such feature", detail: "the project has no such feature"),
                };
            default:
                throw new InvalidOperationException("a target of no known kind");
        }
    }

    /// <summary>What the commit's <c>.devflow/project.json</c> lacks for a copy, which is started
    /// by its <c>start</c> and opened at its <c>url</c>, as a problem; null when it has both, with the
    /// file, whose url and login the copy keeps.</summary>
    private static async Task<(ProblemHttpResult? Problem, ProjectFile? File)> Missing(ICodeHost host, Guid userId, CopyTarget.Found found, CancellationToken cancellationToken)
    {
        var at = $"{Jobs.Dispatcher.ProjectFilePath} at {found.Commit[..12]}";
        switch (await host.File(userId, found.Repository, Jobs.Dispatcher.ProjectFilePath, found.Commit, cancellationToken))
        {
            case CodeHostResult<byte[]>.Found { Value: var bytes }:
                if (!ProjectFile.TryRead(Encoding.UTF8.GetString(bytes), out var file, out var error))
                {
                    return (CannotTry($"{at} is not valid: {error}"), null);
                }

                if (file.Start.Trim().Length == 0)
                {
                    return (CannotTry($"{at} has no start, so there is nothing to start"), null);
                }

                return file.Url.Trim().Length == 0 ? (CannotTry($"{at} has no url, so there is nothing to open"), null) : (null, file);
            case CodeHostResult<byte[]>.NotFound:
                return (CannotTry($"{at} is missing, so there is nothing to start"), null);
            default:
                return (TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "GitHub did not answer", detail: $"{Jobs.Dispatcher.ProjectFilePath} could not be read; try again in a moment"), null);
        }
    }

    private static ProblemHttpResult CannotTry(string why) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "It cannot be tried", detail: why);
}