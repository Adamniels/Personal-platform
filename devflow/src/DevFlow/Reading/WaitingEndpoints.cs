using DevFlow.Api;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

namespace DevFlow.Reading;

/// <summary>
/// What waits, over HTTP, under the <c>Api</c> policy and the origin check: the list as stored, and
/// asking for a project to be read now, which take an agent token at <c>read</c> and <c>change</c>
/// too. See "What waits" and "Agents" in devflow/README.md.
/// </summary>
public static class WaitingEndpoints
{
    /// <summary>How long a refresh waits for its read before it answers that the read is under way.</summary>
    public static readonly TimeSpan RefreshWait = TimeSpan.FromSeconds(10);

    public static IEndpointRouteBuilder MapWaiting(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/devflow/api/waiting", async (HttpContext context, [FromServices] WaitingStore store) =>
                TypedResults.Ok(await store.For(context.UserId(), context.RequestAborted)))
            .RequireAuthorization(PlatformAuthPolicies.ApiAtRead)
            .WithName("listWaiting")
            .WithSummary("What waits for the caller, as last read")
            .WithDescription("Read from what Dev flow stored and never from GitHub. own_items are Dev flow's own, read from its own tables, each named by its kind: project_stopped, a project stopped because something landed on its default branch that Dev flow did not put there, with the commit, who did it, when, and the commit's address on GitHub; and budget_reached, a project whose runs that finished today in the caller's time zone used its daily budget, with used, the tokens by the one definition, budget, lifts_at, the next midnight there in its own offset, and time_zone, worked out as the list is read and gone once the budget is raised or the day ends; the stopped projects first, then the budgets, each by project; cards are Dev flow's own cards whose pull requests wait for the caller, and not while Dev flow still works on them, their merge check due, a recheck to come or running, or a conflict an agent's, each with its pull request, the head commit merging names, the one everything that must pass, CI among it, held on, or otherwise the one its run built and checked, the branch it merges into, the report's summary, the decisions the agent marked for the caller with the count of the others, the check Dev flow ran, review, the reviewer's verdict on its head commit with its summary and how many findings block, null when it has none, can_merge, whether Merge is offered, false while something that must pass, CI among it, has not on its head and while the project is stopped, and ci_passed, whether everything that must pass did, so only the project's stop can hide Merge, by project and number; stopped_cards are Dev flow's own cards that stopped, each with its issue's address, where a comment runs it again, why it stopped, when, its pull request's address or null, stopped_by_owner, true for a card the caller stopped, which Run again and Drop act on in place of a comment, and feature_number, its feature's number or null for a card on its own, by project and number; stopped_features are Dev flow's own features held because the caller stopped one of their own runs, a review, a fix or a conflict, each with its parent's address, the state it is held in, its reason and when it was stopped, which Run again releases, by project and number; refused_cards are Dev flow's own cards refused as too thin to build, each with its issue's address, where an edit or a comment reads it again, what is missing, each a line, and when it was refused, by project and number; question_cards are Dev flow's own cards whose reading found questions, with the project's questions on, that wait for the caller's answers, each with its id, which the answers route names, its issue's address, its feature, number and title, or null for a card on its own, reading_id, the reading that asked them, each question with the reader's recommendation and why, in order, and when it was read, by project and number; failing_projects are the projects whose runs have failed outside their cards six times in a row, each with message, \"Dev flow cannot run <project>'s cards: <the last reason>\", the reason, how many failures, since when and until when it hands out no job, shown until a run succeeds, by project; decisions are the open issues Dev flow opened for the decisions the agent marked for the caller on cards it merged, each with what was chosen, the alternative, why and the reviewer's view, by project, oldest first, until the caller closes it on GitHub; setup_projects are the projects whose newest check of their setup failed with no other asked for since, so that version's workers get nothing, each with its state, setting_up or registered, the version, the check's exit code and when it failed, by project, its output and Check again being on the project's page; count is the own items, the cards, the stopped and refused cards, the stopped features, the failing projects, the decisions, the features, the question cards and the setup projects, plus one when needs_relink; projects says for each when it was last read, stale when that is more than five minutes ago or never, and failing when its last read failed. Without a valid token, 401 with an empty body.")
            .Produces(StatusCodes.Status401Unauthorized);

        routes.MapPost("/devflow/api/projects/{id:guid}/refresh", Refresh)
            .RequireAuthorization(PlatformAuthPolicies.ApiAtChange)
            .WithName("refreshProject")
            .WithSummary("Read a project from GitHub now")
            .WithDescription("204 once it has been read, whether or not GitHub answered, which the list then says; 202 when the read is still under way after 10 seconds, and it goes on. 404 for a project the caller does not have. Without a valid token, 401 with an empty body; a change from another origin, 403.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<Results<NoContent, Accepted, ProblemHttpResult>> Refresh(
        Guid id, HttpContext context, [FromServices] WaitingStore store, [FromServices] ProjectRefresher refresher, [FromServices] TimeProvider time)
    {
        var userId = context.UserId();
        if (!await store.Has(userId, id, context.RequestAborted))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such project", detail: "the project does not exist");
        }

        try
        {
            await refresher.Request(id, userId).WaitAsync(RefreshWait, time, context.RequestAborted);
            return TypedResults.NoContent();
        }
        catch (TimeoutException)
        {
            return TypedResults.Accepted((string?)null);
        }
    }
}