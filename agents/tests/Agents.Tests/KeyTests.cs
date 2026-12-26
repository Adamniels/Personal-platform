using System.Net;

using ModelContextProtocol.Protocol;

using PlatformAuth;

namespace Agents.Tests;

/// <summary>
/// How a request gets in: the key in <c>Authorization: Bearer pak_…</c>, exchanged at the core for
/// a token kept in memory until 30 seconds before it expires, and never logged.
/// </summary>
public sealed class KeyTests
{
    [Fact]
    public async Task A_request_without_a_key_is_refused()
    {
        await using var agents = await Harness.Start();

        foreach (var authorization in new string?[] { null, "Bearer", "Bearer not-a-key", "Basic pak_abc", "pak_abc" })
        {
            using var response = await agents.PostInitialize(authorization);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains(response.Headers.WwwAuthenticate, value => value.Scheme == "Bearer");
        }

        // Only something shaped like a key is taken to the core.
        Assert.Equal(0, agents.Core.Exchanges);
    }

    [Fact]
    public async Task A_key_is_exchanged_once_and_its_token_reused_until_shortly_before_it_expires()
    {
        await using var agents = await Harness.Start();
        var key = agents.Core.NewKey(Level.Read);

        await using (var client = await agents.Connect(key))
        {
            await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
            await client.CallToolAsync("whoami", cancellationToken: TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, agents.Core.Exchanges);

        // The token lives 300 seconds; it is kept until 30 seconds before that.
        agents.Clock.Advance(TimeSpan.FromSeconds(269));
        using (var response = await agents.PostInitialize($"Bearer {key}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(1, agents.Core.Exchanges);

        agents.Clock.Advance(TimeSpan.FromSeconds(1));
        using (var response = await agents.PostInitialize($"Bearer {key}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(2, agents.Core.Exchanges);

        // Another key is exchanged for itself.
        using (var response = await agents.PostInitialize($"Bearer {agents.Core.NewKey(Level.Read)}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(3, agents.Core.Exchanges);
    }

    [Fact]
    public async Task A_key_the_core_refuses_is_refused()
    {
        await using var agents = await Harness.Start();
        const string unknown = "pak_ThisKeyWasNeverMadeOrWasTakenAwayLongAgo00000";

        using (var response = await agents.PostInitialize($"Bearer {unknown}"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // Nothing is cached: the next request asks the core again.
        using (var response = await agents.PostInitialize($"Bearer {unknown}"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Equal(2, agents.Core.Exchanges);
    }

    [Fact]
    public async Task A_core_that_does_not_answer_is_said_and_nothing_is_cached()
    {
        await using var agents = await Harness.Start();
        var key = agents.Core.NewKey(Level.Read);
        agents.Core.Down = true;

        using (var response = await agents.PostInitialize($"Bearer {key}"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Contains("core", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        agents.Core.Down = false;
        using (var response = await agents.PostInitialize($"Bearer {key}"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task The_key_is_never_logged()
    {
        await using var agents = await Harness.Start([typeof(Tools.WhoamiTool), typeof(ReviewHealthTool)]);
        var key = agents.Core.NewKey(Level.Everything);
        const string refused = "pak_RefusedKeyRefusedKeyRefusedKeyRefusedKey0000";

        await using (var client = await agents.Connect(key))
        {
            await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
            await client.CallToolAsync("whoami", cancellationToken: TestContext.Current.CancellationToken);
            // A call out to a service, which carries the token, and fails.
            await client.CallToolAsync("test_review_health", cancellationToken: TestContext.Current.CancellationToken);
        }

        using (await agents.PostInitialize($"Bearer {refused}"))
        {
        }

        agents.Clock.Advance(TimeSpan.FromSeconds(280));
        using (await agents.PostInitialize($"Bearer {key}"))
        {
        }

        Assert.NotEmpty(agents.Logs.Lines);
        Assert.Equal(2, agents.Core.Issued.Count);
        var secrets = agents.Core.Issued.Append(key).Append(refused).ToList();
        foreach (var line in agents.Logs.Lines)
        {
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, line, StringComparison.Ordinal);
                // Nor the token's signature alone, nor the key without its prefix.
                Assert.DoesNotContain(secret[^20..], line, StringComparison.Ordinal);
            }
        }
    }
}