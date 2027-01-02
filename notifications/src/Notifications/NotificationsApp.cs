using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection.Extensions;

using Notifications.Choices;
using Notifications.Devices;
using Notifications.Health;
using Notifications.Listing;
using Notifications.Pages;
using Notifications.Push;
using Notifications.Sending;
using Notifications.Settings;
using Notifications.Sources;

using PlatformAuth;

using PlatformData;

namespace Notifications;

/// <summary>
/// The notification service as an ASP.NET Core app, built from its settings, so tests build one
/// from settings of their own. See notifications/README.md.
/// </summary>
public static class NotificationsApp
{
    /// <param name="settings">Read once at startup, see <see cref="NotificationsSettings.Load"/>.</param>
    /// <param name="database">The door, opened at startup with the service's name, see
    /// <see cref="UserDb.Open"/>. The app holds it and its caller disposes it.</param>
    /// <param name="webRoot">The page's build, web/dist from the service's folder when it runs.</param>
    /// <param name="configure">Runs before the app is built: <c>Commands</c> sets where Kestrel
    /// listens, and tests put the app on a test server, with a key cache and a clock of their
    /// own, which <c>AddPlatformAuth</c> keeps.</param>
    /// <exception cref="StartupException"><paramref name="webRoot"/> holds no build.</exception>
    public static WebApplication Build(NotificationsSettings settings, UserDb database, string webRoot, Action<WebApplicationBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(database);
        PageEndpoints.CheckBuild(webRoot);

        // Named for this assembly rather than whichever one started the process, a test host
        // included, so the app is the same app either way: the schema's tags come from it.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(NotificationsApp).Assembly.GetName().Name,
        });
        configure?.Invoke(builder);

        // snake_case on the wire, as review's and the brain's JSON is. A number is a JSON number,
        // never a string holding one, which the web defaults would accept, and the schema says so.
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });
        // An unhandled error is an RFC 9457 problem document, application/problem+json.
        builder.Services.AddProblemDetails();
        builder.Services.AddPlatformAuth(options => options.CoreUrl = settings.CoreUrl);
        // The second way a request authenticates, a source's key, on the source routes alone.
        builder.Services.AddSourceAuthentication();
        // Registered as instances, so the container hands them out and never disposes them.
        builder.Services.AddSingleton(database);
        builder.Services.AddSingleton(settings.Sources);
        builder.Services.AddSingleton<SendSignal>();
        // The loop that sends what is due, see "Sending" in notifications/README.md.
        builder.Services.AddSingleton<Sender>();
        builder.Services.AddHostedService<SendLoop>();
        // The key a browser subscribes with and Web Push is signed with; with fake push and none
        // set, one made for this process, see "How it pushes" in notifications/README.md.
        builder.Services.AddSingleton(settings.Vapid ?? VapidKey.Generate());
        // How a notification reaches a device, see "Sending" in notifications/README.md. Added only
        // when a test has not stood in for them first.
        builder.Services.TryAddSingleton(_ => new PushHttp());
        builder.Services.TryAddSingleton<IPushSender>(services => settings.Push == PushMode.Web
            ? new WebPushSender(services.GetRequiredService<PushHttp>(), settings.Vapid!, settings.PublicOrigin, services.GetRequiredService<TimeProvider>())
            : new FakePushSender());
        if (settings.ExposeOpenApi)
        {
            builder.Services.AddNotificationsOpenApi();
        }

        var app = builder.Build();
        app.UseExceptionHandler();
        // In front of routing, so every route, one added later included, is covered, but a
        // source's: a source is not a browser, sends no Origin, and its routes read no cookie, so
        // there is no session for another site to ride.
        app.UseWhen(
            context => !SourceAuthentication.IsSourcePath(context.Request.Path),
            browser => browser.UsePlatformOriginCheck(settings.PublicOrigin));
        app.UseBuiltFiles(webRoot);
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapHealth();
        app.MapDevices();
        app.MapGroups();
        app.MapChoices();
        app.MapSourceNotifications();
        app.MapList();
        app.MapPages(webRoot);
        if (settings.ExposeOpenApi)
        {
            app.MapOpenApi(NotificationsOpenApi.Path);
        }

        return app;
    }
}