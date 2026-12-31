using System.Globalization;

using DevFlow.Api;
using DevFlow.CodeHost;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

namespace DevFlow.Projects;

/// <summary>
/// Projects over HTTP, every route under the <c>Api</c> policy and the origin check: what the
/// person can connect, connecting, listing and disconnecting, and a project's settings. Each needs
/// a linked GitHub account, except listing, disconnecting and the settings. See "Connecting a
/// repository" and "Cards" in devflow/README.md.
/// </summary>
public static class ProjectEndpoints
{
    /// <param name="origin">The platform's public origin, under which the fake's install page
    /// is.</param>
    public static IEndpointRouteBuilder MapProjects(this IEndpointRouteBuilder routes, Uri origin)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(origin);

        routes.MapGet("/devflow/api/github/repositories", async Task<Results<Ok<Connectable>, ProblemHttpResult>> (HttpContext context, [FromServices] ProjectStore projects) =>
                await projects.Connectable(context.UserId(), origin, context.RequestAborted) switch
                {
                    ProjectOutcome<Connectable>.Done { Value: var connectable } => TypedResults.Ok(connectable),
                    var refused => Problem(context, refused),
                })
            .Route("listConnectableRepositories", "The repositories the caller can connect",
                "Every installation of the app the caller's GitHub account can reach, read as them, with the account it is on and its repositories, sorted by name, each saying whether it is already a project; and install_url, where to install the app. 409 when GitHub is not linked or the link has expired, 503 when GitHub did not answer.",
                StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

        var projects = routes.MapGroup("/devflow/api/projects");

        projects.MapGet("", async (HttpContext context, [FromServices] ProjectStore store, [FromServices] Reading.WaitingStore waiting) =>
                TypedResults.Ok(ProjectList.NeedingYou(await store.List(context.UserId(), context.RequestAborted), await waiting.For(context.UserId(), context.RequestAborted))))
            .ReadRoute("listProjects", "The caller's projects",
                "Each connected repository, by owner and name, with last_read_at, when its last read that succeeded was, null before any; paused_at, when the caller paused it, null while it is not paused on its own, a pause of everything being in held; and its summary, computed from what Dev flow stored: cards, its cards counted by group, needs_you, the project's number in GET /devflow/api/waiting, every item of it that is the project's, as its board's Needs you says it, in_progress (reading, building, checking, reviewing and fixing), queued (queued and held) and done, an ignored card in none; workers, count, how many have said hello, and, of each slot's worker seen in the last day by its state, the one rule getDisplay and listWorkers read, online, how many are working, free or on hold, working, whether one is working, and problems, how many have a problem, not heard from for two minutes or not started by their slot; and held and cannot_run, the values listWorkers answers; setting_up, its setup steps done of total, six, while its state is setting_up, null once it is registered; and feature, its open feature, neither merged, closed nor ignored, with the most cards landed, the lowest number among equals, its number, title, landed, its cards in done, and total, its cards but an ignored one, null with none open.");

        projects.MapPost("", Connect)
            .Route("connectRepository", "Connect a repository, which makes it a project",
                "Asks GitHub, as the caller, whether the repository is among those of the installation they can reach, and only then stores it, with the owner and name GitHub gave. 201 with the project. 404 for a repository the caller cannot reach through that installation, 409 when it is already a project or GitHub is not linked, 422 naming a missing field, 503 when GitHub did not answer.",
                StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity, StatusCodes.Status503ServiceUnavailable);

        projects.MapDelete("/{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, HttpContext context, [FromServices] ProjectStore store) =>
                await store.Disconnect(context.UserId(), id, context.RequestAborted)
                    ? TypedResults.NoContent()
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such project", detail: "the project does not exist"))
            .Route("disconnectProject", "Disconnect a project",
                "204, and everything Dev flow stored for it goes with it. Nothing changes on GitHub. 404 for a project the caller does not have.",
                StatusCodes.Status404NotFound);

        projects.MapGet("/{id:guid}/settings", async Task<Results<Ok<ProjectSettings>, ProblemHttpResult>> (Guid id, HttpContext context, [FromServices] ProjectSettingsStore store, [FromServices] ICodeHost host) =>
                await store.Get(context.UserId(), id, context.RequestAborted) is { } settings
                    ? TypedResults.Ok(await WithGrant(settings, id, context, store, host))
                    : NoSuchProject())
            .ReadRoute("getProjectSettings", "A project's settings",
                "The labels that pick and hold its cards, mark what needs the caller and mark a card for their review; whether a card's pull request waits for them, never, sometimes or always, with the three conditions of sometimes and the paths it watches; its trusted accounts, the GitHub logins whose cards, edits and comments count, the caller's linked login first and marked as theirs; the model that reads, builds and reviews its cards and the limits of its runs, run_budget_usd among them, the most a run may cost in whole US dollars; and questions, whether a card its reading found questions in waits for the caller's answers rather than going on the reader's recommendations; daily_token_budget, the tokens its runs may use in a day in the caller's time zone before it starts nothing new until midnight, null for off; runs_on, what its runs log in with, subscription, the default, subscription_then_api_key, the subscription and the caller's API key while their subscription is at its usage limit, or api_key, the caller's API key alone; api_daily_usd, its daily cap on the API key in whole US dollars, the cost of its runs on the key that finished today in the caller's time zone by Claude Code's estimate before it starts nothing new on the key, null on the subscription alone; worker_memory_gb, the memory each of its workers is given in whole gigabytes, 2 by default, which saveWorkerMemory changes; agents_change_ci, whether agents may push changes to its .github/workflows/, false by default and outside every preset; ci_grant, whether its installation has granted the app Workflows, which agents_change_ci needs, granted for workflows write, not_granted for read, nothing or an installation GitHub does not have, or unread when GitHub did not answer, read from GitHub as the app each time and kept there for five minutes, never stored; rerun_failed_ci, whether CI that failed on the head of a card's or a feature's pull request is run again once before it waits for the caller, true by default and outside every preset; actions_grant, whether its installation has granted the app Actions, which rerun_failed_ci needs, in the three words of ci_grant, granted for actions write, read as ci_grant is and never stored; and preset, the preset the settings match, fully_automatic, guided or only_i_merge, or custom, computed and never stored. 404 for a project the caller does not have.",
                StatusCodes.Status404NotFound);

        projects.MapPut("/{id:guid}/settings", SaveSettings)
            .Route("saveProjectSettings", "Change a project's settings",
                "Takes all twenty-six, never a preset, ci_grant or actions_grant, and answers them as saved with the preset they match and ci_grant and actions_grant as getProjectSettings reads them. A label is written, at most 50 characters, with no space at either end and no comma, and the four are different names whatever their case; waits_for_owner is never, sometimes or always, and sometimes has at least one of wait_when_marked, wait_when_paths and wait_when_decision; wait_paths is at most 100 glob patterns of at most 200 characters, none starting with ! or /, and a pattern given twice is kept once; trusted_logins is a list of GitHub logins that holds the caller's linked login, and a login given twice whatever its case is kept once; each model is opus, sonnet or haiku, and each limit within its range, run_budget_usd a whole number of US dollars from 1 to 100; questions is true or false; daily_token_budget is null for off or a whole number of millions of tokens from 1 000 000 to 10 000 000 000, and is never left out, which is refused with 400 rather than read as off; runs_on is subscription, subscription_then_api_key or api_key, and either of the last two only while the caller has given an API key, else 422 naming runs_on, \"Give an API key on the Projects page first\"; api_daily_usd is null on subscription and on either of the other two a whole number of US dollars from 1 to 1000, else 422 naming it; agents_change_ci is true or false, anything else 422 naming it, and is never left out, which is refused with 400 rather than read as off; check_minutes, the longest the project's check may take, is a whole number of minutes from 5 to 120, and is never left out, which is refused with 400; rerun_failed_ci is true or false, anything else 422 naming it, and is never left out, which is refused with 400 rather than read as either. worker_memory_gb is not among them: it is left as it is, whatever the body holds, and answered as stored. The first save also does the project's setup step settings, as accepting a setup run's proposal does. 422 naming each field that breaks a rule, 404 for a project the caller does not have.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity);

        projects.MapPut("/{id:guid}/run-settings", SaveRunSettings)
            .EverythingRoute("saveRunSettings", "Change a project's models and budgets alone",
                "Takes model_reading, model_building and model_reviewing, run_budget_usd, daily_token_budget and api_daily_usd, checked by saveProjectSettings's rules, and leaves every other setting as stored: the labels, what waits for the caller and its paths, the trusted accounts, runs_on, agents_change_ci, rerun_failed_ci, the other limits and worker_memory_gb. Each model is opus, sonnet or haiku; run_budget_usd a whole number of US dollars from 1 to 100; daily_token_budget null for off or a whole number of millions of tokens from 1 000 000 to 10 000 000 000; api_daily_usd null on subscription and on either of the other two a whole number of US dollars from 1 to 1000, by the project's stored runs_on, else 422 naming it. daily_token_budget and api_daily_usd are never left out, which is refused with 400 rather than read as off. Answers the settings as getProjectSettings does. Does not do the project's setup step settings. 422 naming each field that breaks a rule, 404 for a project the caller does not have.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity);

        projects.MapPut("/{id:guid}/worker-memory", SaveMemory)
            .EverythingRoute("saveWorkerMemory", "Change a project's memory per worker",
                "Takes worker_memory_gb, the memory each of the project's workers is given, its setup worker's too, a whole number of gigabytes from 1 to 16, else 422 naming it, and answers it as saved. A new project's is 2. getProjectSettings answers it, and saveProjectSettings never changes it. An agent token at everything may call it too, as the owner's devflow_change_settings does. Does not do the project's setup step settings. 404 for a project the caller does not have.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity);

        return routes;
    }

    private static async Task<Results<Ok<WorkerMemoryAnswer>, ProblemHttpResult>> SaveMemory(Guid id, WorkerMemoryRequest? request, HttpContext context, [FromServices] ProjectSettingsStore store)
    {
        if (WorkerMemory.Range.ProblemOf(request?.WorkerMemoryGb) is { } wrong)
        {
            return TypedResults.Problem(new HttpValidationProblemDetails(new Dictionary<string, string[]> { ["worker_memory_gb"] = [wrong] })
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = "The memory per worker breaks a rule",
                Detail = $"worker_memory_gb {wrong}",
            });
        }

        var memory = (int)request!.WorkerMemoryGb!.Value;
        return await store.SaveMemory(context.UserId(), id, memory, context.RequestAborted)
            ? TypedResults.Ok(new WorkerMemoryAnswer(memory))
            : NoSuchProject();
    }

    /// <summary>The settings with <see cref="ProjectSettings.CiGrant"/> and
    /// <see cref="ProjectSettings.ActionsGrant"/> read from the code host, as the app, for the
    /// project's installation.</summary>
    private static async Task<ProjectSettings> WithGrant(ProjectSettings settings, Guid id, HttpContext context, ProjectSettingsStore store, ICodeHost host) =>
        await store.RepositoryOf(context.UserId(), id, context.RequestAborted) is { } repository
            ? settings with
            {
                CiGrant = await CiGrant.Read(host, context.UserId(), repository, context.RequestAborted),
                ActionsGrant = await CiGrant.ReadActions(host, context.UserId(), repository, context.RequestAborted),
            }
            : settings;

    private static async Task<Results<Ok<ProjectSettings>, ProblemHttpResult>> SaveSettings(Guid id, SettingsRequest request, HttpContext context, [FromServices] ProjectSettingsStore store, [FromServices] ICodeHost host, [FromServices] TimeProvider time)
    {
        var (settings, trusted, errors) = request.Check(await store.Mine(context.UserId(), context.RequestAborted));
        if (settings is null || trusted is null)
        {
            return TypedResults.Problem(new HttpValidationProblemDetails(errors)
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = "The settings break a rule",
                Detail = string.Join("; ", errors.Select(pair => $"{pair.Key} {pair.Value[0]}")),
            });
        }

        var (outcome, memory) = await store.Save(context.UserId(), id, settings, trusted, time.GetUtcNow(), context.RequestAborted);
        return outcome switch
        {
            SaveOutcome.Saved => TypedResults.Ok(await WithGrant(settings with { WorkerMemoryGb = memory }, id, context, store, host)),
            SaveOutcome.NoApiKey => TypedResults.Problem(new HttpValidationProblemDetails(new Dictionary<string, string[]> { ["runs_on"] = [RunsOn.NoApiKey] })
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = "The settings break a rule",
                Detail = $"runs_on: {RunsOn.NoApiKey}",
            }),
            _ => NoSuchProject(),
        };
    }

    /// <summary>The models and budgets alone, the one change of a project's settings an agent token
    /// may make, at <c>everything</c>: never the trusted accounts, the paths that wait for the owner,
    /// the labels or any other setting, which only <see cref="SaveSettings"/> takes. See "Agents" in
    /// devflow/README.md.</summary>
    private static async Task<Results<Ok<ProjectSettings>, ProblemHttpResult>> SaveRunSettings(Guid id, RunSettingsRequest request, HttpContext context, [FromServices] ProjectSettingsStore store, [FromServices] ICodeHost host)
    {
        var (change, errors) = request.Check();
        if (change is not null)
        {
            var (saved, capProblem) = await store.SaveRun(context.UserId(), id, change, context.RequestAborted);
            if (saved)
            {
                return await store.Get(context.UserId(), id, context.RequestAborted) is { } settings
                    ? TypedResults.Ok(await WithGrant(settings, id, context, store, host))
                    : NoSuchProject();
            }

            if (capProblem is null)
            {
                return NoSuchProject();
            }

            errors["api_daily_usd"] = [capProblem];
        }

        return TypedResults.Problem(new HttpValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status422UnprocessableEntity,
            Title = "The settings break a rule",
            Detail = string.Join("; ", errors.Select(pair => $"{pair.Key} {pair.Value[0]}")),
        });
    }

