using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

namespace Notifications.Tests;

/// <summary><c>GET /notifications/api/health</c>, which says the process serves. See notifications/README.md.</summary>
public sealed class HealthTests : IAsyncLifetime
{
    private Harness? _service;

    private Harness Service => _service!;

    public async ValueTask InitializeAsync() => _service = await Harness.Start();

    public async ValueTask DisposeAsync() => await Service.DisposeAsync();

    [Fact]
    public async Task HealthAnswersWithoutAToken()
    {
        var response = await Service.Get("/notifications/api/health");

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.StartsWith("application/json", response.Response.ContentType, StringComparison.Ordinal);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"status": "ok"}"""), JsonNode.Parse(await Harness.Body(response))));
    }
}