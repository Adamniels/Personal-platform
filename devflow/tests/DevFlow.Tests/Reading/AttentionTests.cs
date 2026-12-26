using System.Text.Json.Nodes;

using Dapper;

using DevFlow.ClaudeLogin;
using DevFlow.Reading;


using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using JobsHarness = DevFlow.Tests.Jobs.Jobs;

// The three tests of the counts are named as the card that asked for them names them, #705, rather
// than in Dev flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Reading;

/// <summary>
/// <c>GET /devflow/api/attention</c>, Dev flow's answer to the nav bar: whether anything here needs
/// the caller, something of Dev flow's own that waits or a GitHub link that has expired. Read from
/// the stored snapshot alone, never from the code host. See "The attention endpoint" in
/// High-level/docs/feature-contract.md.
/// </summary>
public sealed class AttentionTests
{
    private const string Attention = "/devflow/api/attention";

    private static async Task<JsonObject> Asked(Routes routes)
    {
        var response = await routes.App.Get(Attention, Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.StartsWith("application/json", response.Response.ContentType, StringComparison.Ordinal);
        return JsonNode.Parse(await Harness.Body(response))!.AsObject();
    }

    /// <summary>Whether the answer says something needs the caller; what it counts is the counts'
    /// tests'.</summary>
    private static void AssertAttention(bool expected, JsonObject actual) =>
        Assert.Equal(expected, (bool)actual["attention"]!);

    private static void AssertExactly(JsonObject expected, JsonObject actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString());

    /// <summary>The caller's one project, linked as the owner and read with the retired runner's
    /// pull requests open, one waiting for the owner and one it stopped on.</summary>
    private static async Task<Guid> Staged(Routes routes)
    {
        var project = await routes.Project(Routes.User);
        await Reading.Link(routes.Door, Routes.User, "Adamniels");
        routes.Fake.Replace(Routes.User, Reading.Staging([Reading.RunnersPull(), Reading.RunnersPull(43, 'c', "owner-blocked")]));
        Assert.Equal(ReadResult.Read, await routes.Read(project, Routes.User));
        return project;
    }

    [Fact]
    public async Task ItSaysWhetherSomethingWaits()
    {
        // Nothing connected, and so nothing waits.
        await using (var routes = await Routes.Start())
        {
            AssertAttention(false, await Asked(routes));
        }

        // The runner's pull requests, waiting or stopped, are nothing of Dev flow's own; a project
        // stopped is.
        await using (var routes = await Routes.Start())
        {
            var project = await Staged(routes);
            AssertAttention(false, await Asked(routes));
            await routes.Stop(project, Routes.User);
            AssertAttention(true, await Asked(routes));
        }

        // Nothing waits, but the GitHub link has expired.
        await using (var routes = await Routes.Start())
        {
            await Staged(routes);
            AssertAttention(false, await Asked(routes));
            await using (var admin = await routes.Database.OpenAdmin(Reading.Ct))
            {
                await TestDatabaseExtensions.Execute(admin, "UPDATE github_accounts SET state = 'needs_relink'");
            }

            AssertAttention(true, await Asked(routes));
        }
    }

    [Fact]
    public async Task ItIsTheCallersOwn()
    {
        await using var routes = await Routes.Start();
        var bobs = await routes.Project(Routes.Bob, name: "bobs-repository");
        await routes.Stop(bobs, Routes.Bob);

        // Bob's project waits for Bob, not for the caller.
        AssertAttention(false, await Asked(routes));
    }

    [Fact]
    public async Task WithoutATokenIs401()
    {
        await using var routes = await Routes.Start();

        var without = await routes.App.Get(Attention);
        Assert.Equal(StatusCodes.Status401Unauthorized, without.Response.StatusCode);
        Assert.Equal("", await Harness.Body(without));

        var forged = await routes.App.Send("GET", Attention, token: null, ("Authorization", $"Bearer {Contract.Token}x"));
        Assert.Equal(StatusCodes.Status401Unauthorized, forged.Response.StatusCode);
        Assert.Equal("", await Harness.Body(forged));
    }

    [Fact]
    public async Task ItAnswersFromWhatIsStoredAndCallsNoCodeHost()
    {
        await using var routes = await Routes.Start();
        var project = await Staged(routes);
        await routes.Stop(project, Routes.User);
        // What the code host says now would change the answer, were it asked.
        routes.Fake.Replace(Routes.User, Reading.Staging([], []));
        routes.Fake.SetUnavailable(Routes.User, true);
        var asked = routes.Host.Calls.Count;

        var answer = await Asked(routes);

        Assert.Equal(asked, routes.Host.Calls.Count);
        AssertAttention(true, answer);
    }

    private static async Task<JsonObject> Read(Routes routes, string path)
    {
        var response = await routes.App.Get(path, Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        return JsonNode.Parse(await Harness.Body(response))!.AsObject();
    }

    [Fact]
    public async Task Attention_counts_what_waits_and_the_busy_workers()
    {
        await using var jobs = await JobsHarness.Start([JobsHarness.Card(1, "Sort the list"), JobsHarness.Card(2, "Share a plan")]);
        await jobs.SayHello(JobsHarness.SecondWorker, name: "platform-2");

        // Two workers busy, each on a card, and then the project stopped under them, which waits
        // for the owner.
        await jobs.Job();
        await jobs.Job(JobsHarness.SecondWorker);
        await jobs.Routes.Stop(jobs.Project, Routes.User);

        var waiting = await Read(jobs.Routes, "/devflow/api/waiting");
        var running = await Read(jobs.Routes, "/devflow/api/running");
        Assert.True((int)waiting["count"]! > 0);
        Assert.Equal(2, (int)running["busy_workers"]!);

        AssertExactly(
            new JsonObject
            {
                ["attention"] = true,
                ["counts"] = new JsonObject
                {
                    ["/devflow"] = (int)waiting["count"]!,
                    ["/devflow/running"] = (int)running["busy_workers"]!,
                },
            },
            await Asked(jobs.Routes));
    }

    [Fact]
    public async Task Attention_leaves_out_a_count_of_none()
    {
        await using var jobs = await JobsHarness.Start([JobsHarness.Card(1, "Sort the list")]);

        // Nothing waits and no worker is busy: no counts at all, the answer as before.
        AssertExactly(new JsonObject { ["attention"] = false }, await Asked(jobs.Routes));

        // A worker busy and nothing waiting: only Running now has a number, and nothing needs him.
        await jobs.Job();
        AssertExactly(
            new JsonObject { ["attention"] = false, ["counts"] = new JsonObject { ["/devflow/running"] = 1 } },
            await Asked(jobs.Routes));

        // Something waits and the run is still under way: both.
        await jobs.Routes.Stop(jobs.Project, Routes.User);
        var count = (int)(await Read(jobs.Routes, "/devflow/api/waiting"))["count"]!;
        AssertExactly(
            new JsonObject { ["attention"] = true, ["counts"] = new JsonObject { ["/devflow"] = count, ["/devflow/running"] = 1 } },
            await Asked(jobs.Routes));
    }

    [Fact]
    public async Task Attention_is_true_without_a_count_for_a_login_that_is_due()
    {
        await using var routes = await Routes.Start();
        await routes.App.Services.GetRequiredService<ClaudeLogins>().Set(Routes.User, JobsHarness.ClaudeToken, Reading.Ct);
        await using (var admin = await routes.Database.OpenAdmin(Reading.Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE claude_logins SET given_at = @at WHERE user_id = @user",
                new { at = routes.Time.GetUtcNow() - TimeSpan.FromDays(340), user = Routes.User },
                cancellationToken: Reading.Ct));
        }

        // Due for renewal within a month, and nothing to count: the dot, with no number.
        Assert.Equal(0, (int)(await Read(routes, "/devflow/api/waiting"))["count"]!);
        AssertExactly(new JsonObject { ["attention"] = true }, await Asked(routes));
    }
}