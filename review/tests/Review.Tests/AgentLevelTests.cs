using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

using PlatformAuth;

using Review.Tests.Brain;

// The four tests below are named as the card that asked for them names them, #664, rather than in
// review's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace Review.Tests;

/// <summary>
/// The levels Review's routes name for an agent token, as the MCP service's Review tools call them:
/// reading at <c>read</c>, making, changing and grading at <c>change</c>, deleting at
/// <c>everything</c>, and every other route closed to agents. Each call is made as the MCP service
/// makes it, the token in the <c>Authorization</c> header and no <c>Origin</c>. See "Agents" in
/// review/README.md.
/// </summary>
public sealed class AgentLevelTests : IAsyncLifetime
{
    private Api? _api;

    private Api Api => _api!;

    public async ValueTask InitializeAsync() => _api = await Api.Start();

    public async ValueTask DisposeAsync() => await Api.DisposeAsync();

    public static TheoryData<Level> EveryLevel() => [Level.Read, Level.Change, Level.Everything];

    public static TheoryData<Level> ChangeAndAbove() => [Level.Change, Level.Everything];

    private Task<Answer> As(Level level, string method, string path, JsonNode? body = null) =>
        Api.CallAsAgent(Contract.Agent(level), method, path, body);

    private static void AssertRefusedBelow(Answer answer, Level needs)
    {
        Assert.Equal(StatusCodes.Status403Forbidden, answer.Status);
        Assert.Contains($"level {needs.Name()}", answer.Text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(EveryLevel))]
    public async Task Review_read_routes_take_a_read_token(Level level)
    {
        var deck = await Api.Deck("Databases");
        var card = (await Api.Card(deck, "What is MVCC?")).Id;

        var queue = await As(level, "GET", "/review/api/queue");
        Assert.Equal(StatusCodes.Status200OK, queue.Status);
        Assert.Equal(card.ToString(), (string)queue.Body!["cards"]![0]!["id"]!);

        var one = await As(level, "GET", $"/review/api/cards/{card}");
        Assert.Equal(StatusCodes.Status200OK, one.Status);
        Assert.Equal("What is MVCC?", (string)one.Body!["front"]!);

        var cards = await As(level, "GET", $"/review/api/cards?deck={deck}");
        Assert.Equal(StatusCodes.Status200OK, cards.Status);
        Assert.Single(cards.Body!.AsArray());

        var decks = await As(level, "GET", "/review/api/decks");
        Assert.Equal(StatusCodes.Status200OK, decks.Status);
        Assert.Equal("Databases", (string)decks.Body!.AsArray().Single()!["name"]!);
    }

    [Theory]
    [MemberData(nameof(ChangeAndAbove))]
    public async Task Review_change_routes_take_change_and_refuse_read(Level level)
    {
        // Each route refused at read, changing nothing, then taken at the level.
        AssertRefusedBelow(await As(Level.Read, "POST", "/review/api/decks", new JsonObject { ["name"] = "Databases" }), Level.Change);
        var made = await As(level, "POST", "/review/api/decks", new JsonObject { ["name"] = "Databases" });
        Assert.Equal(StatusCodes.Status201Created, made.Status);
        var deck = made.Id;

        AssertRefusedBelow(await As(Level.Read, "PATCH", $"/review/api/decks/{deck}", new JsonObject { ["name"] = "Postgres" }), Level.Change);
        Assert.Equal(["deck Databases"], await Api.RowsOf(Api.Me));
        var renamed = await As(level, "PATCH", $"/review/api/decks/{deck}", new JsonObject { ["name"] = "Postgres" });
        Assert.Equal(StatusCodes.Status200OK, renamed.Status);

        AssertRefusedBelow(await As(Level.Read, "POST", "/review/api/cards", Api.CardBody(deck)), Level.Change);
        Assert.Equal(["deck Postgres"], await Api.RowsOf(Api.Me));
        var card = await As(level, "POST", "/review/api/cards", Api.CardBody(deck));
        Assert.Equal(StatusCodes.Status201Created, card.Status);

        AssertRefusedBelow(await As(Level.Read, "PATCH", $"/review/api/cards/{card.Id}", new JsonObject { ["version"] = 1, ["front"] = "Changed" }), Level.Change);
        var changed = await As(level, "PATCH", $"/review/api/cards/{card.Id}", new JsonObject { ["version"] = 1, ["front"] = "What does MVCC stand for?" });
        Assert.Equal(StatusCodes.Status200OK, changed.Status);

        AssertRefusedBelow(await As(Level.Read, "POST", $"/review/api/cards/{card.Id}/grades", new JsonObject { ["rating"] = 1, ["version"] = 2 }), Level.Change);
        Assert.Empty(await Api.AsAdmin<Guid>("SELECT id FROM grades"));
        var graded = await As(level, "POST", $"/review/api/cards/{card.Id}/grades", new JsonObject { ["rating"] = 3, ["version"] = 2 });
        Assert.Equal(StatusCodes.Status201Created, graded.Status);
        Assert.Equal(3, (int)graded.Body!["version"]!);

        Assert.Equal(["card What does MVCC stand for? v3 postgres", "deck Postgres"], await Api.RowsOf(Api.Me));
        Assert.Equal([(short)3], await Api.AsAdmin<short>("SELECT rating FROM grades"));
    }

