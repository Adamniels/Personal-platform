using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Protocol;
using DevFlow.Settings;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

using PlatformData;
using PlatformData.Testing;

namespace DevFlow.Tests.Setup;

using Jobs = DevFlow.Tests.Jobs.Jobs;

/// <summary>
/// The settings step: the preset and paths a setup run proposed wait on the project's setup step
/// "Settings" until the owner accepts them or saves the settings panel, and the project hands out
/// no reading or build until he has; a project with no setup run saves the panel once, existing
/// projects among them. See "Setting up a project" in devflow/README.md.
/// </summary>
public sealed class SetupSettingsTests
{
    /// <summary>The last migration before the settings step.</summary>
    private const int Before = 43;

    private static CancellationToken Ct => Jobs.Ct;

    private static string SettingsPath(Jobs jobs) => $"/devflow/api/projects/{jobs.Project}/settings";

    private static async Task<JsonObject> Settings(Jobs jobs)
    {
        var answer = await jobs.Routes.App.Get(SettingsPath(jobs), Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, answer.Response.StatusCode);
        return JsonNode.Parse(await Harness.Body(answer))!.AsObject();
    }

    /// <summary>Saves <paramref name="settings"/> through the settings route, as the panel does,
    /// the trusted accounts as plain logins.</summary>
    private static async Task<JsonObject> Save(Jobs jobs, JsonObject settings)
    {
        settings["trusted_logins"] = new JsonArray([.. settings["trusted_logins"]!.AsArray().Select(entry => (JsonNode?)(string)entry!["login"]!)]);
        var saved = await jobs.Routes.App.SendJson("PUT", SettingsPath(jobs), Contract.Token, settings.ToJsonString());
        Assert.Equal(StatusCodes.Status200OK, saved.Response.StatusCode);
        return JsonNode.Parse(await Harness.Body(saved))!.AsObject();
    }

    private static IEnumerable<(string, bool)> Steps(JsonNode setup) =>
        setup["steps"]!.AsArray().Select(step => ((string)step!["step"]!, (bool)step!["done"]!));

    private static bool SettingsDone(JsonNode setup) =>
        Steps(setup).Single(step => step.Item1 == "settings").Item2;

    /// <summary>A project with no <c>.devflow/</c>, its settings not accepted, whose setup run
    /// succeeded with the report <see cref="SetupRunTests.Report"/>, proposing guided and
    /// <c>migrations/**</c>.</summary>
    private static async Task<Jobs> Proposed(JsonObject? report = null)
    {
        var jobs = await SetupRunTests.Unset(settingsAccepted: false);
        var job = await SetupRunTests.Next(jobs);
        SetupRunTests.Stage(jobs, (".devflow/Dockerfile", "devflow/setup", SetupRunTests.GoodRecipe), (".devflow/project.json", "devflow/setup", Jobs.ProjectFile()));
        var head = await SetupRunTests.Push(jobs);
        Assert.Equal(StatusCodes.Status204NoContent, (await SetupRunTests.Send(jobs, job, SetupRunTests.Result(head, report))).Response.StatusCode);
        return jobs;
    }

