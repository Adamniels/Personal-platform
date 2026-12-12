using System.Text.Json.Nodes;

using DevFlow.Reading;

using Microsoft.AspNetCore.Http;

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

    private static void AssertAttention(bool expected, JsonObject actual) =>
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["attention"] = expected }, actual), actual.ToJsonString());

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
}
