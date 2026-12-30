using DevFlow.Api;
using DevFlow.Protocol;
using DevFlow.Workers;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

namespace DevFlow.Machines;

/// <summary>What "Add a machine" answers, the one time its code is sent.</summary>
/// <param name="Code">The code, <c>dfe_</c> and the base64url of 16 random bytes.</param>
/// <param name="ExpiresAt">When it stops enrolling, an hour from now.</param>
/// <param name="Command">The command that installs the machine program on any machine, at the
/// public origin, with the code in it.</param>
/// <param name="LocalCommand">The same for the machine the platform runs on, at
/// <c>DEVFLOW_LOCAL_URL</c>.</param>
public sealed record MachineEnrollment(string Code, DateTimeOffset ExpiresAt, string Command, string LocalCommand);

/// <summary>
/// Machines over HTTP. The user's three, under the <c>Api</c> policy and the origin check: the
/// list, a new code with its commands, and removing one. The machine's, under
/// <see cref="MachineAuthentication.Policy"/> and outside the origin check: <c>enroll</c>, which
/// alone takes no key, since it is how a machine gets one, <c>hello</c>, <c>sync</c>, a new
/// key for one of its slots, the recipe of one of its worker slots, and the base image's build
/// context. The machine's take and answer <c>DevFlow.Protocol</c>'s types at
/// <see cref="MachineApi"/>'s paths, which the machine program sends. See "Machines" in devflow/README.md.
/// </summary>
public static class MachineEndpoints
{
    /// <summary>The most a machine's text may hold, as the table's checks say.</summary>
    private const int MaxText = 255;

    /// <param name="release">Dev flow's release, <c>DEVFLOW_RELEASE</c>, which <c>hello</c>
    /// answers.</param>
    /// <param name="install">The commands "Add a machine" shows.</param>
    /// <param name="image">The base image every worker runs on, <c>DEVFLOW_WORKER_IMAGE</c>,
    /// which <c>sync</c> answers.</param>
    public static IEndpointRouteBuilder MapMachines(this IEndpointRouteBuilder routes, string release, MachineInstall install, string image)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentException.ThrowIfNullOrEmpty(release);
        ArgumentException.ThrowIfNullOrEmpty(image);
        ArgumentNullException.ThrowIfNull(install);

        routes.MapGet("/devflow/api/machines", async (HttpContext context, [FromServices] MachineStore store) =>
                TypedResults.Ok((await store.List(context.UserId(), context.RequestAborted))
                    .Select(machine => machine with { ProgramCurrent = machine.ProgramVersion is { } version ? version == release : null })
                    .ToList()))
            .UserRoute("listMachines", "The caller's machines",
                "Every machine the caller enrolled, by when it did, with its name, os, arch, program_version and docker as it last said hello, both null before its first, docker_memory_bytes, Docker's memory as it last said, null before its first hello and while Docker was not running, memory_placed_gb, the sum over its wanted slots of each project's memory per worker, last_seen_at, when it enrolled or last said hello, online, whether that was less than 60 seconds ago, program_current, whether program_version is Dev flow's release, DEVFLOW_RELEASE, null before its first hello, and update_problem, why its program could not update itself to that release, as its last hello said, null when it did not say. Never its key, and never another user's machine.");

        routes.MapPost("/devflow/api/machines/enrollment", async (HttpContext context, [FromServices] MachineEnrollments enrollments) =>
            {
                var code = await enrollments.Make(context.UserId(), context.RequestAborted);
                // Sent once, and kept by no cache on the way.
                context.Response.Headers.CacheControl = "no-store";
                return TypedResults.Ok(new MachineEnrollment(code.Code, code.ExpiresAt, install.Command(code.Code), install.LocalCommand(code.Code)));
            })
            .UserRoute("newMachineEnrollment", "A code that enrols a machine",
                "A new code, dfe_ and the base64url of 16 random bytes, answered this once with Cache-Control: no-store, with expires_at, an hour from now, and the two commands that install the machine program with it: command, at the public origin, for any machine, and local_command, at DEVFLOW_LOCAL_URL, for the machine the platform runs on, which cannot reach its own public address. Dev flow keeps only the code's SHA-256. It enrols one machine, once, within the hour; a newer code ends no older one.");

