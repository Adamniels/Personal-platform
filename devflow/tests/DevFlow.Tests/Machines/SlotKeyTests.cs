using System.Buffers.Text;
using System.Text.RegularExpressions;

using Dapper;

using DevFlow.Tests.Reading;
using DevFlow.Workers;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Machines;

/// <summary>
/// A slot's key: the machine program asks for one each time it starts a worker in a slot of its
/// machine, and is answered a new <c>dfw_</c> key, stored only as its SHA-256, which replaces the
/// slot's last at once. See "Workers" in devflow/README.md and the worker key's entry in "Security
/// decisions and accepted risks" in devflow/docs/devflow-architecture.md.
/// </summary>
public sealed partial class SlotKeyTests
{
    private static CancellationToken Ct => Machines.Ct;

    [GeneratedRegex("^dfw_[A-Za-z0-9_-]{43}$")]
    private static partial Regex KeyShape();

    [Fact]
    public async Task AKeyIsMadeForASlotAndReplacesItsLast()
    {
        await using var routes = await Routes.Start();
        var user = Machines.User;
        var project = await routes.Project(user);
        await WorkerStore.RecipeRead(routes.Door, user, project, Placements.Placements.Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, user);
        await Slots.Place(routes, user, project, mini, 2);
        var first = await Slots.Slot(routes, project, mini, 1);
        var second = await Slots.Slot(routes, project, mini, 2);

        var response = await Slots.MakeKey(routes, miniKey, first);

        // The key alone, never kept by a cache on the way.
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal("no-store", response.Response.Headers.CacheControl.ToString());
        var answer = (await Machines.Json(response)).AsObject();
        Assert.Equal(["key"], answer.Select(pair => pair.Key));
        var key = (string)answer["key"]!;
        Assert.Matches(KeyShape(), key);
        Assert.Equal(32, Base64Url.DecodeFromChars(key.AsSpan(4)).Length);

        // Stored as its hash, with its slot, the slot's project and its user.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            var columns = await admin.QueryAsync<string>(new CommandDefinition(
                "SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'worker_keys' ORDER BY column_name",
                cancellationToken: Ct));
            Assert.Equal(["created_at", "key_hash", "project_id", "slot_id", "user_id"], columns);
            var row = await admin.QuerySingleAsync<(Guid Slot, Guid Project, Guid User, byte[] Hash)>(new CommandDefinition(
                "SELECT slot_id, project_id, user_id, key_hash FROM worker_keys", cancellationToken: Ct));
            Assert.Equal((first, project, user), (row.Slot, row.Project, row.User));
            Assert.Equal(Machines.Hash(key), row.Hash);
        }

        Assert.Equal(StatusCodes.Status204NoContent, (await Workers.Workers.SayHello(routes, key, Guid.NewGuid())).Response.StatusCode);

        // Another slot's key, then a new one for the first slot: its last is refused at once, and
        // the other slot's keeps working.
        var other = await Slots.NewKey(routes, miniKey, second);
        var replaced = await Slots.NewKey(routes, miniKey, first);
        Assert.NotEqual(key, replaced);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await Workers.Workers.SayHello(routes, key, Guid.NewGuid())).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await Workers.Workers.SayHello(routes, replaced, Guid.NewGuid())).Response.StatusCode);
        Assert.Equal(StatusCodes.Status204NoContent, (await Workers.Workers.SayHello(routes, other, Guid.NewGuid())).Response.StatusCode);
    }

    [Fact]
    public async Task NoKeyForASlotNotWantedOrNotMine()
    {
        await using var routes = await Routes.Start();
        var user = Machines.User;
        var project = await routes.Project(user);
        await WorkerStore.RecipeRead(routes.Door, user, project, Placements.Placements.Recipe, Ct);
        var (mini, miniKey) = await Slots.Machine(routes, user, "mac-mini");
        var (box, _) = await Slots.Machine(routes, user, "build-box");
        await Slots.Place(routes, user, project, mini, 2);
        await Slots.Place(routes, user, project, box, 1);
        await Slots.Place(routes, user, project, mini, 1);
        var bobs = await routes.Project(Machines.Bob, repository: 9002, name: "bobs");
        await WorkerStore.RecipeRead(routes.Door, Machines.Bob, bobs, Placements.Placements.Recipe, Ct);
        var (bobsMachine, _) = await Slots.Machine(routes, Machines.Bob, "bobs-box");
        await Slots.Place(routes, Machines.Bob, bobs, bobsMachine, 1);

        // Its own slot, no longer wanted.
        var notWanted = await Slots.MakeKey(routes, miniKey, await Slots.Slot(routes, project, mini, 2));
        Assert.Equal(StatusCodes.Status409Conflict, notWanted.Response.StatusCode);

        // A slot of another machine of the user's, one of Bob's, and none at all: the same 404.
        foreach (var slot in new[] { await Slots.Slot(routes, project, box, 1), await Slots.Slot(routes, bobs, bobsMachine, 1), Guid.NewGuid() })
        {
            Assert.Equal(StatusCodes.Status404NotFound, (await Slots.MakeKey(routes, miniKey, slot)).Response.StatusCode);
        }

        // Nothing was made, and a worker's key cannot ask for one.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            Assert.Equal(0, await admin.QuerySingleAsync<long>(new CommandDefinition("SELECT count(*) FROM worker_keys", cancellationToken: Ct)));
        }

        var wanted = await Slots.Slot(routes, project, mini, 1);
        var key = await Slots.NewKey(routes, miniKey, wanted);
        var asWorker = await Workers.Workers.AsWorker(routes.App, Slots.KeyPath(wanted), "{}", null, Workers.Workers.Bearer(key));
        Assert.Equal(StatusCodes.Status401Unauthorized, asWorker.Response.StatusCode);
    }
}