using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Copies;
using DevFlow.Tailscale;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

// The tests below are named as the card that asked for them names them, #726, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Copies;

/// <summary>
/// The owner's Tailscale key, which a copy needs for an address of its own: given once on the
/// Projects page, sealed in the vault, only an OAuth client's secret taken, never answered; and
/// without it no copy is made, the refusal saying where to give one. How it reaches a machine is
/// <c>CopyAddressTests</c>. See "Trying a feature" in devflow/README.md.
/// </summary>
public sealed class TailscaleKeyTests
{
    /// <summary>The secret of an OAuth client, as Tailscale shows one, made up.</summary>
    public const string Secret = "tskey-client-kTest1CNTRL-e2eOnlyNotARealSecret0123456789";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_key_a_copy_is_refused_and_says_where_to_give_it()
    {
        await using var routes = await Routes.Start();
        var project = await Copying.Project(routes, Routes.User, tailscale: false);
        await Copying.Feature(routes, Routes.User, project);
        var (machine, _) = await Copying.Machine(routes, Routes.User, "mac-mini", 16);
        await Copying.Place(routes, Routes.User, project, machine, 1);

        var why = await Copying.Refused(routes, project);
        Assert.Equal(TailscaleKeys.WhereToGive, why);
        Assert.Contains("Connections on the Projects page", why, StringComparison.Ordinal);
        Assert.Empty(await Copying.Rows(routes));

        // Given, the same asking makes the copy, which keeps the url its node serves.
        await Give(routes, Routes.User);
        var copy = await Copying.Asked(routes, project);
        await using var admin = await routes.Database.OpenAdmin(Ct);
        Assert.Equal("http://localhost:5173", await admin.QuerySingleAsync<string>(new CommandDefinition(
            "SELECT url FROM copies WHERE id = @id", new { id = (Guid)copy["id"]! }, cancellationToken: Ct)));
    }

    [Fact]
    public async Task The_key_is_kept_sealed_and_only_a_client_secret_is_taken()
    {
        await using var routes = await Routes.Start();
        Assert.False((bool)(await Json(await routes.App.Get(TailscaleKeyEndpoints.Path, Contract.Token)))["set"]!);

        // An auth key, or anything but an OAuth client's secret, is refused naming the field alone.
        foreach (var wrong in new[] { "tskey-auth-kAbc-123", "tskey-client-", "tskey-client-abc?ephemeral=true", "sk-ant-api03-x", "tskey-client-a b" })
        {
            var refused = await Put(routes, wrong);
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Response.StatusCode);
            if (wrong != TailscaleKeys.Prefix)
            {
                Assert.DoesNotContain(wrong, await Harness.Body(refused), StringComparison.Ordinal);
            }
        }

        var saved = await Put(routes, $"  {Secret}\n");
        Assert.Equal(StatusCodes.Status200OK, saved.Response.StatusCode);
        var body = await Harness.Body(saved);
        Assert.DoesNotContain("tskey", body, StringComparison.Ordinal);
        Assert.True((bool)JsonNode.Parse(body)!["set"]!);

        // Sealed: the vault's row holds no part of it.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            var sealedKey = await admin.QuerySingleAsync<byte[]>(new CommandDefinition(
                "SELECT ciphertext FROM secrets WHERE purpose = 'tailscale-key'", cancellationToken: Ct));
            Assert.DoesNotContain("kTest1CNTRL", System.Text.Encoding.UTF8.GetString(sealedKey), StringComparison.Ordinal);
        }

        // Removed, it is gone, and so is its secret.
        var removed = await routes.App.Send("DELETE", TailscaleKeyEndpoints.Path, Contract.Token, ("Origin", "https://platform.test"));
        Assert.Equal(StatusCodes.Status204NoContent, removed.Response.StatusCode);
        Assert.False((bool)(await Json(await routes.App.Get(TailscaleKeyEndpoints.Path, Contract.Token)))["set"]!);
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            Assert.Equal(0, await admin.QuerySingleAsync<int>(new CommandDefinition(
                "SELECT count(*)::int FROM secrets WHERE purpose = 'tailscale-key'", cancellationToken: Ct)));
        }
    }

    /// <summary>The user gives the Tailscale key, <see cref="Secret"/>.</summary>
    internal static async Task Give(Routes routes, Guid user)
    {
        ArgumentNullException.ThrowIfNull(routes);
        await routes.App.Services.GetRequiredService<TailscaleKeys>().Set(user, Secret, Ct);
    }

    private static Task<HttpContext> Put(Routes routes, string key) =>
        routes.App.SendJson("PUT", TailscaleKeyEndpoints.Path, Contract.Token, new JsonObject { ["key"] = key }.ToJsonString());

    private static async Task<JsonNode> Json(HttpContext response) => JsonNode.Parse(await Harness.Body(response))!;
}