    /// <summary>
    /// The setup report's form has <c>proposed.check_minutes</c>, the longest check it proposes when
    /// a full check would need more than 30 minutes, and null otherwise, as the slice "The setup
    /// brief asks for a scoped, cached check" has it: written every time, as every field of the form
    /// is, 31 to 120 or null; a report stored before it had one reads with none. The setup route's
    /// proposal carries it, which the settings step shows and "Accept" saves as the project's
    /// <c>check_minutes</c>, a proposal the owner accepts like the preset.
    /// </summary>
    [Fact]
    public async Task TheSetupReportCarriesTheLimit()
    {
        // The form: an integer or null, required like every field.
        var proposed = SetupReport.Schema()["properties"]!["proposed"]!;
        Assert.Equal(["preset", "why", "paths", "check_minutes"], proposed["properties"]!.AsObject().Select(pair => pair.Key));
        Assert.Contains("check_minutes", proposed["required"]!.AsArray().Select(name => (string)name!));
        Assert.Equal(["integer", "null"], proposed["properties"]!["check_minutes"]!["type"]!.AsArray().Select(word => (string)word!));

        static JsonObject With(JsonNode? minutes)
        {
            var report = SetupRunTests.Report();
            report["proposed"]!["check_minutes"] = minutes;
            return report;
        }

        Assert.True(SetupReport.TryRead(System.Text.Json.JsonSerializer.SerializeToElement(With(45)), out var read, out var error), error);
        Assert.Equal(45, read.Proposed.CheckMinutes);
        var body = DevFlow.Setup.SetupText.Body(read, 1, Guid.CreateVersion7(), new string('a', 40), "worker-1", 12);
        Assert.Contains("The longest check: 45 minutes, since a full check needs more than the default 30.", body, StringComparison.Ordinal);
        Assert.True(SetupReport.TryRead(System.Text.Json.JsonSerializer.SerializeToElement(With(null)), out read, out error), error);
        Assert.Null(read.Proposed.CheckMinutes);
        body = DevFlow.Setup.SetupText.Body(read, 1, Guid.CreateVersion7(), new string('a', 40), "worker-1", 12);
        Assert.DoesNotContain("The longest check", body, StringComparison.Ordinal);
        Assert.Equal(SetupProposal.MostCheckMinutes, DevFlow.Projects.RunSettings.CheckMinutesRange.Most);
        foreach (var outside in new[] { 30, 121, 0 })
        {
            Assert.False(SetupReport.TryRead(System.Text.Json.JsonSerializer.SerializeToElement(With(outside)), out _, out error));
            Assert.Equal("proposed.check_minutes: null when a full check fits in 30 minutes, or 31 to 120", error);
        }

        var without = SetupRunTests.Report();
        without["proposed"]!.AsObject().Remove("check_minutes");
        Assert.False(SetupReport.TryRead(System.Text.Json.JsonSerializer.SerializeToElement(without), out _, out _));
        Assert.True(SetupReport.TryReadStored(System.Text.Json.JsonSerializer.SerializeToElement(without), out var stored));
        Assert.Null(stored.Proposed.CheckMinutes);
        Assert.Equal(SetupPreset.Guided, stored.Proposed.Preset);

        // The route's proposal carries it, and null when the run proposed none.
        await using (var jobs = await Proposed(With(45)))
        {
            await Valid(jobs);
            Assert.Equal(45, (int)(await SetupRunTests.Steps(jobs))["proposal"]!["check_minutes"]!);
        }

        await using (var jobs = await Proposed())
        {
            var proposal = (await SetupRunTests.Steps(jobs))["proposal"]!.AsObject();
            Assert.True(proposal.ContainsKey("check_minutes"));
            Assert.Null(proposal["check_minutes"]);
        }
    }

    /// <summary>The setup report <see cref="SetupRunTests.Report"/>, proposing
    /// <paramref name="minutes"/> as the longest check.</summary>
    private static JsonObject Proposing(int minutes)
    {
        var report = SetupRunTests.Report();
        report["proposed"]!["check_minutes"] = minutes;
        return report;
    }

    /// <summary>The limits of the check job <paramref name="asked"/> handed out, and the minutes its
    /// run was recorded with, which decide when it is lost.</summary>
    private static async Task<(int Minutes, int CheckMinutes, int RunMinutes)> Limits(Jobs jobs, HttpContext asked)
    {
        Assert.Equal(StatusCodes.Status200OK, asked.Response.StatusCode);
        var job = (await Workers.Workers.Json(asked)).AsObject();
        Assert.Equal(Job.RecipeCheck, (string)job["kind"]!);
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        var runMinutes = await admin.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT run_minutes FROM runs WHERE id = @id", new { id = (Guid)job["job_id"]! }, cancellationToken: Ct));
        return ((int)job["limits"]!["minutes"]!, (int)job["limits"]!["check_minutes"]!, runMinutes);
    }

