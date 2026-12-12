using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Protocol;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Setup;

using Jobs = DevFlow.Tests.Jobs.Jobs;

/// <summary>
/// A setup after its pull request merged: no new setup is handed out until the default branch's
/// <c>.devflow/</c> has been read again, a read that finds it still not valid starts one as before,
/// and a setup under way once the project no longer needs one is stopped, saying why, with no pull
/// request opened for it. See "Setting up a project" in devflow/README.md.
/// </summary>
public sealed class SetupMergedTests
{
    private static CancellationToken Ct => Jobs.Ct;

    private static readonly DevFlow.CodeHost.Repository Repo = new(Reading.Reading.Installation, Reading.Reading.RepositoryId, "Adamniels", "Personal-platform");

    /// <summary>The project's first setup approved and merged on GitHub, and the merge followed by
    /// the setup's loop, so the setup is done; the default branch is not read again.</summary>
    private static async Task<Jobs> MergedAndFollowed()
    {
        var jobs = await Jobs.Start([Jobs.Card(1)], projectFile: null, checkedRecipe: false, signIn: true);
        await SetupRunTests.Hello(jobs);
        var head = await SetupRunTests.Approved(jobs);
        var token = Assert.IsType<DevFlow.Link.UserToken.Usable>(await jobs.Routes.App.Services.GetRequiredService<DevFlow.Link.UserTokens>().For(Jobs.User, Ct)).Token;
        Assert.IsType<MergeResult.Merged>(await jobs.Fake.Merge(Jobs.User, token, Repo, (await SetupRunTests.Setup(jobs)).PullRequest!.Value, head, Ct));
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        await SetupRunTests.Tend(jobs);
        Assert.Equal("done", (await SetupRunTests.Setup(jobs)).State);
        return jobs;
    }

    private static async Task<int> Setups(Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT count(*) FROM setups WHERE project_id = @project", new { project = jobs.Project }, cancellationToken: Ct));
    }

    [Fact]
    public async Task NoSetupIsHandedOutBetweenTheMergeAndTheRead()
    {
        await using var jobs = await MergedAndFollowed();
        SetupRunTests.Stage(jobs, (".devflow/Dockerfile", "main", SetupRunTests.GoodRecipe), (".devflow/project.json", "main", Jobs.ProjectFile()));

        // Followed as merged, .devflow/ not yet read again, still recorded as not valid: the setup
        // worker that asks now is handed nothing, and no second setup is made.
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next(SetupRunTests.SetupWorker)).Response.StatusCode);
        Assert.Equal(1, await Setups(jobs));

        // A read asked before the merge was followed, landing after it, still counts for nothing.
        await DevFlow.Setup.SetupRunStore.DevflowRead(jobs.Routes.Door, Jobs.User, jobs.Project, ".devflow/Dockerfile is missing.", jobs.Routes.Time.GetUtcNow().AddMinutes(-2), jobs.Routes.Time.GetUtcNow(), Ct);
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next(SetupRunTests.SetupWorker)).Response.StatusCode);
        Assert.Equal(1, await Setups(jobs));

        // Read again, valid: still nothing, and the step is done.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next(SetupRunTests.SetupWorker)).Response.StatusCode);
        Assert.Equal(1, await Setups(jobs));
        Assert.True((bool)(await SetupRunTests.Steps(jobs))["steps"]!.AsArray()[0]!["done"]!);
    }

    [Fact]
    public async Task AMergeThatLeftItInvalidStartsANewSetup()
    {
        await using var jobs = await MergedAndFollowed();

        // The default branch, read again after the merge, has a project.json that is not valid: a
        // new setup, the second, on its own branch.
        SetupRunTests.Stage(jobs, (".devflow/project.json", "main", "not json"));
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next(SetupRunTests.SetupWorker)).Response.StatusCode);
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        var job = await SetupRunTests.Next(jobs);
        Assert.Equal(Job.Setup, (string)job["kind"]!);
        Assert.Equal("devflow/setup-2", (string)job["branch"]!);
        Assert.Equal("queued", (await SetupRunTests.Setup(jobs, 2)).State);
    }

    [Fact]
    public async Task ASetupUnderWayIsStoppedOnceItIsNotNeeded()
    {
        await using var jobs = await SetupRunTests.Unset();
        var job = await SetupRunTests.Next(jobs);
        SetupRunTests.Stage(jobs, (".devflow/Dockerfile", "devflow/setup", SetupRunTests.GoodRecipe), (".devflow/project.json", "devflow/setup", Jobs.ProjectFile()));
        var head = await SetupRunTests.Push(jobs);
        Assert.Equal(StatusCodes.Status204NoContent, (await SetupRunTests.Send(jobs, job, SetupRunTests.Result(head))).Response.StatusCode);
        Assert.Equal("trying", (await SetupRunTests.Setup(jobs)).State);

        // .devflow/ valid on the default branch while the setup's head is tried: the read stops it,
        // saying why, and once the trial passed no pull request is opened for it, then or later.
        SetupRunTests.Stage(jobs, (".devflow/Dockerfile", "main", SetupRunTests.GoodRecipe), (".devflow/project.json", "main", Jobs.ProjectFile()));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        Assert.Equal(("stopped", DevFlow.Setup.SetupRunStore.NotNeeded), ((await SetupRunTests.Setup(jobs)).State, (await SetupRunTests.Setup(jobs)).Reason));
        await SetupRunTests.Wanted(jobs);
        await SetupRunTests.Tried(jobs);
        await SetupRunTests.Tend(jobs);
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        await SetupRunTests.Tend(jobs);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.User), write => write.Kind == "pull_request");
        Assert.Equal(("stopped", DevFlow.Setup.SetupRunStore.NotNeeded), ((await SetupRunTests.Setup(jobs)).State, (await SetupRunTests.Setup(jobs)).Reason));

        // Its step says why, and nothing of it is asked of the owner.
        var setup = (await SetupRunTests.Steps(jobs))["setup"]!;
        Assert.Equal(("stopped", DevFlow.Setup.SetupRunStore.NotNeeded), ((string)setup["state"]!, (string)setup["reason"]!));
        var waiting = JsonNode.Parse(await Harness.Body(await jobs.Routes.App.Get("/devflow/api/waiting", Contract.Token)))!;
        Assert.Empty(waiting["setup_runs"]!.AsArray());
    }

    [Fact]
    public async Task ARunThatEndsAfterItWasStoppedLeavesItStopped()
    {
        await using var jobs = await SetupRunTests.Unset();
        var job = await SetupRunTests.Next(jobs);
        SetupRunTests.Stage(jobs, (".devflow/Dockerfile", "devflow/setup", SetupRunTests.GoodRecipe), (".devflow/project.json", "devflow/setup", Jobs.ProjectFile()));
        var head = await SetupRunTests.Push(jobs);

        // Not needed while its run is under way: the run's success that lands after neither asks
        // for a trial nor moves it.
        SetupRunTests.Stage(jobs, (".devflow/Dockerfile", "main", SetupRunTests.GoodRecipe), (".devflow/project.json", "main", Jobs.ProjectFile()));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.User));
        Assert.Equal("stopped", (await SetupRunTests.Setup(jobs)).State);
        Assert.Equal(StatusCodes.Status204NoContent, (await SetupRunTests.Send(jobs, job, SetupRunTests.Result(head))).Response.StatusCode);
        Assert.Equal(("stopped", DevFlow.Setup.SetupRunStore.NotNeeded), ((await SetupRunTests.Setup(jobs)).State, (await SetupRunTests.Setup(jobs)).Reason));
        Assert.Null(await SetupRunTests.Trying(jobs));
    }
}