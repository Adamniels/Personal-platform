using System.Net;

using ModelContextProtocol.Protocol;

using PlatformAuth;

namespace Agents.Tests;

/// <summary>The one tool of the service's first card, <c>whoami</c>, and how a tool's call to a
/// service that is down is answered.</summary>
public sealed class WhoamiTests
{
    [Fact]
    public async Task Whoami_returns_the_level_and_the_account()
    {
        await using var agents = await Harness.Start();
        var account = Guid.NewGuid();
        var keyId = Guid.NewGuid();
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change, account, keyId));

        var whoami = Assert.Single(await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("whoami", whoami.Name);
        var result = await client.CallToolAsync("whoami", cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains(account.ToString(), text, StringComparison.Ordinal);
        Assert.Contains("level change", text, StringComparison.Ordinal);
        Assert.Contains(keyId.ToString(), text, StringComparison.Ordinal);
        Assert.Contains("https://platform.test/settings/agents", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_service_that_is_down_is_named_in_the_answer()
    {
        await using var agents = await Harness.Start([typeof(Tools.WhoamiTool), typeof(ReviewHealthTool)]);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Read));

        var down = await client.CallToolAsync("test_review_health", cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(down.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(down.Content)).Text;
        Assert.Contains("Review", text, StringComparison.Ordinal);
        Assert.Contains("did not answer", text, StringComparison.Ordinal);

        // The other tools still work.
        var whoami = await client.CallToolAsync("whoami", cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(true, whoami.IsError);
    }

    [Fact]
    public async Task Health_answers_without_a_key()
    {
        await using var agents = await Harness.Start();

        using var response = await agents.Http.GetAsync(new Uri("/mcp/health", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"status":"ok"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_request_from_another_origin_is_refused()
    {
        await using var agents = await Harness.Start();
        var key = agents.Core.NewKey(Level.Read);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("{}") };
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {key}");
        request.Headers.TryAddWithoutValidation("Origin", "https://evil.example");

        using var response = await agents.Http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, agents.Core.Exchanges);
    }
}