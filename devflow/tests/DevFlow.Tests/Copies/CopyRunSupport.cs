using System.Text;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Copies;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using MachineSupport = DevFlow.Tests.Machines.Machines;
using SlotSupport = DevFlow.Tests.Machines.Slots;
using WorkerSupport = DevFlow.Tests.Workers.Workers;

namespace DevFlow.Tests.Copies;

/// <summary>
/// What the tests of a copy's run share, on the jobs harness: a feature of its project whose branch
/// is at a commit, that commit's <c>.devflow/project.json</c> staged in the fake code host, the
/// harness's machine online with room, a copy asked for and given its origin, and the key its
/// machine takes for its try slot. See "Trying a feature" in devflow/README.md.
/// </summary>
internal static class CopyRuns
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The origin the tests give a copy, as its machine's address will.</summary>
    public const string Origin = "https://try.example.ts.net";

    /// <summary>The worker of the copy's try slot.</summary>
    public static readonly Guid TryWorker = Guid.Parse("0190a8f0-0000-7000-8000-00000000c0f1");

    /// <summary>A copy started as far as its worker: what its slot's worker needs to ask for its
    /// run, and the copy.</summary>
    public sealed record Started(Guid Copy, Guid Feature, Guid Slot, string Key, string Commit);

    /// <summary>
    /// Feature 10 of the harness's project, its branch <c>feature-10</c> watched at
    /// <paramref name="commit"/>, that commit's project.json with <paramref name="start"/> and
    /// <paramref name="url"/> staged beside what the world holds, the harness's machine said hello
    /// with 32 GiB, the copy asked for beside the workers, given <paramref name="origin"/> unless it
    /// is null, and a key for its try slot taken as its machine takes one, which moves it to
    /// building.
    /// </summary>
    public static async Task<Started> Start(Jobs.Jobs jobs, string commit, string start = "npm run dev", string url = "http://localhost:5173/app", string? origin = Origin, string? projectFile = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var routes = jobs.Routes;
        var feature = Guid.CreateVersion7();
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO features (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at,
                                      picked_title, picked_body_sha256, picked_body, branch, branch_base_commit)
                VALUES (@feature, @project, @user, 10, 'Feature 10', 'https://github.com/Adamniels/x/issues/10', 'building', 'none', now(), now(), now(),
                        'Feature 10', sha256(convert_to('body', 'UTF8')), 'body', 'feature-10', @base);
                INSERT INTO branch_watches (project_id, user_id, feature_id, branch, last_activity_id, last_commit, began_at, last_read_at, last_attempt_at)
                VALUES (@project, @user, @feature, 'feature-10', NULL, @commit, now(), now(), now());
                """,
                new { feature, project = jobs.Project, user = Jobs.Jobs.User, commit, @base = new string('1', 40) },
                cancellationToken: Ct));
        }

        Stage(jobs, commit, projectFile ?? Jobs.Jobs.ProjectFile(start: start, url: url));
        var hello = new JsonObject { ["name"] = "mac-mini", ["os"] = "linux", ["arch"] = "x64", ["program_version"] = "2026.11.28", ["docker"] = "running", ["docker_memory_bytes"] = 32L << 30 };
        Assert.Equal(StatusCodes.Status200OK, (await MachineSupport.SayHello(routes, hello.ToJsonString(), MachineSupport.Bearer(jobs.MachineKey))).Response.StatusCode);

        var store = routes.App.Services.GetRequiredService<CopyStore>();
        var asked = Assert.IsType<CopyAsked.Asked>(await store.Ask(Jobs.Jobs.User, jobs.Project, feature, commit, Ct, url));
        if (origin is not null)
        {
            Assert.True(await store.Origin(Jobs.Jobs.User, asked.Copy.Id, origin, Ct));
        }

        // The harness wants its worker's slot directly, its project having no recipe read, so the
        // slots brought up to date leave it not wanted; it is wanted again as the harness made it.
        Guid slot;
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE worker_slots SET wanted = true WHERE project_id = @project AND kind = 'worker'", new { project = jobs.Project }, cancellationToken: Ct));
            slot = await admin.QuerySingleAsync<Guid>(new CommandDefinition(
                "SELECT id FROM worker_slots WHERE project_id = @project AND kind = 'try' AND wanted", new { project = jobs.Project }, cancellationToken: Ct));
        }

        var key = await SlotSupport.NewKey(routes, jobs.MachineKey, slot);
        return new Started(asked.Copy.Id, feature, slot, key, commit);
    }

    /// <summary><paramref name="file"/> as the commit's <c>.devflow/project.json</c>, beside what the
    /// world holds.</summary>
    public static void Stage(Jobs.Jobs jobs, string commit, string file)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var world = jobs.Fake.World(Jobs.Jobs.User);
        var installation = Assert.Single(world.Installations);
        var repository = Assert.Single(installation.Repositories);
        jobs.Fake.Replace(Jobs.Jobs.User, world with
        {
            Installations =
            [
                installation with
                {
                    Repositories =
                    [
                        repository with
                        {
                            Files =
                            [
                                .. repository.Files.Where(staged => staged.Branch != commit),
                                new FakeFile(".devflow/project.json", commit, Encoding.UTF8.GetBytes(file)),
                            ],
                        },
                    ],
                },
            ],
        });
    }

    /// <summary>The try slot's worker says hello, built from <paramref name="commit"/>.</summary>
    public static async Task Hello(Jobs.Jobs jobs, string key, string commit, Guid? worker = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        var hello = new JsonObject { ["worker_id"] = worker ?? TryWorker, ["name"] = "devflow-personal-platform-try", ["recipe_version"] = commit, ["base_image"] = Jobs.Jobs.Image };
        var response = await WorkerSupport.AsWorker(jobs.Routes.App, WorkerSupport.HelloPath, hello.ToJsonString(), null, WorkerSupport.Bearer(key));
        Assert.Equal(StatusCodes.Status204NoContent, response.Response.StatusCode);
    }

    /// <summary>The try slot's worker asks for work.</summary>
    public static Task<HttpContext> Next(Jobs.Jobs jobs, string key, Guid? worker = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        return WorkerSupport.AsWorker(jobs.Routes.App, WorkerSupport.NextPath, WorkerSupport.Next(worker ?? TryWorker), null, WorkerSupport.Bearer(key));
    }

    /// <summary>The copy as the superuser reads it: its state, problem, address and origin.</summary>
    public static async Task<CopyRow> Copy(Jobs.Jobs jobs, Guid copy)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<CopyRow>(new CommandDefinition(
            "SELECT state AS State, problem AS Problem, address AS Address, ended_at IS NOT NULL AS Ended FROM copies WHERE id = @copy",
            new { copy },
            cancellationToken: Ct));
    }

    /// <summary>The copy's run as the superuser reads it, or null when it has none.</summary>
    public static async Task<RunRow?> Run(Jobs.Jobs jobs, Guid copy)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleOrDefaultAsync<RunRow>(new CommandDefinition(
            """
            SELECT id AS Id, kind AS Kind, result AS Result, reason AS Reason, finished_at IS NOT NULL AS Finished,
                   stop_requested_at IS NOT NULL AS StopAsked, card_number AS Card, cost_usd AS Cost
            FROM runs WHERE copy_id = @copy
            """,
            new { copy },
            cancellationToken: Ct));
    }

    /// <summary>Whether the try slot is wanted, as the superuser reads it.</summary>
    public static async Task<bool> SlotWanted(Jobs.Jobs jobs, Guid slot)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleOrDefaultAsync<bool>(new CommandDefinition(
            "SELECT wanted FROM worker_slots WHERE id = @slot", new { slot }, cancellationToken: Ct));
    }

    internal sealed record CopyRow(string State, string? Problem, string? Address, bool Ended);

    internal sealed record RunRow(Guid Id, string Kind, string? Result, string? Reason, bool Finished, bool StopAsked, int? Card, decimal? Cost);
}