    /// <summary>The harness's worker, built from the version <see cref="Valid"/> put on the default
    /// branch, says hello and asks for work; its answer.</summary>
    private static async Task<HttpContext> VersionWorkerAsks(Jobs jobs)
    {
        var version = DevFlow.CodeHost.FakeCodeHost.FolderVersion([
            (".devflow/Dockerfile", System.Text.Encoding.UTF8.GetBytes(SetupRunTests.GoodRecipe)),
            (".devflow/project.json", System.Text.Encoding.UTF8.GetBytes(Jobs.ProjectFile()))]);
        var hello = new JsonObject { ["worker_id"] = Jobs.FirstWorker, ["name"] = "fodr-worker", ["recipe_version"] = version, ["base_image"] = Jobs.Image };
        var said = await Workers.Workers.AsWorker(jobs.Routes.App, Workers.Workers.HelloPath, hello.ToJsonString(), null, Workers.Workers.Bearer(jobs.Key));
        Assert.Equal(StatusCodes.Status204NoContent, said.Response.StatusCode);
        return await jobs.Next();
    }

    /// <summary>
    /// A large project's proposal reaches the owner: until he has done the settings step, the checks
    /// of the setup's own recipe, the trial of its head and the check of its version once merged, run
    /// under the longer of the saved <c>check_minutes</c> and the one the newest setup run that
    /// succeeded proposed, so a check that needs 45 minutes is not ended at the default 30 before its
    /// proposal is shown. Nothing is saved by it, and once he has done the step, what he saved is the
    /// limit, even below the proposal; a proposal under the saved limit never shortens it.
    /// </summary>
    [Fact]
    public async Task TheRecipesChecksRunUnderTheProposalUntilTheStep()
    {
        await using (var jobs = await Proposed(Proposing(45)))
        {
            // The trial of the setup's head: 45, and the saved setting is still 30.
            var head = await SetupRunTests.Trying(jobs) ?? throw new InvalidOperationException("no trial");
            var key = await SetupRunTests.TrialKey(jobs);
            var worker = Guid.CreateVersion7();
            Assert.Equal((45, 45, 45), await Limits(jobs, await SetupRunTests.TrialAsks(jobs, key, worker, head)));
            Assert.Equal(30, (int)(await Settings(jobs))["check_minutes"]!);
        }

        await using (var jobs = await Proposed(Proposing(45)))
        {
            // Merged, the check of its version before the step is done: 45 too.
            await Valid(jobs);
            Assert.False(SettingsDone(await SetupRunTests.Steps(jobs)));
            Assert.Equal((45, 45, 45), await Limits(jobs, await VersionWorkerAsks(jobs)));
        }

        await using (var jobs = await Proposed(Proposing(45)))
        {
            // The owner did the step keeping 30, below the proposal: the version's check is 30.
            await Valid(jobs);
            var settings = await Settings(jobs);
            Assert.Equal(30, (int)settings["check_minutes"]!);
            await Save(jobs, settings);
            Assert.True(SettingsDone(await SetupRunTests.Steps(jobs)));
            Assert.Equal((30, 30, 30), await Limits(jobs, await VersionWorkerAsks(jobs)));
        }

        await using (var jobs = await Proposed(Proposing(45)))
        {
            // A saved limit longer than the proposal is kept.
            await DevFlow.Tests.Merging.Merged.Sql(jobs, "UPDATE project_settings SET check_minutes = 60 WHERE project_id = @project");
            var head = await SetupRunTests.Trying(jobs) ?? throw new InvalidOperationException("no trial");
            var key = await SetupRunTests.TrialKey(jobs);
            Assert.Equal((60, 60, 60), await Limits(jobs, await SetupRunTests.TrialAsks(jobs, key, Guid.CreateVersion7(), head)));
        }
    }

    /// <summary>A valid <c>.devflow/</c> is on the default branch and the loop read it, as once the
    /// setup's pull request merged.</summary>
    private static async Task Valid(Jobs jobs)
    {
        SetupRunTests.Stage(jobs, (".devflow/Dockerfile", "main", SetupRunTests.GoodRecipe), (".devflow/project.json", "main", Jobs.ProjectFile()));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
    }

