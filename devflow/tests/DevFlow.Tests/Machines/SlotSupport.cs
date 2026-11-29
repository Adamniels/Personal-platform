using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Placements;

using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Machines;

/// <summary>
/// What the tests of a machine's slots share: a machine enrolled as the program enrols one, a
/// project placed on it, the machine's <c>sync</c> and a slot's key made as the program asks for
/// them, with the machine's key, no cookie and no <c>Origin</c>. See "Workers" and "Machines" in
/// devflow/README.md.
/// </summary>
internal static class Slots
{
    public const string SyncPath = "/devflow/api/machine/sync";

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string KeyPath(Guid slot) => $"/devflow/api/machine/slots/{slot}/key";

    /// <summary>A machine of <paramref name="user"/>'s, enrolled with a new code of theirs made by
    /// the store, as "Add a machine" makes one.</summary>
    public static async Task<(Guid Machine, string Key)> Machine(Routes routes, Guid user, string name = "mac-mini") =>
        await Machines.Enrolled(routes, name, await Machines.CodeOf(routes, user));

    /// <summary>
    /// Places <paramref name="workers"/> of the project on the machine, as the Workers card does
    /// but through the store, since the tests hold no token of anyone but the fixture's user, and
    /// keeping where else it is placed: the card saves the whole list.
    /// </summary>
    public static async Task Place(Routes routes, Guid user, Guid project, Guid machine, int workers)
    {
        var store = routes.App.Services.GetRequiredService<PlacementStore>();
        var placed = await store.List(user, project, Ct) ?? throw new InvalidOperationException("the user has no such project");
        var list = placed.Where(each => each.MachineId != machine).Select(each => (each.MachineId, each.Workers)).Append((machine, workers)).ToList();
        Assert.IsType<PlaceOutcome.Placed>(await store.Place(user, project, list, Ct));
    }

    /// <summary>The id of the project's slot of <paramref name="kind"/> and
    /// <paramref name="number"/> on the machine, read as the superuser.</summary>
    public static async Task<Guid> Slot(Routes routes, Guid project, Guid machine, int number = 1, string kind = WorkerSlots.Worker)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<Guid>(new CommandDefinition(
            "SELECT id FROM worker_slots WHERE project_id = @project AND machine_id = @machine AND kind = @kind AND number = @number",
            new { project, machine, kind, number },
            cancellationToken: Ct));
    }

    /// <summary>
    /// A key for a worker of the project, as the machine program gets one: a machine of
    /// <paramref name="user"/>'s, the project placed on it with one worker, and the key made for
    /// its worker slot 1. That slot is made wanted directly too, since a project whose recipe has
    /// not been read yet wants its setup slot instead, and a test reads it later; once it is, the
    /// placement wants the same slot. Answers the machine's key and the slot as well.
    /// </summary>
    public static async Task<(string Key, Guid Slot, string MachineKey, Guid Machine)> WorkerKey(Routes routes, Guid user, Guid project, string name = "mac-mini")
    {
        var (machine, machineKey) = await Machine(routes, user, name);
        await Place(routes, user, project, machine, 1);
        Guid slot;
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            slot = await admin.QuerySingleAsync<Guid>(new CommandDefinition(
                """
                INSERT INTO worker_slots (id, project_id, machine_id, user_id, kind, number, wanted)
                VALUES (uuidv7(), @project, @machine, @user, 'worker', 1, true)
                ON CONFLICT (project_id, machine_id, kind, number) DO UPDATE SET wanted = true
                RETURNING id
                """,
                new { project, machine, user },
                cancellationToken: Ct));
        }

        return (await NewKey(routes, machineKey, slot), slot, machineKey, machine);
    }

    /// <summary>The machine asking for a key for its slot.</summary>
    public static Task<HttpContext> MakeKey(Routes routes, string machineKey, Guid slot) =>
        Workers.Workers.AsWorker(routes.App, KeyPath(slot), "{}", null, Machines.Bearer(machineKey));

    /// <summary>The key the machine was given for its slot, after checking it was.</summary>
    public static async Task<string> NewKey(Routes routes, string machineKey, Guid slot)
    {
        var response = await MakeKey(routes, machineKey, slot);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (string)(await Machines.Json(response))["key"]!;
    }

    /// <summary>A container as the machine program reports one.</summary>
    public static JsonObject Container(Guid slot, string state = "running", string? recipe = "0123456789abcdef0123456789abcdef01234567", string image = "platform-hosted/devflow-worker:2026.11.28") =>
        new() { ["slot_id"] = slot, ["state"] = state, ["recipe_version"] = recipe, ["base_image"] = image };

    /// <summary>The machine's <c>sync</c>, reporting <paramref name="containers"/> as Docker listed
    /// them.</summary>
    public static Task<HttpContext> Sync(Routes routes, string machineKey, params JsonObject[] containers) =>
        Workers.Workers.AsWorker(routes.App, SyncPath, new JsonObject { ["listed"] = true, ["containers"] = new JsonArray([.. containers]) }.ToJsonString(), null, Machines.Bearer(machineKey));

    /// <summary>The machine's <c>sync</c> when Docker could not list its containers.</summary>
    public static Task<HttpContext> SyncNotListed(Routes routes, string machineKey) =>
        Workers.Workers.AsWorker(routes.App, SyncPath, """{"listed": false, "containers": []}""", null, Machines.Bearer(machineKey));

    /// <summary>A slot of the project's on the machine that is not wanted, as one is left once its
    /// project is placed elsewhere, inserted as the superuser.</summary>
    public static async Task<Guid> NotWanted(Routes routes, Guid user, Guid project, Guid machine)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<Guid>(new CommandDefinition(
            """
            INSERT INTO worker_slots (id, project_id, machine_id, user_id, kind, number, wanted)
            VALUES (uuidv7(), @project, @machine, @user, 'worker', 1, false)
            RETURNING id
            """,
            new { project, machine, user },
            cancellationToken: Ct));
    }

    /// <summary>What <c>sync</c> answered, after checking it did.</summary>
    public static async Task<JsonObject> Synced(Routes routes, string machineKey, params JsonObject[] containers)
    {
        var response = await Sync(routes, machineKey, containers);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return (await Machines.Json(response)).AsObject();
    }

    /// <summary>The ids of every slot stored, read as the superuser.</summary>
    public static async Task<List<Guid>> All(Routes routes)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<Guid>(new CommandDefinition("SELECT id FROM worker_slots ORDER BY id", cancellationToken: Ct))];
    }
}