    [Fact]
    public async Task Review_delete_takes_everything_only()
    {
        var deck = await Api.Deck("Databases");
        var empty = await Api.Deck("Empty");
        var card = (await Api.Card(deck, "What is MVCC?")).Id;

        foreach (var below in new[] { Level.Read, Level.Change })
        {
            AssertRefusedBelow(await As(below, "DELETE", $"/review/api/cards/{card}"), Level.Everything);
            AssertRefusedBelow(await As(below, "DELETE", $"/review/api/decks/{empty}"), Level.Everything);
        }

        Assert.Equal(3, (await Api.RowsOf(Api.Me)).Count);

        Assert.Equal(StatusCodes.Status204NoContent, (await As(Level.Everything, "DELETE", $"/review/api/cards/{card}")).Status);
        Assert.Equal(StatusCodes.Status204NoContent, (await As(Level.Everything, "DELETE", $"/review/api/decks/{empty}")).Status);
        Assert.Equal(["deck Databases"], await Api.RowsOf(Api.Me));
    }

    [Theory]
    [MemberData(nameof(EveryLevel))]
    public async Task Review_routes_not_named_stay_closed(Level level)
    {
        // The front page's display, which the core calls with the owner's token, and whoami: no
        // tool calls them, so no level is named on them, and an agent token is no token there.
        foreach (var path in new[] { "/review/api/display", "/review/api/whoami" })
        {
            var answer = await As(level, "GET", path);
            Assert.Equal(StatusCodes.Status401Unauthorized, answer.Status);
        }

        // A page answers an agent token as it answers no token, with the way to log in.
        var page = await As(level, "GET", "/review/cards");
        Assert.Equal(StatusCodes.Status303SeeOther, page.Status);

        // Each still answers the owner.
        Assert.Equal(StatusCodes.Status200OK, (await Api.Get("/review/api/display")).Status);
        Assert.Equal(StatusCodes.Status200OK, (await Api.Get("/review/api/whoami")).Status);
    }

    [Fact]
    public async Task AnAgentTokenInTheCookieIsNoToken()
    {
        using var client = Api.Review.Server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/review/api/decks");
        request.Headers.Add("Cookie", $"__Host-access={Contract.Agent(Level.Everything)}");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)response.StatusCode);
    }
}

/// <summary>
/// Grades go to the brain only with a user's token: a request made with an agent's sends none, so a
/// grade made through an agent goes after the owner's next request in the app or the core's call for
/// the front page. See "When it is sent" in review/README.md.
/// </summary>
public sealed class AgentGradeSendingTests : IAsyncDisposable
{
    private Api? _api;

    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }
    }

    [Fact]
    public async Task GradesAreSentOnlyAfterAUsersRequest()
    {
        var brain = FakeBrain.Recording();
        _api = await Api.Start(brain);
        var api = _api;
        var deck = await api.Deck("Databases");
        var card = (await api.Card(deck, "What is MVCC?")).Id;
        await api.Review.Sender.WhenIdle();

        var graded = await api.CallAsAgent(Contract.Agent(Level.Change), "POST", $"/review/api/cards/{card}/grades", new JsonObject { ["rating"] = 3, ["version"] = 1 });
        Assert.Equal(StatusCodes.Status201Created, graded.Status);
        Assert.Equal(StatusCodes.Status200OK, (await api.CallAsAgent(Contract.Agent(Level.Read), "GET", "/review/api/queue")).Status);
        await api.Review.Sender.WhenIdle();

        Assert.Empty(brain.Calls);
        Assert.Single(await api.AsAdmin<Guid>("SELECT id FROM grades WHERE brain_sent_at IS NULL AND brain_refused_at IS NULL"));

        // The owner's next request sends it, with the owner's token.
        Assert.Equal(StatusCodes.Status200OK, (await api.Get("/review/api/decks")).Status);
        await Wait.Until("the grade sent", () => brain.Calls.Count == 1);
        Assert.Equal(Contract.Token, brain.Calls.Single().Token);
        await api.Review.Sender.WhenIdle();
        Assert.Single(await api.AsAdmin<Guid>("SELECT id FROM grades WHERE brain_sent_at IS NOT NULL"));
    }
}