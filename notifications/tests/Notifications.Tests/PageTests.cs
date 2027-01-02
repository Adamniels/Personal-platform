using Microsoft.AspNetCore.Http;

using Notifications.Settings;

using PlatformData;

namespace Notifications.Tests;

/// <summary>
/// The notification service's page: the built index.html at /notifications, the built files under
/// /notifications/assets/, and nothing else. See "What it serves" in notifications/README.md.
/// </summary>
public sealed class PageTests : IAsyncLifetime
{
    private Harness? _service;

    private Harness Service => _service!;

    public async ValueTask InitializeAsync() => _service = await Harness.Start();

    public async ValueTask DisposeAsync() => await Service.DisposeAsync();

    [Theory]
    [InlineData("/notifications")]
    [InlineData("/notifications?from=bell")]
    [InlineData("/notifications/settings")]
    [InlineData("/notifications/open/01900000-0000-7000-8000-000000000001")]
    [InlineData("/notifications/open/not-one?path=%2Fdevflow")]
    public async Task ThePageAnswersTheAppWithAToken(string address)
    {
        var response = await Service.Get(address, Contract.Token);

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.StartsWith("text/html", response.Response.ContentType, StringComparison.Ordinal);
        // Revalidated on every load, so a new build is seen at once.
        Assert.Equal("no-cache", response.Response.Headers.CacheControl.ToString());
        Assert.Equal(Harness.IndexHtml, await Harness.Body(response));
    }

    [Fact]
    public async Task APageWithoutATokenRedirectsToRefresh()
    {
        var response = await Service.Get("/notifications?x=1");

        Assert.Equal(StatusCodes.Status303SeeOther, response.Response.StatusCode);
        Assert.Equal("/auth/refresh?return_to=%2Fnotifications%3Fx%3D1", response.Response.Headers.Location.ToString());
    }

    [Theory]
    [InlineData("/notifications/other")]
    [InlineData("/notifications/other/deeper")]
    [InlineData("/notifications/api/nope")]
    [InlineData("/notificationsx")]
    [InlineData("/notifications/assets/missing.js")]
    public async Task AnythingElseIs404(string address)
    {
        // The same with a token and without, so a 404 says nothing about the session.
        foreach (var token in new[] { Contract.Token, null })
        {
            var response = await Service.Get(address, token);

            Assert.Equal(StatusCodes.Status404NotFound, response.Response.StatusCode);
        }
    }

    [Fact]
    public async Task TheBuiltFilesNeedNoToken()
    {
        var response = await Service.Get($"/notifications/assets/{Harness.AssetName}");

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        Assert.Equal(Harness.Asset, await Harness.Body(response));
    }

    [Fact]
    public async Task TheServiceWorkerNeedsNoTokenAndIsRevalidated()
    {
        var response = await Service.Get("/notifications/sw.js");

        Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
        // A browser registers only a worker served as JavaScript.
        Assert.StartsWith("text/javascript", response.Response.ContentType, StringComparison.Ordinal);
        Assert.Equal("no-cache", response.Response.Headers.CacheControl.ToString());
        Assert.Equal(Harness.Worker, await Harness.Body(response));
    }

    [Fact]
    public async Task TheServiceRefusesToStartWithoutItsWorker()
    {
        var build = Directory.CreateTempSubdirectory("notifications-web-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(build, "index.html"), Harness.IndexHtml);
            Directory.CreateDirectory(Path.Combine(build, "assets"));
            var settings = Harness.Defaults;
            await using var database = UserDb.Unopened(NotificationsSettings.Service, settings.AppDatabase);
            var refused = Assert.Throws<StartupException>(() => NotificationsApp.Build(settings, database, build));

            Assert.Contains(Path.Combine(build, "sw.js"), refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(build, recursive: true);
        }
    }

    [Fact]
    public async Task TheServiceRefusesToStartWithoutABuild()
    {
        var empty = Directory.CreateTempSubdirectory("notifications-web-").FullName;
        try
        {
            var settings = Harness.Defaults;
            await using var database = UserDb.Unopened(NotificationsSettings.Service, settings.AppDatabase);
            var refused = Assert.Throws<StartupException>(() => NotificationsApp.Build(settings, database, empty));

            Assert.Contains(Path.Combine(empty, "index.html"), refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }
}