        routes.MapDelete("/devflow/api/machines/{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, HttpContext context, [FromServices] MachineStore store) =>
                await store.Remove(context.UserId(), id, context.RequestAborted)
                    ? TypedResults.NoContent()
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such machine", detail: "the machine does not exist"))
            .UserRoute("removeMachine", "Remove a machine",
                "Removes the machine and its key, so the key is refused from its next request. 204. 404 for a machine the caller does not have, another user's among them.",
                StatusCodes.Status404NotFound);

        routes.MapPut("/devflow/api/machines/{id:guid}/keep-free", async Task<Results<Ok<KeepFreeRequest>, ProblemHttpResult>> (Guid id, KeepFreeRequest request, HttpContext context, [FromServices] MachineStore store) =>
            {
                if (MachineStore.KeepFree.ProblemOf(request.KeepFreeGb) is { } wrong)
                {
                    return Workers.WorkerEndpoints.Invalid(new Dictionary<string, string[]> { ["keep_free_gb"] = [wrong] });
                }

                var gigabytes = (int)request.KeepFreeGb!.Value;
                return await store.SetKeepFree(context.UserId(), id, gigabytes, context.RequestAborted)
                    ? TypedResults.Ok(new KeepFreeRequest(gigabytes))
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such machine", detail: "the machine does not exist");
            })
            .UserRoute("saveKeepFree", "What a machine keeps free for other things",
                "Takes {\"keep_free_gb\"}, a whole number of GB from 0 to 64, else 422 naming it, and answers it as saved: what the machine keeps free of Docker's memory for other containers than Dev flow's, which a copy of a feature never takes. 2 until set. 404 for a machine the caller does not have, another user's among them.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity);

        routes.MapPost(MachineApi.EnrollPath, Enroll)
            .AllowAnonymous()
            .WithName("machineEnroll")
            .WithSummary("A machine trades a code for its key")
            .WithDescription("The code \"Add a machine\" showed, and the machine's name, os, macos or linux, and arch, arm64 or x64. Marks the code used, records the machine as the code's user's, seen now, and answers its machine_id and its key, dfm_ and the base64url of 32 random bytes, with Cache-Control: no-store, the one time the key is sent: Dev flow keeps only its SHA-256. The one machine route without a key, no Origin needed, and no cookie read or set. 401 with an empty body for a code that is missing, not of the shape dfe_ and 22 base64url characters, not made, used already or made an hour ago or more, the same whatever the reason; 422 naming a field that breaks a rule, which spends no code.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        routes.MapPost(MachineApi.HelloPath, (MachineHelloRequest request, HttpContext context, [FromServices] MachineStore store) => Hello(request, context, store, release))
            .MachineRoute("machineHello", "A machine says what it is and runs",
                "The machine's name, os, macos or linux, arch, arm64 or x64, program_version, the machine program's, docker, running or why Docker is not, docker_memory_bytes, Docker's MemTotal in bytes, more than zero, which may be left out or null, when Docker is not running, and update_problem, why the program could not update itself to Dev flow's release, 1 to 500 characters, not only spaces, which may be left out or null, when it did not fail. Records them, a hello without update_problem clearing the last, and marks the machine seen now, and answers release, Dev flow's release, DEVFLOW_RELEASE, which the program updates itself to when it is not its own. 422 naming a field that is missing or breaks a rule: every one but docker_memory_bytes and update_problem is required, and each other text is 1 to 255 characters, not only spaces.",
                StatusCodes.Status422UnprocessableEntity);

        routes.MapPost(MachineApi.SyncPath, (MachineSyncRequest request, HttpContext context, [FromServices] MachineStore store) => Sync(request, context, store, image))
            .MachineRoute("machineSync", "A machine reports what it runs and is told its slots",
                "listed, whether Docker listed the containers this time, false while it could not; containers, each container of its own the machine program runs: slot_id, the slot it was started for, state, Docker's, recipe_version, the recipe it was built from, null for a setup worker, and base_image; at most 256, and none when listed is false; and slots, how each slot stands on the machine as the program last reconciled it, at most 256, each slot_id, given once, state, starting, building, rebuilding, replacing, running, waiting or failed, and problem, 1 to 500 characters, not only spaces, or null, and address, for a try slot, the address of the Tailscale node beside its copy, https:// and a host ending in .ts.net with no port or path, which may be left out or null. Stores each reported slot's state and problem when it is one of the machine's, and an address as where its copy, not ended and with none yet, is opened, which its job waits for, a slot it says nothing of keeping what it had, and another machine's changing nothing. Marks the machine seen now, deletes every slot of the machine that is not wanted and for which no container is reported, but one lent to a copy of a feature, whose place it frees then, only when listed is true, and answers base_image, DEVFLOW_WORKER_IMAGE, and slots, every slot left on the machine, wanted or not, a copy's try slot among them, by project: id, project_id, project_name, the project's name as containers are named, kind, worker, setup, trial or try, number, wanted, memory_gb, the project's memory per worker, recipe_version, the project's recipe as last read for a worker slot, the commit of the trial it is for for a trial slot, the copy's commit for a try slot, null for a setup slot, trial, the trial a trial slot is for, the oldest of its project's not ended, null for any other slot and for a trial slot no trial wants, copy, the copy a try slot is for, not ended, null for any other, busy, whether a worker of the slot holds a run in progress, handed out and not ended or found lost, and retry, true once after the owner pressed \"Try again\" on the slot, which this sync clears, so the program tries again at once a build or a start that failed. Never another machine's slots. 422 naming a field that is missing or breaks a rule.",
                StatusCodes.Status422UnprocessableEntity)
            .Produces<MachineSyncAnswer>(StatusCodes.Status200OK);

        routes.MapPost(MachineApi.SlotKeyRoute, SlotKey)
            .MachineRoute("machineSlotKey", "A machine gets a new key for one of its slots",
                "A new worker key for the slot, dfw_ and the base64url of 32 random bytes, answered this once as key with Cache-Control: no-store, which the machine program hands the worker it starts there through its environment. Dev flow keeps only its SHA-256. It replaces the slot's last key at once, so a worker holding that one is refused from its next request; another slot's key is untouched. The program asks for one each time it starts a worker; for a trial slot, the trial it is for begins building. 409 for a slot of the machine's that is not wanted, since no worker is to start in it; 404 for any other slot, another machine's or another user's among them, the same as for none.",
                StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .Produces<SlotKeyAnswer>(StatusCodes.Status200OK);

        routes.MapPost(MachineApi.SlotTailscaleRoute, SlotTailscale)
            .MachineRoute("machineSlotTailscale", "A machine gets the Tailscale key for the node beside a copy",
                $"For a wanted try slot of the machine's whose copy of a feature has not ended: key, the secret of the owner's Tailscale OAuth client with {Tailscale.TailscaleKeys.NodeOptions} added, so the node stays and needs no approval, and url, where the copy's project answers inside its container, which the node serves on 443; answered with Cache-Control: no-store, and handed by the machine program to the node through the docker process's environment alone. 409 with why, as detail, when the owner has given no key, saying where to give it. 404 for any other slot, one not wanted, of another kind, another machine's or another user's among them, the same as for none.",
                StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .Produces<TailscaleKeyAnswer>(StatusCodes.Status200OK);

        routes.MapPost(MachineApi.CopyNodeFailedRoute, CopyNodeFailed)
            .MachineRoute("machineCopyNodeFailed", "A machine reports that the node beside a copy failed",
                $"reason, what the Tailscale node beside the copy of a feature came to, in words, with its last lines, 1 to {CopyNodeFailedRequest.MostReason} characters: it exited, Tailscale refusing the key among the reasons, or had no name within two minutes. The copy, while it has not ended, ends failed with it, and gives its place back. 204, also for a copy that had ended already, which keeps how it ended. 404 for a copy that is not on the machine, another machine's and another user's among them, the same as for none. 422 naming reason when it is missing or breaks its rule.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity);

        routes.MapGet(MachineApi.SlotRecipeRoute, SlotRecipe)
            .MachineRoute("machineSlotRecipe", "A machine fetches the recipe of one of its worker slots",
                $"What GET {Protocol.WorkerApi.RecipePath} answers a worker of the slot, read and recorded the same way: the file {Recipes.RecipeEndpoints.RecipePath} of the slot's project, as text/plain with the commit it was read at in {Recipes.RecipeEndpoints.VersionHeader}, X-Content-Type-Options: nosniff and Cache-Control: no-store; 404 when the repository has none; 422 naming the line when it copies files into the image; 503 when GitHub did not answer. With the machine's own key, so the machine program builds the image of a worker it replaces while the slot's old worker still holds a run, and no slot key is made or replaced. 404 for a slot that is not one of the machine's worker slots, its setup slot, which has no recipe, another machine's and another user's among them, the same as for none.",
                StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable)
            .Produces<string>(StatusCodes.Status200OK, "text/plain")
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        routes.MapPost(MachineApi.TrialBuildFailedRoute, TrialBuildFailed)
            .MachineRoute("machineTrialBuildFailed", "A machine reports that a trial's image failed to build",
                $"output, the build's last lines, 1 to {Trials.TrialStore.MostOutput:N0} characters. The trial, while it waits or builds, ends failed with them and no exit code, its last 200 lines kept, and its project's trial slot moves to its next trial or is no longer wanted. 204, also for a trial that had ended already, which keeps how it ended. 404 for a trial whose project has no trial slot on the machine, another machine's and another user's among them, the same as for none. 422 naming output when it is missing or breaks its rule.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity);

        routes.MapPost(MachineApi.CopyBuildFailedRoute, CopyBuildFailed)
            .MachineRoute("machineCopyBuildFailed", "A machine reports that a copy's image failed to build",
                $"output, the build's last lines, 1 to {Trials.TrialStore.MostOutput:N0} characters. The copy of a feature, while it has not ended, ends failed, its problem saying its image did not build with the start and the end of them within 500 characters, and gives its place back. 204, also for a copy that had ended already, which keeps how it ended. 404 for a copy that is not on the machine, another machine's and another user's among them, the same as for none. 422 naming output when it is missing or breaks its rule.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity);

        routes.MapGet(MachineApi.BaseContextPath, (HttpContext context, [FromServices] BaseContext packed) => BaseContextAnswer(context, packed, image))
            .MachineRoute("machineBaseContext", "A machine fetches the base image's build context",
                $"The build context of the base image every worker runs on: {MachineApi.BaseContextDockerfile} and every path it copies, at their paths in the repository, as a gzipped tarball packed into Dev flow's image at its release, so a machine that lacks the image builds it with docker build -f {MachineApi.BaseContextDockerfile} -t <image> - and the tarball on standard input. Answered as application/gzip with {MachineApi.BaseImageHeader}, the image it builds, DEVFLOW_WORKER_IMAGE, the same base_image sync answers; ETag, the tarball's SHA-256 in lowercase hex in double quotes, which the program checks what it read against; and Cache-Control: no-store. 404 when Dev flow has no packed context, as in a test build and on the dev stack, which build the base image themselves.",
                StatusCodes.Status404NotFound)
            .Produces<Stream>(StatusCodes.Status200OK, "application/gzip");

        return routes;
    }

    private static Results<FileContentHttpResult, ProblemHttpResult> BaseContextAnswer(HttpContext context, BaseContext packed, string image)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!packed.Packed)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No base context",
                detail: "Dev flow has no packed base context, so the base image is built where Dev flow runs");
        }

        context.Response.Headers[MachineApi.BaseImageHeader] = image;
        return TypedResults.Bytes(packed.Bytes, "application/gzip", entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{packed.Sha256}\""));
    }

    private static async Task<Results<Ok<MachineSyncAnswer>, UnauthorizedHttpResult, ProblemHttpResult>> Sync(MachineSyncRequest request, HttpContext context, MachineStore store, string image)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Listed is null)
        {
            errors["listed"] = ["must be true, Docker listed the containers, or false, it could not"];
        }

        if (request.Containers is not { } containers || containers.Count > MachineSyncRequest.MostContainers)
        {
            errors["containers"] = [$"must be a list of at most {MachineSyncRequest.MostContainers} containers"];
        }
        else if (request.Listed == false && containers.Count > 0)
        {
            errors["containers"] = ["must be empty when Docker could not list them"];
        }
        else
        {
            for (var index = 0; index < containers.Count; index++)
            {
                var field = $"containers[{index}]";
                if (containers[index] is not { } container)
                {
                    errors[field] = ["must be a container"];
                    continue;
                }

                if (container.SlotId is not { } slot || slot == Guid.Empty)
                {
                    errors[$"{field}.slot_id"] = ["must be the slot's id, a UUID that is not all zeros"];
                }

                CheckText($"{field}.state", container.State, errors);
                CheckText($"{field}.base_image", container.BaseImage, errors);
                if (container.RecipeVersion is not null)
                {
                    CheckText($"{field}.recipe_version", container.RecipeVersion, errors);
                }
            }
        }

        CheckReports(request.Slots, errors);
        if (errors.Count > 0)
        {
            return WorkerEndpoints.Invalid(errors);
        }

        // Not listed, nothing is known gone, so nothing is deleted.
        IReadOnlyCollection<Guid>? reported = request.Listed == true ? [.. request.Containers!.Select(container => container.SlotId!.Value)] : null;

        // The machine was removed between finding the key and now, and the key with it.
        return await store.Sync(context.Machine(), reported, request.Slots ?? [], context.RequestAborted) is { } slots
            ? TypedResults.Ok(new MachineSyncAnswer(image, slots))
            : TypedResults.Unauthorized();
    }

