using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Acting;

/// <summary>What the tests of acting from the page share.</summary>
internal static class Acting
{
    /// <summary>The answer's problem document, asserting the status and its media type.</summary>
    public static async Task<JsonObject> Problem(HttpContext response, int status)
    {
        Assert.Equal(status, response.Response.StatusCode);
        Assert.StartsWith("application/problem+json", response.Response.ContentType, StringComparison.Ordinal);
        return JsonNode.Parse(await Harness.Body(response))!.AsObject();
    }
}
