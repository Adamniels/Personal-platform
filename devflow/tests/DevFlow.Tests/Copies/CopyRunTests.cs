using DevFlow.CodeHost;
using DevFlow.Copies;
using DevFlow.Jobs;
using DevFlow.Protocol;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Copies.CopyRuns;

// The tests below are named as the card that asked for them names them, #725, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
namespace DevFlow.Tests.Copies;

/// <summary>
/// A copy's run, as Dev flow hands it out and ends it: the worker of the copy's try slot alone,
/// built from the copy's commit, is handed one job of kind try, with a key that only fetches and no
/// Claude login, and the copy ends with its run. The worker's side is
/// <c>DevFlow.Worker.Tests.Copies.TryJobTests</c>. See "Trying a feature" in devflow/README.md.
/// </summary>
public sealed class CopyRunTests
{
    private const string Commit = "cccccccccccccccccccccccccccccccccccccccc";

    private const string Other = "dddddddddddddddddddddddddddddddddddddddd";

    [Fact]
    public async Task A_copy_is_given_no_key_that_writes()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var started = await Start(jobs, Commit);
        // Its machine took its slot's key: it is building.
        Assert.Equal(CopyStates.Building, (await Copy(jobs, started.Copy)).State);

        // The project's own worker is never handed the copy: it gets its card's job.
        var normal = await jobs.Job();
        Assert.NotEqual(Job.Try, (string)normal["kind"]!);

        // A worker of the try slot built from another commit gets nothing.
        await Hello(jobs, started.Key, Other);
        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, started.Key)).Response.StatusCode);

        // Built from the copy's commit, it is handed the copy's one run: the commit and its origin,
        // the commit's own start and url, the feature's branch, no card, no brief, no check, no
        // Claude login, and a key that only fetches.
        await Hello(jobs, started.Key, Commit);
        var asked = await Next(jobs, started.Key);
        Assert.Equal(StatusCodes.Status200OK, asked.Response.StatusCode);
        var job = (await Workers.Workers.Json(asked)).AsObject();
        Assert.Equal(Job.Try, (string)job["kind"]!);
        Assert.Equal(Commit, (string)job["to_try"]!["commit"]!);
        Assert.Equal(Origin, (string)job["to_try"]!["origin"]!);
        Assert.Equal("npm run dev", (string)job["start"]!);
        Assert.Equal("http://localhost:5173/app", (string)job["url"]!);
        Assert.Equal("feature-10", (string)job["branch"]!);
        Assert.Equal("main", (string)job["base"]!);
        Assert.Null(job["card"]);
        Assert.Null(job["credential"]);
        Assert.Equal("", (string)job["brief"]!);
        Assert.Equal("", (string)job["check"]!);
        Assert.Equal("", (string)job["model"]!);
        Assert.Equal(WritePurpose.Fetch, jobs.Fake.Issued(Jobs.Jobs.User, (string)job["push_key"]!)!.Value.Purpose);
        Assert.DoesNotContain(Jobs.Jobs.ClaudeToken, job.ToJsonString(), StringComparison.Ordinal);

        // Its run is of kind try, of no card, and the copy is starting.
        var run = await Run(jobs, started.Copy);
        Assert.NotNull(run);
        Assert.Equal(Job.Try, run.Kind);
        Assert.Null(run.Card);
        Assert.Equal(CopyStates.Starting, (await Copy(jobs, started.Copy)).State);

        // Nothing else, and never the copy again.
        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, started.Key)).Response.StatusCode);
    }

    [Fact]
    public async Task A_copy_without_an_origin_is_not_handed_out()
    {
        // Its address is the next card's: until its machine gives it an origin, nothing starts.
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var started = await Start(jobs, Commit, origin: null);
        await Hello(jobs, started.Key, Commit);

        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, started.Key)).Response.StatusCode);
        Assert.Null(await Run(jobs, started.Copy));
    }

    [Fact]
    public async Task A_commit_with_nothing_to_start_ends_the_copy_failed()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var started = await Start(jobs, Commit, start: "", url: "");
        await Hello(jobs, started.Key, Commit);

        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, started.Key)).Response.StatusCode);

        var copy = await Copy(jobs, started.Copy);
        Assert.Equal(CopyStates.Failed, copy.State);
        Assert.Contains("nothing to start", copy.Problem, StringComparison.Ordinal);
        Assert.False(await SlotWanted(jobs, started.Slot));
    }

    [Fact]
    public async Task A_copy_whose_worker_goes_quiet_is_lost_and_gives_its_place_back()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var started = await Start(jobs, Commit);
        await Hello(jobs, started.Key, Commit);
        Assert.Equal(StatusCodes.Status200OK, (await Next(jobs, started.Key)).Response.StatusCode);
        Assert.True(await SlotWanted(jobs, started.Slot));

        // Nothing heard from its worker past the silence a run is lost after.
        jobs.Routes.Time.Advance(RunStore.Silence + TimeSpan.FromMinutes(1));
        // As each read of the project sweeps them.
        await RunStore.SweepLost(jobs.Routes.Door, Jobs.Jobs.User, jobs.Project, jobs.Routes.Time.GetUtcNow(), Ct);

        // Its run is lost, the copy failed saying why, and its place is given back.
        var run = await Run(jobs, started.Copy);
        Assert.NotNull(run);
        Assert.True(run.Finished);
        Assert.Equal("lost", run.Result);
        var copy = await Copy(jobs, started.Copy);
        Assert.Equal(CopyStates.Failed, copy.State);
        Assert.Equal(CopyStore.WorkerLost, copy.Problem);
        Assert.False(await SlotWanted(jobs, started.Slot));

        // A copy is no work: its project does not wait for it, as it does after a card's run is lost.
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        Assert.Equal(0, await Dapper.SqlMapper.ExecuteScalarAsync<int>(admin, "SELECT count(*)::int FROM project_waits WHERE project_id = @project", new { project = jobs.Project }));
    }

    [Fact]
    public async Task A_copys_run_is_not_running_now()
    {
        // A copy is no work, so Running now leaves its run out; the copy shows itself.
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        var started = await Start(jobs, Commit);
        await Hello(jobs, started.Key, Commit);
        Assert.Equal(StatusCodes.Status200OK, (await Next(jobs, started.Key)).Response.StatusCode);

        var running = await RunningStore.For(jobs.Routes.Door, Jobs.Jobs.User, Jobs.Jobs.Image, jobs.Routes.Time.GetUtcNow(), Ct);
        Assert.DoesNotContain(running.Runs, each => each.Kind == Job.Try);
        Assert.Equal(0, await RunningStore.BusyWorkers(jobs.Routes.Door, Jobs.Jobs.User, Ct));
    }

    [Fact]
    public void An_origin_is_a_scheme_and_a_host()
    {
        Assert.True(CopyStore.IsOrigin("https://try.example.ts.net"));
        Assert.True(CopyStore.IsOrigin("http://100.64.0.7:8000"));
        foreach (var refused in new[] { "", "try.example.ts.net", "https://try.example.ts.net/", "https://try.example.ts.net/app", "https://a@b", "ftp://x", "https://x?y", "https://x#y" })
        {
            Assert.False(CopyStore.IsOrigin(refused), refused);
        }

        Assert.Equal("https://try.example.ts.net", CopyStore.Address("https://try.example.ts.net", "http://localhost:8000"));
        Assert.Equal("https://try.example.ts.net/app?x=1", CopyStore.Address("https://try.example.ts.net", "http://localhost:5173/app?x=1"));
    }
}
