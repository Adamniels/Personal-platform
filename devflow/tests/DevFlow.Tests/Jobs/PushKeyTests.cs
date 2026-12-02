using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;

using Microsoft.AspNetCore.Http;

using PlatformData.Testing;

namespace DevFlow.Tests.Jobs;

/// <summary>
/// The push key route, <c>jobs/{id}/push-key</c>, gives a run the key its record names: a
/// <see cref="WritePurpose.PushCi"/> key, which may change <c>.github/workflows/</c>, to a run
/// recorded <c>allowed</c> or, a conflict's, <c>base_only</c>, and a <see cref="WritePurpose.Push"/>
/// key to any other, by what the run recorded when it was handed out and never by the project's
/// setting as it is now. Against the fake and a real Postgres. See "Jobs" and "A fresh push key" in
/// devflow/README.md.
/// </summary>
public sealed class PushKeyTests
{
    private static CancellationToken Ct => Jobs.Ct;

    [Fact]
    public async Task AnAllowedRunGetsTheCiKey()
    {
        await using var jobs = await Jobs.Start();
        // The project's installation has granted the app Workflows to write, so GitHub would make
        // either key.
        Grant(jobs, FakeInstallation.Write);

        // Handed out with the setting off, so the run is recorded off.
        var job = await jobs.Job();
        var id = (Guid)job["job_id"]!;
        Assert.Equal("off", await Recorded(jobs, id));

        // The setting turned on since changes nothing for this run: its record is what counts.
        await Setting(jobs, true);
        Assert.Equal(WritePurpose.Push, await FreshPurpose(jobs, id));

        // A run recorded allowed gets the CI key, though the setting is off now.
        await Record(jobs, id, "allowed");
        await Setting(jobs, false);
        Assert.Equal(WritePurpose.PushCi, await FreshPurpose(jobs, id));

        // A run recorded not granted gets the plain key, whatever the setting.
        await Record(jobs, id, "not_granted");
        await Setting(jobs, true);
        Assert.Equal(WritePurpose.Push, await FreshPurpose(jobs, id));

        // A run recorded allowed whose installation no longer grants Workflows: GitHub makes no such
        // key, so none is given now, and never a plain one in its place.
        await Record(jobs, id, "allowed");
        Grant(jobs, FakeInstallation.Read);
        var refused = await jobs.Post(DevFlow.Protocol.WorkerApi.PushKeyPath(id), new JsonObject { ["worker_id"] = Jobs.FirstWorker });
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, refused.Response.StatusCode);
    }

    [Fact]
    public async Task AConflictWithoutTheGrantCarriesNotGranted()
    {
        // A conflict job reads the grant when it is handed out, whatever "Agents may change CI"
        // says, which stays off here: base_only with it, and the route gives that run the CI key, so
        // its merge may carry what the base changed in its workflows; not_granted without it, and a
        // plain key.
        foreach (var (workflows, recorded, purpose) in new[]
        {
            (FakeInstallation.Write, "base_only", WritePurpose.PushCi),
            (FakeInstallation.Read, "not_granted", WritePurpose.Push),
        })
        {
            await using var jobs = await Features.Ending.Feature();
            Grant(jobs, workflows);
            await Features.ConflictJobTests.Conflicting(jobs);

            var job = await jobs.Job();
            Assert.Equal("conflict", (string)job["kind"]!);
            Assert.Equal(recorded, (string)job["ci_changes"]!);
            var id = (Guid)job["job_id"]!;
            Assert.Equal(recorded, await Recorded(jobs, id));
            Assert.Equal(purpose, await FreshPurpose(jobs, id));
        }
    }

    /// <summary>The project's world as the harness staged it, its installation granting the app
    /// <paramref name="workflows"/>.</summary>
    private static void Grant(Jobs jobs, string workflows)
    {
        var world = jobs.Fake.World(Jobs.User);
        jobs.Fake.Replace(Jobs.User, world with { Installations = [.. world.Installations.Select(installation => installation with { Workflows = workflows })] });
    }

    /// <summary>The purpose of the fresh key the route gives the job's worker.</summary>
    private static async Task<WritePurpose> FreshPurpose(Jobs jobs, Guid id)
    {
        var fresh = await jobs.Post(DevFlow.Protocol.WorkerApi.PushKeyPath(id), new JsonObject { ["worker_id"] = Jobs.FirstWorker });
        Assert.Equal(StatusCodes.Status200OK, fresh.Response.StatusCode);
        var key = (string)(await Workers.Workers.Json(fresh))["push_key"]!;
        return jobs.Fake.Issued(Jobs.User, key)!.Value.Purpose;
    }

    private static async Task<string> Recorded(Jobs jobs, Guid id)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.ExecuteScalarAsync<string>(new CommandDefinition(
            "SELECT ci_changes FROM runs WHERE id = @id", new { id }, cancellationToken: Ct)) ?? "";
    }

    private static async Task Record(Jobs jobs, Guid id, string ciChanges)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        await admin.ExecuteAsync(new CommandDefinition(
            "UPDATE runs SET ci_changes = @ciChanges WHERE id = @id", new { id, ciChanges }, cancellationToken: Ct));
    }

    private static async Task Setting(Jobs jobs, bool on)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        await admin.ExecuteAsync(new CommandDefinition(
            "UPDATE project_settings SET agents_change_ci = @on WHERE project_id = @project", new { on, project = jobs.Project }, cancellationToken: Ct));
    }
}