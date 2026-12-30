using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Copies;
using DevFlow.Protocol;
using DevFlow.Tailscale;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using static DevFlow.Tests.Copies.CopyRuns;

using SlotSupport = DevFlow.Tests.Machines.Slots;
using WorkerSupport = DevFlow.Tests.Workers.Workers;

// The tests below are named as the card that asked for them names them, #726, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Copies;

/// <summary>
/// A copy's address, as Dev flow keeps and hands it: the owner's Tailscale key reaches only a
/// machine with a copy to start, through its try slot, and the address its node answers is stored as
/// the copy's origin, which its job waits for. The key itself is <see cref="TailscaleKeyTests"/>; the
/// machine's side is
/// <c>DevFlow.Machine.Tests.TailscaleNodeTests</c>. See "Trying a feature" in devflow/README.md.
/// </summary>
public sealed class CopyAddressTests
{
    private const string Commit = "cccccccccccccccccccccccccccccccccccccccc";

    private const string Secret = TailscaleKeyTests.Secret;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_key_reaches_only_a_machine_that_has_a_copy_to_start()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var routes = jobs.Routes;
        var started = await Start(jobs, Commit, origin: null);

        // Without a key given, the machine is told where to give one.
        var none = await AskKey(routes, jobs.MachineKey, started.Slot);
        Assert.Equal(StatusCodes.Status409Conflict, none.Response.StatusCode);
        Assert.Equal(TailscaleKeys.WhereToGive, (string)(await Json(none))["detail"]!);

        await TailscaleKeyTests.Give(routes, Jobs.Jobs.User);

        // The copy's machine, for its try slot: the key with what makes the node stay, and the url
        // it serves, kept by no cache.
        var given = await AskKey(routes, jobs.MachineKey, started.Slot);
        Assert.Equal(StatusCodes.Status200OK, given.Response.StatusCode);
        Assert.Equal("no-store", given.Response.Headers.CacheControl.ToString());
        var answer = await Json(given);
        Assert.Equal(Secret + "?ephemeral=false&preauthorized=true", (string)answer["key"]!);
        Assert.Equal("http://localhost:5173/app", (string)answer["url"]!);

        // The same machine's worker slot, which has no copy: nothing.
        var workerSlot = await WorkerSlot(routes, jobs.Project);
        Assert.Equal(StatusCodes.Status404NotFound, (await AskKey(routes, jobs.MachineKey, workerSlot)).Response.StatusCode);

        // Another machine of the owner's, asking for the copy's slot: nothing, and not the key.
        var (_, otherKey) = await Copying.Machine(routes, Jobs.Jobs.User, "other", 16);
        var other = await AskKey(routes, otherKey, started.Slot);
        Assert.Equal(StatusCodes.Status404NotFound, other.Response.StatusCode);
        Assert.DoesNotContain(Secret, await Harness.Body(other), StringComparison.Ordinal);

        // Once the copy is closed its slot has no copy to start.
        Assert.True(await routes.App.Services.GetRequiredService<CopyStore>().Close(Jobs.Jobs.User, Ct));
        Assert.Equal(StatusCodes.Status404NotFound, (await AskKey(routes, jobs.MachineKey, started.Slot)).Response.StatusCode);

        // And the user's own routes never answer it.
        var status = await routes.App.Get(TailscaleKeyEndpoints.Path, Contract.Token);
        Assert.DoesNotContain("tskey", await Harness.Body(status), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_copy_waits_for_its_address_before_it_starts()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var routes = jobs.Routes;
        var started = await Start(jobs, Commit, origin: null);
        await Hello(jobs, started.Key, Commit);

        // Its worker runs, but its node has no name yet: no job.
        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, started.Key)).Response.StatusCode);
        Assert.Null(await Run(jobs, started.Copy));

        // An address that is not https and a host ending in .ts.net is refused, and changes nothing.
        foreach (var wrong in new[] { "http://try.tail1234.ts.net", "https://platform.test", "https://try.tail1234.ts.net:8443", "https://try.tail1234.ts.net/app" })
        {
            var refused = await Report(routes, jobs.MachineKey, started.Slot, wrong);
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Response.StatusCode);
        }

        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, started.Key)).Response.StatusCode);

        // The machine reports the address its node answers: it is stored, and the job is handed out
        // with it as its origin.
        const string Address = "https://try-2.tail1234.ts.net";
        Assert.Equal(StatusCodes.Status200OK, (await Report(routes, jobs.MachineKey, started.Slot, Address)).Response.StatusCode);
        Assert.Equal(Address, await Origin(routes, started.Copy));
        var asked = await Next(jobs, started.Key);
        Assert.Equal(StatusCodes.Status200OK, asked.Response.StatusCode);
        var job = (await WorkerSupport.Json(asked)).AsObject();
        Assert.Equal(Job.Try, (string)job["kind"]!);
        Assert.Equal(Address, (string)job["to_try"]!["origin"]!);

        // Once kept, another address moves it no more.
        Assert.Equal(StatusCodes.Status200OK, (await Report(routes, jobs.MachineKey, started.Slot, "https://try-3.tail1234.ts.net")).Response.StatusCode);
        Assert.Equal(Address, await Origin(routes, started.Copy));
    }

    private static Task<HttpContext> AskKey(Routes routes, string machineKey, Guid slot) =>
        WorkerSupport.AsWorker(routes.App, MachineApi.SlotTailscalePath(slot), "{}", null, Machines.Machines.Bearer(machineKey));

    /// <summary>The machine's sync, its slot running and its node answering <paramref name="address"/>.</summary>
    private static Task<HttpContext> Report(Routes routes, string machineKey, Guid slot, string address) =>
        WorkerSupport.AsWorker(routes.App, SlotSupport.SyncPath, new JsonObject
        {
            ["listed"] = false,
            ["containers"] = new JsonArray(),
            ["slots"] = new JsonArray(new JsonObject { ["slot_id"] = slot, ["state"] = "running", ["problem"] = null, ["address"] = address }),
        }.ToJsonString(), null, Machines.Machines.Bearer(machineKey));

    private static async Task<string?> Origin(Routes routes, Guid copy)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<string?>(new CommandDefinition(
            "SELECT origin FROM copies WHERE id = @copy", new { copy }, cancellationToken: Ct));
    }

    private static async Task<Guid> WorkerSlot(Routes routes, Guid project)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<Guid>(new CommandDefinition(
            "SELECT id FROM worker_slots WHERE project_id = @project AND kind = 'worker' LIMIT 1", new { project }, cancellationToken: Ct));
    }

    private static async Task<JsonNode> Json(HttpContext response) => JsonNode.Parse(await Harness.Body(response))!;
}