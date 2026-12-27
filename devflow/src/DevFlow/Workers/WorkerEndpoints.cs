using DevFlow.Api;
using DevFlow.ClaudeLogin;
using DevFlow.Jobs;
using DevFlow.Projects;
using DevFlow.Protocol;
using DevFlow.Reading;
using DevFlow.Recipes;
using DevFlow.Settings;
using DevFlow.Stops;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Workers;

/// <summary>
/// Workers over HTTP. The user's, under the <c>Api</c> policy and the origin check: listing a
/// project's workers. A worker's key is its slot's, which the machine program asks for, see
/// <see cref="Machines.MachineEndpoints"/>. The worker's, under
/// <see cref="WorkerAuthentication.Policy"/> and outside the origin check: <c>hello</c>, asking for
/// work, and a fresh push key for the job it holds; the job's progress and result are
/// <see cref="Jobs.JobEndpoints"/>. The worker's take and answer <c>DevFlow.Protocol</c>'s types at
/// its paths, which the worker program sends, so a change that breaks either side fails to compile.
/// See "Workers" and "Jobs" in devflow/README.md.
/// </summary>
public static class WorkerEndpoints
{
    public static IEndpointRouteBuilder MapWorkers(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/devflow/api/projects/{id:guid}/workers", async Task<Results<Ok<WorkerList>, ProblemHttpResult>> (Guid id, HttpContext context, [FromServices] WorkerStore store, [FromServices] WorkerImage image, [FromServices] ClaudeLogins logins, [FromServices] ProjectSettingsStore settings, [FromServices] UserDb database, [FromServices] TimeProvider time, [FromServices] WaitingStore waiting) =>
                await store.List(context.UserId(), id, image.Name, context.RequestAborted) is { } list
                    ? TypedResults.Ok(list with
                    {
                        Workers = await WithStates(list.Workers, database, context.UserId(), id, image.Name, time.GetUtcNow(), waiting, context.RequestAborted),
                        Held = list.Held ?? Dispatcher.HeldFor(
                            await logins.Status(context.UserId(), context.RequestAborted),
                            (await settings.Get(context.UserId(), id, context.RequestAborted))?.RunsOn ?? RunsOn.Subscription,
                            await SubscriptionLimits.Of(database, context.UserId(), time.GetUtcNow(), context.RequestAborted) is not null),
                        CannotRun = await ProjectWaits.CannotRunOf(database, context.UserId(), id, context.RequestAborted),
                    })
                    : NoSuchProject())
            .ReadRoute("listWorkers", "The project's workers",
                "Every worker that has said hello with a key of one of the project's slots and whose slot is still there, by when it first did, with what it reported, when it was last seen, machine_name, the name of the machine its slot is on, slot_kind, worker, setup or trial, and slot_number, and rebuild: recipe when it runs another version of the recipe than Dev flow last read, base_image when it runs on another base image than the one released, or null; run, the run it holds under way, with kind, card_number, null for a feature's run, a check or a setup's, and feature_number, null for a card's run, a check or a setup's, or null when it holds none; doing, its state as Home says it, worked out in one place, for the last worker of its slot, with state, working, free, on_hold or problem, reason, doing, title, feature, since, until and waiting, the page of the item a free worker says waits for the caller, as GET /devflow/api/display's rows have them, or null for an older worker of the same slot; slots, every slot of the project, wanted or not, by machine in the Machines tab's order, then kind and number, each with id, machine_name, kind, worker, setup or trial, number, wanted, and state and problem as its machine program last reported them in sync, state starting, building, rebuilding, replacing, running, waiting or failed and problem what is wrong, both null before the machine first reported the slot; recipe_version, the recipe's version as last read, null before then or when the default branch has none; and held, why the project hands out no work whichever worker asks, the first that applies: all_paused, when the caller paused everything, paused, when the caller paused the project, stopped, when something landed on its default branch that Dev flow did not put there, unwatched, when its default branch has not been read for five minutes, no_claude_login when its user has given no Claude login, claude_login_expired when it is past its renewal, both only for a project whose jobs carry the subscription, on it alone, or continuing on the API key while the caller's subscription is not at its usage limit, or null; cannot_run, once six runs in a row have failed outside their cards, \"Dev flow cannot run <project>'s cards: <the last reason>\", until a run succeeds, or null; and budget, once the project's runs that finished today in the caller's time zone used its daily budget, with used, budget, lifts_at, the next midnight there in its own offset, and sentence, \"Daily budget reached, runs again at <day time>\", the one rule's own, which holds it after a pause and before every other hold in held, or null; and on_the_key, while the project's jobs carry the API key, on it alone or continuing on it while the caller's subscription is at its usage limit, with until, the subscription's reset in the caller's time zone's own offset, null on the key alone, spent, what its runs on the key that finished today cost in US dollars by Claude Code's estimate, cap, its daily cap, sentence, \"Running on the API key until <day time>\" or \"Running on the API key\", and spend, \"<spent> of <cap> USD today\", or null. No key is ever in it. 404 for a project the caller does not have.",
                StatusCodes.Status404NotFound);