    [Fact]
    public async Task TheProposalWaitsOnItsStep()
    {
        await using var jobs = await Proposed();

        // The step "Settings" comes after the recipe and before the values and a worker on it, and
        // is not done; it shows the preset the setup run proposed, with why, and the paths.
        var setup = await SetupRunTests.Steps(jobs);
        Assert.Equal(["setup", "recipe", "settings", "values", "worker", "check"], Steps(setup).Select(step => step.Item1));
        Assert.False(SettingsDone(setup));
        Assert.Equal("setting_up", (string)setup["state"]!);
        var proposal = setup["proposal"]!;
        Assert.Equal("guided", (string)proposal["preset"]!);
        Assert.Equal("Its migrations are worth a look.", (string)proposal["why"]!);
        Assert.Equal(["migrations/**"], proposal["paths"]!.AsArray().Select(path => (string)path!));

        // Nothing was saved for it: the settings are still as they were, the harness's own.
        var settings = await Settings(jobs);
        Assert.Equal(("never", true), ((string)settings["waits_for_owner"]!, (bool)settings["questions"]!));
        Assert.Empty(settings["wait_paths"]!.AsArray());

        // The step waits once the setup's pull request merged, with the same proposal.
        Assert.False((bool)setup["settings_waits"]!);
        await Valid(jobs);
        setup = await SetupRunTests.Steps(jobs);
        Assert.True((bool)setup["settings_waits"]!);
        Assert.False(SettingsDone(setup));
        Assert.Equal("guided", (string)setup["proposal"]!["preset"]!);
    }

    [Fact]
    public async Task NotBeforeTheSetupsPullRequest()
    {
        // The setup run proposed its settings and its pull request is open: the step does not wait
        // yet, and a save of the panel is kept but does not do it, so the proposal is still put.
        await using var jobs = await Proposed();
        var settings = await Settings(jobs);
        settings["hold_label"] = "agent: wait";
        await Save(jobs, settings);
        var setup = await SetupRunTests.Steps(jobs);
        Assert.False(SettingsDone(setup));
        Assert.False((bool)setup["settings_waits"]!);
        Assert.Equal("agent: wait", (string)(await Settings(jobs))["hold_label"]!);

        // Merged, it waits, and the next save does it.
        await Valid(jobs);
        Assert.True((bool)(await SetupRunTests.Steps(jobs))["settings_waits"]!);
        await Save(jobs, await Settings(jobs));
        setup = await SetupRunTests.Steps(jobs);
        Assert.True(SettingsDone(setup));
        Assert.False((bool)setup["settings_waits"]!);
    }

    [Fact]
    public async Task AcceptingSavesTheProposal()
    {
        await using var jobs = await Proposed();
        await Valid(jobs);
        var proposal = (await SetupRunTests.Steps(jobs))["proposal"]!;

        // "Accept" fills in the proposed preset's settings and the paths, and saves them through
        // the settings route, as the panel saves any change.
        var settings = await Settings(jobs);
        settings["questions"] = false;
        settings["waits_for_owner"] = "sometimes";
        settings["wait_when_marked"] = true;
        settings["wait_when_paths"] = true;
        settings["wait_when_decision"] = true;
        settings["wait_paths"] = proposal["paths"]!.DeepClone();
        var saved = await Save(jobs, settings);
        Assert.Equal("guided", (string)saved["preset"]!);

        // The step is done, and the settings are the proposal's.
        Assert.True(SettingsDone(await SetupRunTests.Steps(jobs)));
        settings = await Settings(jobs);
        Assert.Equal("guided", (string)settings["preset"]!);
        Assert.Equal(["migrations/**"], settings["wait_paths"]!.AsArray().Select(path => (string)path!));
    }

    [Fact]
    public async Task SavingTheSettingsAlsoDoesIt()
    {
        // A project whose .devflow/ was valid when connected has no setup run and no proposal: its
        // step waits for the panel to be saved once.
        await using var jobs = await Jobs.Start([Jobs.Card(1)], settingsAccepted: false);
        SetupRunTests.Stage(jobs, (".devflow/Dockerfile", "main", SetupRunTests.GoodRecipe), (".devflow/project.json", "main", Jobs.ProjectFile()));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        var setup = await SetupRunTests.Steps(jobs);
        Assert.False(SettingsDone(setup));
        Assert.Null(setup["proposal"]);
        Assert.True((bool)setup["settings_waits"]!);
        Assert.Equal("setting_up", (string)setup["state"]!);

        // Saving the panel while it waits marks it done with what was saved: here a changed hold
        // label, the rest as it was.
        var settings = await Settings(jobs);
        settings["hold_label"] = "agent: wait";
        await Save(jobs, settings);
        setup = await SetupRunTests.Steps(jobs);
        Assert.True(SettingsDone(setup));
        Assert.Equal("registered", (string)setup["state"]!);
        Assert.Equal("agent: wait", (string)(await Settings(jobs))["hold_label"]!);

        // Done once: saving again leaves it done.
        await Save(jobs, await Settings(jobs));
        Assert.True(SettingsDone(await SetupRunTests.Steps(jobs)));
    }

