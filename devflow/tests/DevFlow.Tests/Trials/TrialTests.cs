using System.Text;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Protocol;
using DevFlow.Recipes;
using DevFlow.Tests.Machines;
using DevFlow.Tests.Reading;
using DevFlow.Trials;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Trials;

using Jobs = DevFlow.Tests.Jobs.Jobs;
using Workers = DevFlow.Tests.Workers.Workers;

/// <summary>
/// Trying a recipe: a trial of a commit is one wanted slot of kind <c>trial</c> on its project's
/// setup machine, whose worker is built from that commit's <c>.devflow/</c>, is handed that
/// commit's check and nothing else, and whose result is stored against the commit. See "Trying a
/// recipe" in devflow/README.md.
/// </summary>
public sealed class TrialTests
{
    /// <summary>The commit tried, which the default branch does not hold.</summary>
    private const string Commit = "1234567890abcdef1234567890abcdef12345678";

    /// <summary>Another commit, tried after it.</summary>
    private const string Other = "abcdefabcdefabcdefabcdefabcdefabcdefabcd";

    /// <summary>A commit no trial is asked for, which a worker can still report as its version.</summary>
    private const string Third = "fedcba9876543210fedcba9876543210fedcba98";

    /// <summary>The check the tried commit's own project.json runs, not the default branch's.</summary>
    private const string TrialCheck = "make check-with-the-new-recipe";

    private const string MainRecipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN echo main\n";

    private const string TrialRecipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get install -y python3\n";

    private static readonly Guid TrialWorker = Guid.Parse("0190a8f0-0000-7000-8000-00000000f7a1");

    private static readonly Guid NextTrialWorker = Guid.Parse("0190a8f0-0000-7000-8000-00000000f7a2");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Guid User => Routes.User;