    /// <summary>The checks on a sync's <c>slots</c>, each named by its index; none when it is
    /// left out.</summary>
    private static void CheckReports(IReadOnlyList<MachineSlotReport?>? reports, Dictionary<string, string[]> errors)
    {
        if (reports is null)
        {
            return;
        }

        if (reports.Count > MachineSyncRequest.MostContainers)
        {
            errors["slots"] = [$"must be a list of at most {MachineSyncRequest.MostContainers} slots"];
            return;
        }

        var seen = new HashSet<Guid>();
        for (var index = 0; index < reports.Count; index++)
        {
            var field = $"slots[{index}]";
            if (reports[index] is not { } report)
            {
                errors[field] = ["must be a slot"];
                continue;
            }

            if (report.SlotId is not { } slot || slot == Guid.Empty)
            {
                errors[$"{field}.slot_id"] = ["must be the slot's id, a UUID that is not all zeros"];
            }
            else if (!seen.Add(slot))
            {
                errors[$"{field}.slot_id"] = ["is given twice: each slot once"];
            }

            if (report.State is not { } state || !SlotStates.All.Contains(state))
            {
                errors[$"{field}.state"] = [$"must be one of {string.Join(", ", SlotStates.All)}"];
            }

            if (report.Problem is { } problem && (string.IsNullOrWhiteSpace(problem) || problem.Length > SlotStates.MostProblem))
            {
                errors[$"{field}.problem"] = [$"must be text of 1 to {SlotStates.MostProblem} characters, not only spaces, or null"];
            }

            if (report.Address is { } address && !TryAddress.IsOne(address))
            {
                errors[$"{field}.address"] = [$"must be https:// and a host ending in {TryAddress.Domain}, with no port or path, or null"];
            }
        }
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> TrialBuildFailed(Guid id, TrialBuildFailedRequest request, HttpContext context, [FromServices] Trials.TrialStore trials)
    {
        if (request.Output is not { } output || output.Trim().Length == 0 || output.Length > Trials.TrialStore.MostOutput)
        {
            return WorkerEndpoints.Invalid(new Dictionary<string, string[]> { ["output"] = [$"must be text of 1 to {Trials.TrialStore.MostOutput} characters, not only spaces"] });
        }

        return await trials.BuildFailed(context.Machine(), id, output, context.RequestAborted) == Trials.TrialStore.BuildFailure.Recorded
            ? TypedResults.NoContent()
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such trial", detail: "this machine has no trial slot for such a trial");
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> CopyBuildFailed(Guid id, TrialBuildFailedRequest request, HttpContext context, [FromServices] Copies.CopyStore copies)
    {
        if (request.Output is not { } output || output.Trim().Length == 0 || output.Length > Trials.TrialStore.MostOutput)
        {
            return WorkerEndpoints.Invalid(new Dictionary<string, string[]> { ["output"] = [$"must be text of 1 to {Trials.TrialStore.MostOutput} characters, not only spaces"] });
        }

        return await copies.BuildFailed(context.Machine(), id, output, context.RequestAborted)
            ? TypedResults.NoContent()
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such copy", detail: "this machine has no such copy");
    }

    private static async Task<Results<Ok<TailscaleKeyAnswer>, ProblemHttpResult>> SlotTailscale(Guid id, HttpContext context, [FromServices] Tailscale.TailscaleKeys keys)
    {
        // Kept by no cache on the way, whatever it answers.
        context.Response.Headers.CacheControl = "no-store";
        return await keys.ForNode(context.Machine(), id, context.RequestAborted) switch
        {
            Tailscale.NodeKey.Given { Key: var key, Url: var url } => TypedResults.Ok(new TailscaleKeyAnswer(key, url)),
            Tailscale.NodeKey.Missing { Why: var why } => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "No Tailscale key", detail: why),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such slot", detail: "this machine has no copy to start in such a slot"),
        };
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> CopyNodeFailed(Guid id, CopyNodeFailedRequest request, HttpContext context, [FromServices] Copies.CopyStore copies)
    {
        if (request.Reason is not { } reason || reason.Trim().Length == 0 || reason.Length > CopyNodeFailedRequest.MostReason)
        {
            return WorkerEndpoints.Invalid(new Dictionary<string, string[]> { ["reason"] = [$"must be text of 1 to {CopyNodeFailedRequest.MostReason} characters, not only spaces"] });
        }

        return await copies.NodeFailed(context.Machine(), id, reason, context.RequestAborted)
            ? TypedResults.NoContent()
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such copy", detail: "this machine has no such copy");
    }

    private static async Task<Results<Ok<SlotKeyAnswer>, ProblemHttpResult>> SlotKey(Guid id, HttpContext context, [FromServices] WorkerKeys keys, [FromServices] Trials.TrialStore trials, [FromServices] Copies.CopyStore copies)
    {
        switch (await keys.Make(context.Machine(), id, context.RequestAborted))
        {
            case Workers.SlotKey.Made { Key: var key }:
                // A trial slot's worker starting is its trial building, recorded apart, under the
                // project's row, so it never waits on a trial's end the other way round.
                await trials.Building(context.Machine(), id, context.RequestAborted);
                // And a try slot's is its copy building.
                await copies.Building(context.Machine(), id, context.RequestAborted);
                // Sent once, and kept by no cache on the way.
                context.Response.Headers.CacheControl = "no-store";
                return TypedResults.Ok(new SlotKeyAnswer(key));
            case Workers.SlotKey.NotWanted:
                return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Slot not wanted",
                    detail: "this slot is not wanted, so no worker is to start in it");
            default:
                return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such slot", detail: "this machine has no such slot");
        }
    }

    private static async Task<Results<ContentHttpResult, ProblemHttpResult>> SlotRecipe(
        Guid id, HttpContext context, [FromServices] MachineStore machines, [FromServices] WorkerStore store, [FromServices] CodeHost.ICodeHost host, [FromServices] TimeProvider time)
    {
        var caller = context.Machine();
        if (await machines.WorkerSlotProject(caller, id, context.RequestAborted) is not { } project)
        {
            context.Response.Headers.CacheControl = "no-store";
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such slot", detail: "this machine has no such worker slot");
        }

        return await Recipes.RecipeEndpoints.Answer(context, caller.UserId, project, store, host, time);
    }

    private static async Task<Results<Ok<EnrollAnswer>, UnauthorizedHttpResult, ProblemHttpResult>> Enroll(EnrollRequest request, HttpContext context, [FromServices] MachineEnrollments enrollments)
    {
        // The fields first, so a request that breaks a rule spends no code.
        var errors = new Dictionary<string, string[]>();
        CheckText("name", request.Name, errors);
        CheckOs(request.Os, errors);
        CheckArch(request.Arch, errors);
        if (errors.Count > 0)
        {
            return WorkerEndpoints.Invalid(errors);
        }

        if (await enrollments.Enroll(request.Code, new MachineIntro(request.Name!, request.Os!, request.Arch!), context.RequestAborted) is not { } enrolled)
        {
            return TypedResults.Unauthorized();
        }

        // Sent once, and kept by no cache on the way.
        context.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(new EnrollAnswer(enrolled.MachineId, enrolled.Key));
    }

    private static async Task<Results<Ok<MachineHelloAnswer>, UnauthorizedHttpResult, ProblemHttpResult>> Hello(MachineHelloRequest request, HttpContext context, MachineStore store, string release)
    {
        var errors = new Dictionary<string, string[]>();
        CheckText("name", request.Name, errors);
        CheckOs(request.Os, errors);
        CheckArch(request.Arch, errors);
        CheckText("program_version", request.ProgramVersion, errors);
        CheckText("docker", request.Docker, errors);
        if (request.DockerMemoryBytes is <= 0)
        {
            errors["docker_memory_bytes"] = ["must be Docker's memory in bytes, more than zero, or left out"];
        }

        if (request.UpdateProblem is { } problem && (string.IsNullOrWhiteSpace(problem) || problem.Length > MachineHelloRequest.MostUpdateProblem))
        {
            errors["update_problem"] = [$"must be text of 1 to {MachineHelloRequest.MostUpdateProblem} characters, not only spaces, or left out"];
        }

        if (errors.Count > 0)
        {
            return WorkerEndpoints.Invalid(errors);
        }

        var report = new MachineReport(request.Name!, request.Os!, request.Arch!, request.ProgramVersion!, request.Docker!, request.DockerMemoryBytes, request.UpdateProblem);
        // The machine was removed between finding the key and now, and the key with it.
        return await store.Hello(context.Machine(), report, context.RequestAborted)
            ? TypedResults.Ok(new MachineHelloAnswer(release))
            : TypedResults.Unauthorized();
    }

    private static void CheckText(string field, string? value, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxText)
        {
            errors[field] = [$"must be text of 1 to {MaxText} characters, not only spaces"];
        }
    }

