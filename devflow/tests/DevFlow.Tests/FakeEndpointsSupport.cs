using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

// The tests' own Repository, the repository's files, would hide the code host's record.

namespace DevFlow.Tests;

/// <summary>What the tests of the fake's addresses share: the addresses, and the staged world
/// changed and read. See <see cref="FakeEndpointsTests"/>.</summary>
internal static class FakeWorlds
{
    internal const string WorldPath = "/devflow/api/fake/world";
    internal const string UnavailablePath = "/devflow/api/fake/unavailable";

    /// <summary>The staged world with <paramref name="change"/> made to a copy.</summary>
    internal static string Changed(Action<JsonObject> change)
    {
        var world = JsonNode.Parse(FakeEndpointsTests.StagedWorld)!.AsObject();
        change(world);
        return world.ToJsonString();
    }

    internal static JsonObject Repo(JsonObject world) => world["installations"]![0]!["repositories"]![0]!.AsObject();

    internal static async Task<JsonNode?> Json(HttpContext response) => JsonNode.Parse(await Harness.Body(response));
}