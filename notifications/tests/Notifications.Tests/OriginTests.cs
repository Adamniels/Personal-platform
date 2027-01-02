using Microsoft.AspNetCore.Http;

namespace Notifications.Tests;

/// <summary>
/// The <c>Origin</c> check in front of the service's routing, PlatformAuth's middleware, sent through
/// the service rather than a stub, so a route added later is covered too. The full table of
/// origins is PlatformAuth's OriginTests; this checks the service put the middleware in front.
/// </summary>
public sealed class OriginTests : IAsyncLifetime
{
    private Harness? _service;

    private Harness Service => _service!;

    public async ValueTask InitializeAsync() => _service = await Harness.Start();

    public async ValueTask DisposeAsync() => await Service.DisposeAsync();

    [Theory]
    [InlineData("POST", "/notifications/api/whoami")]
    [InlineData("DELETE", "/notifications")]
    [InlineData("PUT", "/notifications/api/nope")]
    [InlineData("PATCH", "/elsewhere")]
    public async Task AStateChangingRequestFromAnotherOriginIs403(string method, string path)
    {
        foreach (var origin in new (string, string)[][]
        {
            [],
            [("Origin", "https://evil.test")],
            [("Origin", "https://platform.test.evil.test")],
            [("Origin", "https://platform.test"), ("Origin", "https://platform.test")],
        })
        {
            var response = await Service.Send(method, path, Contract.Token, origin);

            Assert.Equal(StatusCodes.Status403Forbidden, response.Response.StatusCode);
        }
    }

    [Fact]
    public async Task TheOwnOriginPassesTheCheck()
    {
        // Past the check, nothing answers a POST there yet.
        var response = await Service.Send("POST", "/notifications/api/whoami", Contract.Token, ("Origin", "https://platform.test"));

        Assert.NotEqual(StatusCodes.Status403Forbidden, response.Response.StatusCode);
    }
}