    private static void CheckOs(string? value, Dictionary<string, string[]> errors)
    {
        if (value is not ("macos" or "linux"))
        {
            errors["os"] = ["must be macos or linux"];
        }
    }

    private static void CheckArch(string? value, Dictionary<string, string[]> errors)
    {
        if (value is not ("arm64" or "x64"))
        {
            errors["arch"] = ["must be arm64 or x64"];
        }
    }

    /// <summary>A user's route, under the <c>Api</c> policy, named in the schema with the problems
    /// it may answer, as the workers' are.</summary>
    private static RouteHandlerBuilder UserRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems)
    {
        route.RequireAuthorization(PlatformAuthPolicies.Api)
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

    /// <summary>A machine's route, under <see cref="MachineAuthentication.Policy"/> alone, named in
    /// the schema with the problems it may answer.</summary>
    private static RouteHandlerBuilder MachineRoute(this RouteHandlerBuilder route, string name, string summary, string description, params int[] problems)
    {
        route.RequireAuthorization(MachineAuthentication.Policy)
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description + " Takes the machine's key as Authorization: Bearer dfm_…, and nothing else: without a key a machine has now, 401 with an empty body. No Origin is needed, and no cookie is read or set.")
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
/// <summary>What <c>PUT /devflow/api/machines/{id}/keep-free</c> takes and answers: the GB the
/// machine keeps free for other things. Taken as any number, so one with a fraction is refused naming
/// it rather than as the request's shape.</summary>
public sealed record KeepFreeRequest(decimal? KeepFreeGb);