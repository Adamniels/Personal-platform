using DevFlow.Api;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Features;

/// <summary>A project's features over HTTP, under the <c>Api</c> policy. See "A feature's page" in
/// devflow/README.md.</summary>
public static class FeatureEndpoints
{
    public static IEndpointRouteBuilder MapFeatures(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/devflow/api/projects/{id:guid}/features/{number:int}", async Task<Results<Ok<FeatureStoryView>, ProblemHttpResult>> (Guid id, int number, HttpContext context, [FromServices] UserDb database, [FromServices] TimeProvider time) =>
                await FeatureStory.ForPage(database, context.UserId(), id, number, time.GetUtcNow(), context.RequestAborted) is { } story
                    ? TypedResults.Ok(story)
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such feature", detail: "You have no feature with that number in that project."))
            .RequireAuthorization(PlatformAuthPolicies.ApiAtRead)
            .WithName("getFeature")
            .WithSummary("A feature's whole story so far")
            .WithDescription("The feature as last read, its number, title, web_url, state and reason, null when there is nothing to say; its branch, the name and the commit it was at after the newest change its watch judged, or the one it was made at before any, null before the branch is made; its pull_request to the default branch, number and url, null before one is opened; and its cards in their sub-issue order, each with its number, title, web_url, state, reason, fix_rounds, the tokens of all its runs, input_tokens + cache_creation_input_tokens + output_tokens, and their cache reads beside them, the screenshots of its head commit as getCard has them, read through getCardScreenshot, and the decisions for the owner of every report of its builds and fixes that succeeded, once each by what was chosen, whatever its case and surrounding space, in the order they first appeared, each with the run_id of the newest run whose report made it, its position among that report's decisions, the question, what was chosen, the alternative and why in that report's words, the reviewer_view from the newest review of the commit that run left, null without one, and the answer that holds for it, fine, sent_back or merged, null before one, a fine to an earlier time the choice was made holding and a sent_back only up to the run it was given on, can_send_back, whether the card has landed in the feature's branch of a feature neither merged nor closed, so it can be sent back, and sent_back, its last send back, how many times, the pull request it had landed in and the owner's comments, null when it was never sent back; and pull_request, its pull request, number and url, the one it landed in once it is done, null before it has one; its own runs, each with has_log and log_pruned as getCard has them, with tokens and cache_reads, their sums by the same definition, and the reviews of the whole feature, newest first; fix_rounds, the rounds its reviews have started; and rounds, each fix of the whole feature newest first, as getCard has a card's rounds; and run_now, what the page says of running it outside its project's schedules: outside_schedule, whether its project is outside them now, something_to_run, whether it has something left to run, and on, whether runFeatureNow's override of it holds; and try, what the card \"Try it\" shows: offered, whether it has a branch with something on it and is neither merged nor closed; borrows, whether a copy asked for now would take the place of one of the project's workers, which finishes its card first and waits; first, whether no copy of the project has been up before; copy, the caller's newest copy of this feature as getCopy answers one, null when they never asked for one; waits_for, while that copy waits for the worker whose place it takes, the title of the card or feature that worker is busy with, null otherwise; run, that copy's run once handed out, its id, has_log and log_pruned, read through readRunLog, null before; log_tail, for a copy that failed, the last 20 lines of its run's log, oldest first, empty otherwise; and other, the caller's copy of another feature not ended, which asking for this one closes, its project_id, project, feature, feature_title and state, null when none. Read from what Dev flow stored, never from GitHub; every text from GitHub or an agent is to be shown as text. 404 for a project or a feature the caller does not have. Without a valid token, 401 with an empty body.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        routes.MapPost("/devflow/api/projects/{id:guid}/features/{number:int}/decisions/{run:guid}/{position:int}/fine", Fine)
            .RequireAuthorization(PlatformAuthPolicies.ApiAtEverything)
            .WithName("answerDecisionFine")
            .WithSummary("Answers a decision of a feature's card \"Fine as it is\", in Dev flow alone")
            .WithDescription("Keeps the answer fine to the decision at position among the decisions of the report of run, a build or fix of a card of the feature, when that decision is marked for the owner and no newer report of the card makes the same choice again, so getFeature shows it at that run. Kept once, as first given: answering again, or answering a choice made again that an earlier answer holds for, changes nothing and answers the answer kept, with its answered_at. Never written to GitHub. 404 for a project, feature, run or decision the caller does not have, or one not marked for the owner; 409 when a newer report of the card made the same choice again, so the page is to be read again. Without a valid token, 401 with an empty body.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return routes;
    }

    private static async Task<Results<Ok<DecisionAnswer>, ProblemHttpResult>> Fine(
        Guid id, int number, Guid run, int position, HttpContext context, [FromServices] UserDb database, [FromServices] TimeProvider time) =>
        await DecisionAnswers.Fine(database, context.UserId(), id, number, run, position, time.GetUtcNow(), context.RequestAborted) switch
        {
            AnswerOutcome.Kept kept => TypedResults.Ok(kept.Answer),
            AnswerOutcome.Superseded => TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict, title: "A newer report", detail: "A newer report of the card made this choice again. Read the page again."),
            _ => TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound, title: "No such decision", detail: "You have no decision marked for you by that number in that run of the feature."),
        };
}