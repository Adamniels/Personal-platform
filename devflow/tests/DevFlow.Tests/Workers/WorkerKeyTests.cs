using System.Buffers.Text;

using Dapper;

using DevFlow.Tests.GitHub;
using DevFlow.Tests.Link;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace DevFlow.Tests.Workers;

/// <summary>
/// A worker's key, its slot's: stored only as its SHA-256, given back by nothing, ended with its
/// slot's machine or its project, and never logged. How the machine program asks for one, and a
/// new one replacing the last, is <see cref="Machines.SlotKeyTests"/>. See "Workers" in
/// devflow/README.md and the worker key's entry in "Security decisions and accepted risks" in
/// devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class WorkerKeyTests
{
    private static CancellationToken Ct => Workers.Ct;

    [Fact]
    public async Task OnlyTheKeysHashIsStored()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Workers.User);
        var now = routes.Time.GetUtcNow();

        var (key, slot, _, _) = await Machines.Slots.WorkerKey(routes, Workers.User, project);

        // The table holds the hash, the slot, its project and user and when, and nothing else.
        await using var admin = await routes.Database.OpenAdmin(Ct);
        var row = await admin.QuerySingleAsync<(Guid Slot, Guid Project, Guid User, byte[] Hash, DateTime Made)>(new CommandDefinition(
            "SELECT slot_id, project_id, user_id, key_hash, created_at FROM worker_keys", cancellationToken: Ct));
        Assert.Equal((slot, project, Workers.User), (row.Slot, row.Project, row.User));
        Assert.Equal(Workers.Hash(key), row.Hash);
        Assert.Equal(now.UtcDateTime, row.Made, TimeSpan.FromMilliseconds(1));

        // Nothing anywhere in the database gives the key back, as text or as its bytes.
        var tables = await admin.QueryAsync<string>(new CommandDefinition(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'",
            cancellationToken: Ct));
        var hex = Convert.ToHexStringLower(Base64Url.DecodeFromChars(key.AsSpan(4)));
        foreach (var table in tables)
        {
            var found = await admin.QuerySingleAsync<long>(new CommandDefinition(
                $"SELECT count(*) FROM \"{table}\" t WHERE strpos(t::text, @text) > 0 OR strpos(t::text, @hex) > 0",
                new { text = key[4..], hex },
                cancellationToken: Ct));
            Assert.True(found == 0, $"{table} holds the key");
        }

        // The page's list never holds it.
        Assert.DoesNotContain(key[4..], (await Workers.List(routes, project)).ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherUsersWorkersAreNotListed()
    {
        await using var routes = await Routes.Start();
        var bobs = await routes.Project(Workers.Bob);
        await Workers.KeyOf(routes, Workers.Bob, bobs);

        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.Get(Workers.ListPath(bobs), Contract.Token)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.Get(Workers.ListPath(Guid.NewGuid()), Contract.Token)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await routes.App.Get(Workers.ListPath(bobs), null)).Response.StatusCode);
    }

    [Fact]
    public async Task DisconnectingTheProjectEndsItsKeysAndItsWorkers()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Workers.User);
        var key = await Workers.NewKey(routes, project);
        Assert.Equal(StatusCodes.Status204NoContent, (await Workers.SayHello(routes, key, Guid.NewGuid())).Response.StatusCode);

        var gone = await routes.App.Send("DELETE", $"/devflow/api/projects/{project}", Contract.Token, ("Origin", Linking.Origin));

        Assert.Equal(StatusCodes.Status204NoContent, gone.Response.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await Workers.SayHello(routes, key, Guid.NewGuid())).Response.StatusCode);
        await using var admin = await routes.Database.OpenAdmin(Ct);
        foreach (var table in new[] { "worker_keys", "worker_key_lookup", "workers", "worker_slots" })
        {
            Assert.Equal(0, await admin.QuerySingleAsync<long>(new CommandDefinition($"SELECT count(*) FROM {table}", cancellationToken: Ct)));
        }
    }

    [Fact]
    public async Task RemovingTheMachineEndsItsSlotsKeys()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Workers.User);
        var (key, _, _, machine) = await Machines.Slots.WorkerKey(routes, Workers.User, project);
        var other = await Workers.NewKey(routes, project);

        var removed = await Machines.Machines.Remove(routes, machine);

        Assert.Equal(StatusCodes.Status204NoContent, removed.Response.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await Workers.SayHello(routes, key, Guid.NewGuid())).Response.StatusCode);
        // A slot on another machine keeps its key.
        Assert.Equal(StatusCodes.Status204NoContent, (await Workers.SayHello(routes, other, Guid.NewGuid())).Response.StatusCode);
        await using var admin = await routes.Database.OpenAdmin(Ct);
        Assert.Equal([Workers.Hash(other)], await admin.QueryAsync<byte[]>(new CommandDefinition(
            "SELECT key_hash FROM worker_key_lookup", cancellationToken: Ct)));
    }

    [Fact]
    public async Task TheKeyIsNeverLogged()
    {
        var logs = new CapturingLogs();
        await using var routes = await Routes.Start(builder => builder.Logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        var project = await routes.Project(Workers.User);
        var worker = Guid.NewGuid();

        var (key, slot, machineKey, _) = await Machines.Slots.WorkerKey(routes, Workers.User, project);
        await Workers.SayHello(routes, key, worker);
        await Workers.AskForWork(routes, key, worker);
        // Refused ones too: a replaced key, and one a character off.
        var replaced = await Machines.Slots.NewKey(routes, machineKey, slot);
        await Workers.SayHello(routes, key, worker);
        await Workers.SayHello(routes, key[..^1] + (key[^1] == 'A' ? 'B' : 'A'), worker);

        Assert.NotEmpty(logs.Lines);
        foreach (var secret in new[] { key, replaced })
        {
            Assert.DoesNotContain(logs.Lines, line => line.Contains(secret[4..^1], StringComparison.Ordinal));
        }
    }
}