        routes.MapPost(WorkerApi.HelloPath, Hello)
            .WorkerRoute("workerHello", "A worker introduces itself",
                "The worker's id, a UUID it made when it started, its name, the container's hostname, and the recipe version and base image it runs. Records the worker in the key's project, or brings it up to date, and marks it seen. 204. 422 naming a field that is missing or breaks a rule: every one is required, and each text is at most 255 characters.",
                StatusCodes.Status422UnprocessableEntity);

        routes.MapPost(WorkerApi.NextJobPath, NextJob)
            .WorkerRoute("workerNextJob", "A worker asks for work",
                "Marks the worker seen and answers its next job, 200 with Cache-Control: no-store: the first of its project's queued cards that waits for nothing, by priority, high, none, low, then oldest first, moved to building, with a run recorded for this worker. The job holds the card, the repository, the branch, the brief, the report's schema, the check, credential, what the agent logs in with, kind subscription with the run's user's Claude token or kind api_key with their API key, as the project runs on, a project continuing on the key carrying the key while its user's subscription is at its usage limit and the subscription from the first job after it resets, a push key narrowed to the repository and its expiry, the committer and the limits; and values, the project's values by name, for the environment of the agent, the check and the start, on every job that runs the project's code, a build, a fix, a conflict, a feature's fix, a setup and a check, and empty on a reading and a review. 204 when there is no work for it: a project that is stopped, or whose default branch has not been watched for five minutes, no card to take, a project whose job would carry the subscription and whose user has no Claude login or one past its renewal, one on the subscription alone while its user's subscription is at its usage limit, a project whose job would carry the API key and whose user has given none, a worker that needs a rebuild, running another version of the recipe than Dev flow last read or another base image than the one released, a worker whose slot is not wanted, while a run it holds still finishes, or the code host not answering what a job needs, such as the project's .devflow/project.json. 409 for a worker that has not said hello in the key's project, which says hello and asks again; 422 without worker_id.",
                StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity)
            .Produces<Job>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status204NoContent);

        routes.MapPost(WorkerApi.PushKeyRoute, PushKey)
            .WorkerRoute("workerPushKey", "A fresh push key for a running job",
                "A new push key for the job's repository, narrowed to fetching and pushing code, with when it expires, 200 with Cache-Control: no-store, since a key lasts an hour and a run up to 90 minutes. Only for the worker holding the job, named by worker_id, while the job runs; 404 for any other worker, a job that is not one of the project's, or one that has finished. 503 when the code host made no key now, which the worker asks for again; 422 without worker_id.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity, StatusCodes.Status503ServiceUnavailable)
            .Produces<PushKeyAnswer>(StatusCodes.Status200OK);

        return routes;
    }

    /// <summary>The project's workers, each its slot's last with its state by
    /// <see cref="WorkerStates"/>, as Home says it, so the two never disagree.</summary>
    private static async Task<IReadOnlyList<Worker>> WithStates(IReadOnlyList<Worker> workers, UserDb database, Guid userId, Guid projectId, string image, DateTimeOffset now, WaitingStore waiting, CancellationToken cancellationToken)
    {
        var first = DisplayData.WaitingOf(await waiting.For(userId, cancellationToken));
        var states = await WorkerStates.For(database, userId, image, now, first, cancellationToken, only: projectId);
        var doing = states
            .SelectMany(project => project.Slots)
            .Where(slot => slot.WorkerId is not null)
            .ToDictionary(slot => slot.WorkerId!.Value, slot => slot.Doing);
        return [.. workers.Select(worker => worker with { Doing = doing.GetValueOrDefault(worker.Id) })];
    }

    /// <summary>The most a worker's text may hold, as the table's checks say.</summary>
    private const int MaxText = 255;

    private static async Task<Results<NoContent, UnauthorizedHttpResult, ProblemHttpResult>> Hello(HelloRequest request, HttpContext context, [FromServices] WorkerStore store)
    {
        var errors = new Dictionary<string, string[]>();
        CheckId(request.WorkerId, errors);
        CheckText("name", request.Name, errors);
        CheckText("recipe_version", request.RecipeVersion, errors);
        CheckText("base_image", request.BaseImage, errors);
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        var hello = new WorkerHello(request.WorkerId!.Value, request.Name!, request.RecipeVersion!, request.BaseImage!);
        // The project went between finding the key and now, and the key with it.
        return await store.Hello(context.Worker(), hello, context.RequestAborted)
            ? TypedResults.NoContent()
            : TypedResults.Unauthorized();
    }

    private static async Task<Results<Ok<Job>, NoContent, ProblemHttpResult>> NextJob(NextJobRequest request, HttpContext context, [FromServices] Dispatcher dispatcher)
    {
        var errors = new Dictionary<string, string[]>();
        CheckId(request.WorkerId, errors);
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        switch (await dispatcher.Next(context.Worker(), request.WorkerId!.Value, context.RequestAborted))
        {
            case Jobs.NextJob.Unknown:
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Say hello first",
                    detail: "This worker has not said hello in its key's project. Send hello, then ask again.");
            case Jobs.NextJob.Handed { Job: var job }:
                // It holds the Claude token and a push key: kept by no cache on the way.
                context.Response.Headers.CacheControl = "no-store";
                return TypedResults.Ok(job);
            default:
                return TypedResults.NoContent();
        }
    }

    private static async Task<Results<Ok<PushKeyAnswer>, ProblemHttpResult>> PushKey(Guid id, PushKeyRequest request, HttpContext context, [FromServices] Dispatcher dispatcher)
    {
        var errors = new Dictionary<string, string[]>();
        CheckId(request.WorkerId, errors);
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        switch (await dispatcher.PushKey(context.Worker(), id, request.WorkerId!.Value, context.RequestAborted))
        {
            case FreshKey.Made { Key: var key }:
                context.Response.Headers.CacheControl = "no-store";
                return TypedResults.Ok(key);
            case FreshKey.Unavailable:
                return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "GitHub did not answer",
                    detail: "No push key could be made now. Ask again.");
            default:
                return NoSuchJob();
        }
    }

    /// <summary>The one answer for a job the worker does not hold, whatever the reason, so a
    /// worker cannot tell another's job from none.</summary>
    internal static ProblemHttpResult NoSuchJob() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such job", detail: "this worker holds no such job under way");

    internal static void CheckId(Guid? id, Dictionary<string, string[]> errors)
    {
        if (id is not { } value || value == Guid.Empty)
        {
            errors["worker_id"] = ["must be the worker's id, a UUID that is not all zeros"];
        }
    }

    private static void CheckText(string field, string? value, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxText)
        {
            errors[field] = [$"must be text of 1 to {MaxText} characters, not only spaces"];
        }
    }

    internal static ProblemHttpResult Invalid(Dictionary<string, string[]> errors) =>
        TypedResults.Problem(new HttpValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status422UnprocessableEntity,
            Title = "The request breaks a rule",
            Detail = string.Join("; ", errors.Select(pair => $"{pair.Key} {pair.Value[0]}")),
        });

    private static ProblemHttpResult NoSuchProject() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such project", detail: "the project does not exist");

    /// <summary>A user's route that an agent token at <c>read</c> or above may call too, in the
    /// <c>Authorization</c> header, named in the schema with the problems it may answer, as the
    /// projects' routes are. See "Agents" in devflow/README.md.</summary>
    private static RouteHandlerBuilder ReadRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems)
    {
        route.RequireAuthorization(PlatformAuthPolicies.ApiAtRead)
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description + " Without a valid token, 401 with an empty body; a change from another origin, 403.")
            .Produces(StatusCodes.Status401Unauthorized);
        foreach (var status in problems)
        {
            route.ProducesProblem(status);
        }

        return route;
    }

    /// <summary>A worker's route, under <see cref="WorkerAuthentication.Policy"/> alone, named in
    /// the schema with the problems it may answer.</summary>
    internal static RouteHandlerBuilder WorkerRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems)
    {
        route.RequireAuthorization(WorkerAuthentication.Policy)
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description + " Takes the worker's key, its slot's, as Authorization: Bearer dfw_…, and nothing else: without a key a slot has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.")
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