    private static ProblemHttpResult NoSuchProject() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such project", detail: "the project does not exist");

    private static async Task<Results<Created<Project>, ProblemHttpResult>> Connect(ConnectRequest request, HttpContext context, [FromServices] ProjectStore store)
    {
        var missing = new Dictionary<string, string[]>();
        if (request.InstallationId is not > 0)
        {
            missing["installation_id"] = ["must be the installation's id, a positive number"];
        }

        if (request.RepositoryId is not > 0)
        {
            missing["repository_id"] = ["must be the repository's id, a positive number"];
        }

        if (missing.Count > 0)
        {
            return TypedResults.Problem(new HttpValidationProblemDetails(missing)
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = "The request breaks a rule",
                Detail = string.Join("; ", missing.Select(pair => $"{pair.Key} {pair.Value[0]}")),
            });
        }

        var outcome = await store.Connect(context.UserId(), request.InstallationId!.Value, request.RepositoryId!.Value, context.RequestAborted);
        return outcome is ProjectOutcome<Project>.Done { Value: var project }
            ? TypedResults.Created($"/devflow/api/projects/{project.Id}", project)
            : Problem(context, outcome);
    }

    /// <summary>Why an operation did not happen, as a problem document, with
    /// <c>Retry-After</c> when GitHub said when to try again.</summary>
    private static ProblemHttpResult Problem<T>(HttpContext context, ProjectOutcome<T> outcome)
    {
        switch (outcome)
        {
            case ProjectOutcome<T>.NotLinked:
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "GitHub is not linked",
                    detail: "Link your GitHub account on the Projects page, then connect a repository.");
            case ProjectOutcome<T>.NeedsRelink:
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Your GitHub link has expired",
                    detail: "Link GitHub again on the Projects page, then connect a repository.");
            case ProjectOutcome<T>.NotReachable:
                return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such repository",
                    detail: "Your GitHub account cannot reach that repository through that installation of the app.");
            case ProjectOutcome<T>.AlreadyConnected:
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "This repository is already a project",
                    detail: "It is listed under Projects.");
            case ProjectOutcome<T>.Unavailable { RetryAt: var retryAt }:
                if (retryAt is { } at)
                {
                    var seconds = Math.Max(0, (long)Math.Ceiling((at - context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow()).TotalSeconds));
                    context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                }

                return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "GitHub did not answer",
                    detail: "Try again in a moment.");
            default:
                throw new ArgumentException("a finished operation is not a problem", nameof(outcome));
        }
    }

    /// <summary>A route under the <c>Api</c> policy, named in the schema with the problems it may
    /// answer, as review's routes are.</summary>
    private static RouteHandlerBuilder Route(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems) =>
        Route(route, PlatformAuthPolicies.Api, name, summary, description, problems);

    /// <summary>A route as <see cref="Route(RouteHandlerBuilder, string, string, string, int[])"/>
    /// makes one, that an agent token at <c>read</c> or above may call too, in the
    /// <c>Authorization</c> header. See "Agents" in devflow/README.md.</summary>
    private static RouteHandlerBuilder ReadRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems) =>
        Route(route, PlatformAuthPolicies.ApiAtRead, name, summary, description, problems);

    /// <summary>A route as <see cref="Route(RouteHandlerBuilder, string, string, string, int[])"/>
    /// makes one, that an agent token at <c>everything</c> may call too, in the <c>Authorization</c>
    /// header: only the owner's models, budgets and memory per worker, never what protects him.
    /// See "Agents" in devflow/README.md.</summary>
    private static RouteHandlerBuilder EverythingRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems) =>
        Route(route, PlatformAuthPolicies.ApiAtEverything, name, summary, description, problems);

    private static RouteHandlerBuilder Route(RouteHandlerBuilder route, string policy, string name, string summary, string description, int[] problems)
    {
        route.RequireAuthorization(policy)
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description + " Without a valid token, 401 with an empty body; a change from another origin, 403.")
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