    [Fact]
    public async Task ARecipeIsServedByCommit()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(User);
        var key = await Workers.NewKey(routes, project);
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, User,
            (".devflow/Dockerfile", "main", Encoding.UTF8.GetBytes(MainRecipe)),
            (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(TrialRecipe)));

        // The recipe of the commit named, read as the app at that commit, not the default branch's.
        var response = await GetRecipe(routes, key, Commit);

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal("text/plain; charset=utf-8", response.Response.ContentType);
        Assert.Equal(TrialRecipe, await Harness.Body(response));
        Assert.Equal(Commit, (string?)response.Response.Headers[RecipeEndpoints.VersionHeader]);
        Assert.Equal("no-store", (string?)response.Response.Headers.CacheControl);
        Assert.Equal("nosniff", (string?)response.Response.Headers.XContentTypeOptions);
        Assert.Contains(routes.Host.Calls, call => call.Operation == "File" && call.User == User && call.Argument == $".devflow/Dockerfile {Commit}");
        Assert.DoesNotContain(routes.Host.Calls, call => call.Operation == "FolderFile");
        // A commit's recipe is no version of the project's: nothing is recorded.
        Assert.Null(await RecipeVersion(routes, project));

        // A commit the project does not have is not found.
        var missing = await GetRecipe(routes, key, Other);
        Assert.Equal(StatusCodes.Status404NotFound, missing.Response.StatusCode);
        Assert.False(missing.Response.Headers.ContainsKey(RecipeEndpoints.VersionHeader));

        // Only a full commit id is a commit: a branch's name, a short id or capitals are refused.
        foreach (var named in new[] { "main", Commit[..12], Commit.ToUpperInvariant(), Commit + "0" })
        {
            var refused = await GetRecipe(routes, key, named);
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Response.StatusCode);
            Assert.NotNull((await Workers.Json(refused))["errors"]!["commit"]);
        }

        // The commit's recipe is held to the same rules.
        DevFlow.Tests.Workers.RecipeTests.Stage(routes, User, (".devflow/Dockerfile", Commit, "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nCOPY . /work\n"u8.ToArray()));
        var copying = await GetRecipe(routes, key, Commit);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, copying.Response.StatusCode);
        Assert.Equal(3, (int)(await Workers.Json(copying))["line"]!);

        // Without a key nothing is read.
        Assert.Equal(StatusCodes.Status401Unauthorized, (await GetRecipe(routes, null, Commit)).Response.StatusCode);
    }

    [Fact]
    public async Task ATrialIsADesiredWorker()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(User, repository: 9001, name: "Fodr");
        var (mini, miniKey) = await Slots.Machine(routes, User, "mac-mini");
        var (studio, studioKey) = await Slots.Machine(routes, User, "studio");
        // The mini is placed first, so it is the project's setup machine.
        await Slots.Place(routes, User, project, mini, 1);
        routes.Time.Advance(TimeSpan.FromMinutes(1));
        await Slots.Place(routes, User, project, studio, 2);
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE project_settings SET worker_memory_gb = 3 WHERE project_id = @project", new { project }, cancellationToken: Ct));
        }

        var trials = routes.App.Services.GetRequiredService<TrialStore>();
        var first = await trials.Ask(User, project, Commit, Ct);

        // One wanted slot of kind trial, number 1, on the setup machine, and none elsewhere.
        Assert.NotNull(first);
        var trialSlots = (await SlotRows(routes, project)).Where(slot => slot.Kind == "trial").ToList();
        var slot = Assert.Single(trialSlots);
        Assert.Equal((mini, 1, true), (slot.MachineId, slot.Number, slot.Wanted));

        // The machine's sync answers it with the commit and the trial, and the project's memory.
        var answered = Assert.Single(await SyncSlots(routes, miniKey), each => (string)each["kind"]! == "trial");
        Assert.Equal(slot.Id, (Guid)answered["id"]!);
        Assert.Equal(project, (Guid)answered["project_id"]!);
        Assert.Equal("fodr", (string)answered["project_name"]!);
        Assert.Equal(1, (int)answered["number"]!);
        Assert.True((bool)answered["wanted"]!);
        Assert.Equal(3, (int)answered["memory_gb"]!);
        Assert.Equal(Commit, (string)answered["recipe_version"]!);
        Assert.Equal(first, (Guid)answered["trial"]!);
        Assert.False((bool)answered["busy"]!);
        Assert.DoesNotContain(await SyncSlots(routes, studioKey), each => (string)each["kind"]! == "trial");
        Assert.Equal("wanted", (await Trial(routes, first!.Value)).State);

        // A second trial waits for the first: the one slot is still the first's.
        var second = await trials.Ask(User, project, Other, Ct);
        Assert.NotNull(second);
        answered = Assert.Single(await SyncSlots(routes, miniKey), each => (string)each["kind"]! == "trial");
        Assert.Equal(Commit, (string)answered["recipe_version"]!);
        Assert.Equal(first, (Guid)answered["trial"]!);

        // The machine taking the slot's key to start its worker begins its building; the second
        // still waits.
        await Slots.NewKey(routes, miniKey, slot.Id);
        var building = await Trial(routes, first.Value);
        Assert.Equal("building", building.State);
        Assert.NotNull(building.StartedAt);
        Assert.Equal("wanted", (await Trial(routes, second!.Value)).State);

        // A project the user does not have is asked nothing.
        Assert.Null(await trials.Ask(User, Guid.CreateVersion7(), Commit, Ct));
        Assert.Null(await trials.Ask(Routes.Bob, project, Commit, Ct));
    }

    [Fact]
    public async Task ATrialWorkerTakesOnlyItsCheck()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(1), Jobs.Card(2)]);
        StageCommit(jobs, Commit);
        StageCommit(jobs, Other);
        var trial = await Ask(jobs, Commit);
        var key = await TrialKey(jobs);

        // The project's own worker is never handed the trial's check: it gets its card's job.
        var normal = await jobs.Job();
        Assert.NotEqual(Job.RecipeCheck, (string)normal["kind"]!);
        Assert.Equal(1, (int)normal["card"]!["number"]!);

        // The trial's worker, built from the commit, is handed its one check: a clean clone of the
        // commit, that commit's own check, no start or address, no agent, and a key that only
        // fetches.
        await TrialHello(jobs, key, TrialWorker, Commit);
        var asked = await Next(jobs, key, TrialWorker);
        Assert.Equal(StatusCodes.Status200OK, asked.Response.StatusCode);
        var job = (await Workers.Json(asked)).AsObject();
        Assert.Equal(Job.RecipeCheck, (string)job["kind"]!);
        Assert.Null(job["card"]);
        Assert.Equal("main", (string)job["branch"]!);
        Assert.Equal("main", (string)job["base"]!);
        Assert.Equal(Commit, (string)job["to_check"]!["commit"]!);
        Assert.Equal(Commit, (string)job["to_check"]!["version"]!);
        Assert.Equal(TrialCheck, (string)job["check"]!);
        Assert.Equal("", (string)job["start"]!);
        Assert.Equal("", (string)job["url"]!);
        Assert.Equal(30, (int)job["limits"]!["minutes"]!);
        Assert.Equal(30, (int)job["limits"]!["check_minutes"]!);
        Assert.Equal("", (string)job["brief"]!);
        Assert.Null(job["credential"]);
        Assert.Equal(WritePurpose.Fetch, jobs.Fake.Issued(Jobs.User, (string)job["push_key"]!)!.Value.Purpose);
        var checking = await Trial(jobs.Routes, trial);
        Assert.Equal("checking", checking.State);
        Assert.Equal("devflow-fodr-trial", checking.Worker);

        // Nothing else: not its check again, and not card 2, which waits.
        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, key, TrialWorker)).Response.StatusCode);
        Assert.Equal("queued", (await jobs.Card(2)).State);
        // Nor the project's own worker, asking again, the trial's check.
        var again = await jobs.Next();
        Assert.True(again.Response.StatusCode == StatusCodes.Status204NoContent
            || (string)(await Workers.Json(again))["kind"]! != Job.RecipeCheck);
        var kinds = (await jobs.Runs()).Select(run => run.Kind).ToList();
        Assert.Single(kinds, kind => kind == TrialStore.RunKind);

        // A trial's worker built from another commit gets nothing, not even a waiting trial's check.
        await Ask(jobs, Other);
        await TrialHello(jobs, key, NextTrialWorker, Other);
        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, key, NextTrialWorker)).Response.StatusCode);
    }

    [Fact]
    public async Task ATrialsResultIsRecorded()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(1)]);
        StageCommit(jobs, Commit);
        StageCommit(jobs, Other);
        var failing = await Ask(jobs, Commit);
        var passing = await Ask(jobs, Other);
        var key = await TrialKey(jobs);
        await TrialHello(jobs, key, TrialWorker, Commit);
        var job = (await Workers.Json(await Next(jobs, key, TrialWorker))).AsObject();
        // Its check takes a minute and a second, on the frozen clock.
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(61));

        // Its check fails: the exit code, the last 200 lines, the worker and when it started and
        // ended, so its duration, are stored against the commit.
        var lines = string.Join('\n', Enumerable.Range(1, 250).Select(n => $"line {n}"));
        var sent = await Result(jobs, key, TrialWorker, (Guid)job["job_id"]!, Checked(TrialWorker, 1, lines));
        Assert.Equal(StatusCodes.Status204NoContent, sent.Response.StatusCode);

        var failed = await Trial(jobs.Routes, failing);
        Assert.Equal(Commit, failed.Commit);
        Assert.Equal("failed", failed.State);
        Assert.Equal(1, failed.ExitCode);
        Assert.Equal(string.Join('\n', Enumerable.Range(51, 200).Select(n => $"line {n}")), failed.Output);
        Assert.Equal("devflow-fodr-trial", failed.Worker);
        Assert.NotNull(failed.StartedAt);
        Assert.Equal(TimeSpan.FromSeconds(61), failed.EndedAt - failed.StartedAt);
        var run = Assert.Single(await jobs.Runs(), each => each.Kind == TrialStore.RunKind);
        Assert.Equal("check_failed", run.Result);

        // Ended, its slot is the next trial's, now that one waits; the old worker gets nothing.
        var slot = Assert.Single(await SyncSlots(jobs.Routes, jobs.MachineKey), each => (string)each["kind"]! == "trial");
        Assert.True((bool)slot["wanted"]!);
        Assert.Equal(Other, (string)slot["recipe_version"]!);
        Assert.Equal(passing, (Guid)slot["trial"]!);
        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, key, TrialWorker)).Response.StatusCode);

        // The next one's worker passes it.
        var nextKey = await TrialKey(jobs);
        await TrialHello(jobs, nextKey, NextTrialWorker, Other);
        var nextJob = (await Workers.Json(await Next(jobs, nextKey, NextTrialWorker))).AsObject();
        Assert.Equal(StatusCodes.Status204NoContent, (await Result(jobs, nextKey, NextTrialWorker, (Guid)nextJob["job_id"]!, Checked(NextTrialWorker, 0, "Tests: 12 passed"))).Response.StatusCode);
        var passed = await Trial(jobs.Routes, passing);
        Assert.Equal(("passed", 0, "Tests: 12 passed"), (passed.State, passed.ExitCode, passed.Output));

        // With no trial left, the slot is not wanted, and gone once its machine reports no container.
        Assert.False(Assert.Single(await SlotRows(jobs.Routes, jobs.Project), each => each.Kind == "trial").Wanted);
        Assert.DoesNotContain(await SyncSlots(jobs.Routes, jobs.MachineKey), each => (string)each["kind"]! == "trial");

        // A check that could not run is no verdict on the recipe: the trial is lost, saying why.
        StageCommit(jobs, Commit);
        var outside = await Ask(jobs, Commit);
        var thirdKey = await TrialKey(jobs);
        await TrialHello(jobs, thirdKey, TrialWorker, Commit);
        var thirdJob = (await Workers.Json(await Next(jobs, thirdKey, TrialWorker))).AsObject();
        var failure = new JsonObject
        {
            ["worker_id"] = TrialWorker,
            ["outcome"] = "failed",
            ["report"] = null,
            ["failure"] = new JsonObject { ["reason"] = "The commit could not be fetched", ["in_card"] = false },
            ["check"] = null,
            ["branch"] = "main",
            ["head_commit"] = null,
            ["auth_method"] = null,
            ["usage"] = new JsonObject(),
            ["duration_ms"] = 1000,
            ["stderr"] = "",
        };
        Assert.Equal(StatusCodes.Status204NoContent, (await Result(jobs, thirdKey, TrialWorker, (Guid)thirdJob["job_id"]!, failure)).Response.StatusCode);
        var lost = await Trial(jobs.Routes, outside);
        Assert.Equal(("lost", (int?)null, "The commit could not be fetched"), (lost.State, lost.ExitCode, lost.Output));
        Assert.NotNull(lost.EndedAt);

        // An image that failed to build ends its trial failed, with the build's lines, as its
        // machine reports it; another machine's report, or a second, changes nothing.
        var unbuilt = await Ask(jobs, Other);
        await TrialKey(jobs);
        var (_, otherMachineKey) = await Slots.Machine(jobs.Routes, Jobs.User, "elsewhere");
        Assert.Equal(StatusCodes.Status404NotFound, (await BuildFailed(jobs.Routes, otherMachineKey, unbuilt, "nope")).Response.StatusCode);
        Assert.Equal("building", (await Trial(jobs.Routes, unbuilt)).State);
        // Nor does a report for a trial still waiting behind the slot's: it was never built.
        var behind = await Ask(jobs, Commit);
        Assert.Equal(StatusCodes.Status404NotFound, (await BuildFailed(jobs.Routes, jobs.MachineKey, behind, "nope")).Response.StatusCode);
        Assert.Equal(("wanted", (string?)null), ((await Trial(jobs.Routes, behind)).State, (await Trial(jobs.Routes, behind)).Output));
        var reported = await BuildFailed(jobs.Routes, jobs.MachineKey, unbuilt, "#5 [2/2] RUN apt-get install -y python3\nE: Unable to locate package python3");
        Assert.Equal(StatusCodes.Status204NoContent, reported.Response.StatusCode);
        var notBuilt = await Trial(jobs.Routes, unbuilt);
        Assert.Equal(("failed", (int?)null), (notBuilt.State, notBuilt.ExitCode));
        Assert.Equal("#5 [2/2] RUN apt-get install -y python3\nE: Unable to locate package python3", notBuilt.Output);
        Assert.Null(notBuilt.Worker);
        Assert.NotNull(notBuilt.EndedAt);
        Assert.Equal(StatusCodes.Status204NoContent, (await BuildFailed(jobs.Routes, jobs.MachineKey, unbuilt, "again")).Response.StatusCode);
        Assert.Equal("#5 [2/2] RUN apt-get install -y python3\nE: Unable to locate package python3", (await Trial(jobs.Routes, unbuilt)).Output);
    }

    [Fact]
    public async Task ATrialNeverHandedOutEndsLost()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(1)]);
        StageCommit(jobs, Commit);
        StageCommit(jobs, Other);
        var stuck = await Ask(jobs, Commit);
        var waiting = await Ask(jobs, Other);

        // A trial its machine has not begun waits, however long: its machine may be off, as every
        // worker of it is.
        jobs.Routes.Time.Advance(TrialStore.BuildingLimit + TimeSpan.FromMinutes(1));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        Assert.Equal("wanted", (await Trial(jobs.Routes, stuck)).State);

        // Its machine begins it, but the recipe makes its worker report another version, so the
        // worker is never handed the trial's check.
        var key = await TrialKey(jobs);
        await TrialHello(jobs, key, TrialWorker, Third);
        Assert.Equal(StatusCodes.Status204NoContent, (await Next(jobs, key, TrialWorker)).Response.StatusCode);

        // Up to the limit it is still building.
        jobs.Routes.Time.Advance(TrialStore.BuildingLimit - TimeSpan.FromSeconds(1));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        Assert.Equal("building", (await Trial(jobs.Routes, stuck)).State);

        // At the limit the project's read ends it lost, saying why, and its slot moves on to the
        // trial that waited.
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        var lost = await Trial(jobs.Routes, stuck);
        Assert.Equal(("lost", (int?)null, TrialStore.NeverTaken, (string?)null), (lost.State, lost.ExitCode, lost.Output, lost.Worker));
        Assert.Equal(TrialStore.BuildingLimit, lost.EndedAt - lost.StartedAt);
        var slot = Assert.Single(await SyncSlots(jobs.Routes, jobs.MachineKey), each => (string)each["kind"]! == "trial");
        Assert.Equal(Other, (string)slot["recipe_version"]!);
        Assert.Equal(waiting, (Guid)slot["trial"]!);
        Assert.Equal("wanted", (await Trial(jobs.Routes, waiting)).State);
        Assert.Empty(await jobs.Runs());
    }

    /// <summary>The recipe at <paramref name="commit"/>, as the machine program fetches it for a
    /// trial's worker with the slot's key.</summary>
    private static Task<HttpContext> GetRecipe(Routes routes, string? key, string commit) =>
        routes.App.Server.SendAsync(context =>
        {
            context.Request.Method = "GET";
            context.Request.Path = RecipeEndpoints.Path;
            context.Request.QueryString = new QueryString($"?commit={Uri.EscapeDataString(commit)}");
            if (key is not null)
            {
                context.Request.Headers.Authorization = Workers.Bearer(key);
            }
        }, Ct);

    /// <summary>Both files of <c>.devflow/</c> at <paramref name="commit"/>, with
    /// <see cref="TrialCheck"/> and a start and address, beside what the world holds.</summary>
    private static void StageCommit(Jobs jobs, string commit)
    {
        var world = jobs.Fake.World(Jobs.User);
        var installation = Assert.Single(world.Installations);
        var repository = Assert.Single(installation.Repositories);
        var project = new JsonObject { ["version"] = 1, ["check"] = TrialCheck, ["start"] = "npm run dev", ["url"] = "http://localhost:5173" }.ToJsonString();
        jobs.Fake.Replace(Jobs.User, world with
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
                                .. repository.Files.Where(file => file.Branch != commit),
                                new FakeFile(".devflow/Dockerfile", commit, Encoding.UTF8.GetBytes(TrialRecipe)),
                                new FakeFile(".devflow/project.json", commit, Encoding.UTF8.GetBytes(project)),
                            ],
                        },
                    ],
                },
            ],
        });
    }

    private static async Task<Guid> Ask(Jobs jobs, string commit)
    {
        var trial = await jobs.Routes.App.Services.GetRequiredService<TrialStore>().Ask(Jobs.User, jobs.Project, commit, Ct)
            ?? throw new InvalidOperationException("the trial was not asked");

        // The harness wants its worker's slot directly, its project having no recipe read, so the
        // slots brought up to date leave it not wanted; it is wanted again as the harness made it.
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        await admin.ExecuteAsync(new CommandDefinition(
            "UPDATE worker_slots SET wanted = true WHERE project_id = @project AND kind = 'worker'", new { project = jobs.Project }, cancellationToken: Ct));
        return trial;
    }

    /// <summary>A key for the project's trial slot, as its machine takes one to start the trial's
    /// worker.</summary>
    private static async Task<string> TrialKey(Jobs jobs)
    {
        Guid slot;
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            slot = await admin.QuerySingleAsync<Guid>(new CommandDefinition(
                "SELECT id FROM worker_slots WHERE project_id = @project AND kind = 'trial'", new { project = jobs.Project }, cancellationToken: Ct));
        }

        return await Slots.NewKey(jobs.Routes, jobs.MachineKey, slot);
    }

    private static async Task TrialHello(Jobs jobs, string key, Guid worker, string commit)
    {
        var hello = new JsonObject { ["worker_id"] = worker, ["name"] = "devflow-fodr-trial", ["recipe_version"] = commit, ["base_image"] = Jobs.Image };
        var response = await Workers.AsWorker(jobs.Routes.App, Workers.HelloPath, hello.ToJsonString(), null, Workers.Bearer(key));
        Assert.Equal(StatusCodes.Status204NoContent, response.Response.StatusCode);
    }

    private static Task<HttpContext> Next(Jobs jobs, string key, Guid worker) =>
        Workers.AsWorker(jobs.Routes.App, Workers.NextPath, Workers.Next(worker), null, Workers.Bearer(key));

    private static Task<HttpContext> Result(Jobs jobs, string key, Guid worker, Guid job, JsonObject result) =>
        Workers.AsWorker(jobs.Routes.App, WorkerApi.ResultPath(job), result.ToJsonString(), null, Workers.Bearer(key));

    private static Task<HttpContext> BuildFailed(Routes routes, string machineKey, Guid trial, string output) =>
        Workers.AsWorker(routes.App, MachineApi.TrialBuildFailedPath(trial), new JsonObject { ["output"] = output }.ToJsonString(), null, Machines.Machines.Bearer(machineKey));

    /// <summary>A check's result as a trial's worker sends one: it ran with <paramref name="exit"/>
    /// and <paramref name="output"/>, and took no pictures, having no start.</summary>
    private static JsonObject Checked(Guid worker, int exit, string output) => new()
    {
        ["worker_id"] = worker,
        ["outcome"] = "succeeded",
        ["report"] = null,
        ["failure"] = null,
        ["check"] = new JsonObject { ["exit_code"] = exit, ["output"] = output },
        ["branch"] = "main",
        ["head_commit"] = null,
        ["auth_method"] = null,
        ["usage"] = new JsonObject(),
        ["duration_ms"] = 61000,
        ["stderr"] = "",
        ["screenshots"] = new JsonObject { ["names"] = new JsonArray(), ["note"] = PageShots.NoPages },
        ["pictures"] = null,
    };

    private static async Task<List<JsonObject>> SyncSlots(Routes routes, string machineKey)
    {
        var response = await Slots.Sync(routes, machineKey);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return [.. (await Workers.Json(response))["slots"]!.AsArray().Select(slot => slot!.AsObject())];
    }

    private static async Task<string?> RecipeVersion(Routes routes, Guid project)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<string?>(new CommandDefinition(
            "SELECT recipe_version FROM projects WHERE id = @project", new { project }, cancellationToken: Ct));
    }

    private static async Task<List<SlotRow>> SlotRows(Routes routes, Guid project)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<SlotRow>(new CommandDefinition(
            "SELECT id AS Id, machine_id AS MachineId, kind AS Kind, number AS Number, wanted AS Wanted FROM worker_slots WHERE project_id = @project",
            new { project },
            cancellationToken: Ct))];
    }

    private static async Task<TrialRow> Trial(Routes routes, Guid trial)
    {
        await using var admin = await routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<TrialRow>(new CommandDefinition(
            """
            SELECT commit AS Commit, state AS State, exit_code AS ExitCode, output AS Output, worker AS Worker,
                   started_at AS StartedAt, ended_at AS EndedAt
            FROM recipe_trials WHERE id = @trial
            """,
            new { trial },
            cancellationToken: Ct));
    }

    private sealed record SlotRow(Guid Id, Guid MachineId, string Kind, int Number, bool Wanted);

    private sealed class TrialRow
    {
        public string Commit { get; init; } = "";

        public string State { get; init; } = "";

        public int? ExitCode { get; init; }

        public string? Output { get; init; }

        public string? Worker { get; init; }

        public DateTime? StartedAt { get; init; }

        public DateTime? EndedAt { get; init; }
    }
}