    /// <summary>Takes the project's <c>.devflow/</c> as read and valid, as once its setup merged,
    /// without changing its files, so the worker's version stays the one checked.</summary>
    private static Task ValidAsIs(Jobs jobs) =>
        DevFlow.Tests.Merging.Merged.Sql(jobs, "UPDATE projects SET devflow_valid = true, devflow_problem = NULL WHERE id = @project");

    [Fact]
    public async Task NoCardBeforeTheSettings()
    {
        // The worker's version unchecked and the settings not accepted: its check is handed out
        // first, before the settings, as a setup run is.
        await using (var unchecked_ = await Jobs.Start([Jobs.Card(1)], checkedRecipe: false, settingsAccepted: false))
        {
            Assert.Equal(Job.RecipeCheck, (string)(await unchecked_.Job())["kind"]!);
        }

        // A card to read and one to build, the check passed and the settings step not done: no
        // reading and no build is handed out.
        await using var jobs = await Jobs.Start([Jobs.Card(1)], read: false, settingsAccepted: false);
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next()).Response.StatusCode);
        Assert.False(SettingsDone(await SetupRunTests.Steps(jobs)));

        // Saved once its .devflow/ is valid, the card's reading is handed out.
        await ValidAsIs(jobs);
        await Save(jobs, await Settings(jobs));
        Assert.Equal(Job.Read, (string)(await jobs.Job())["kind"]!);

        // A card already read and ready to build: no build either, until the settings are saved.
        await using var ready = await Jobs.Start([Jobs.Card(1)], settingsAccepted: false);
        Assert.Equal(StatusCodes.Status204NoContent, (await ready.Next()).Response.StatusCode);
        await ValidAsIs(ready);
        await Save(ready, await Settings(ready));
        Assert.Equal(Job.Build, (string)(await ready.Job())["kind"]!);
    }

    [Fact]
    public async Task ExistingProjectsAcceptOnce()
    {
        await using var database = await Databases.DevFlow.Empty(Ct);
        var all = Migrator.Embedded(typeof(Commands).Assembly);
        await using (var owner = await database.OpenOwner(Ct))
        {
            await Migrator.Run(owner, DevFlowSettings.Service, [.. all.Where(migration => migration.Version <= Before)], Ct);
        }

        // Two projects there were, one registered by a check that passed, one still setting up.
        var projects = new[] { Guid.Parse("0190a8f0-0000-7000-8000-00000000d001"), Guid.Parse("0190a8f0-0000-7000-8000-00000000d002") };
        await using (var admin = await database.OpenAdmin(Ct))
        {
            var repository = 201;
            foreach (var id in projects)
            {
                await admin.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO projects (id, user_id, code_host, installation_id, repository_id, owner, name, created_at)
                    VALUES (@id, @user, 'github', 1, @repository, 'Adamniels', @name, now())
                    """,
                    new { id, user = Routes.User, repository, name = $"repository-{repository}" },
                    cancellationToken: Ct));
                repository++;
            }

            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO recipe_checks (run_id, project_id, user_id, version, commit, passed, exit_code, output, checked_at)
                VALUES (gen_random_uuid(), @id, @user, 'v1', @commit, true, 0, 'passed', now())
                """,
                new { id = projects[0], user = Routes.User, commit = SetupFixture.Commit },
                cancellationToken: Ct));
        }

        await using (var owner = await database.OpenOwner(Ct))
        {
            Assert.NotEmpty(await Migrator.Run(owner, DevFlowSettings.Service, all, Ct));
        }

        // After the migration, every project's settings step is not done, the registered one's too.
        await using var check = await database.OpenAdmin(Ct);
        Assert.Equal(
            [true, true],
            await check.QueryAsync<bool>(new CommandDefinition(
                "SELECT accepted_at IS NULL FROM project_settings WHERE project_id = ANY(@projects) ORDER BY project_id",
                new { projects },
                cancellationToken: Ct)));
    }
}