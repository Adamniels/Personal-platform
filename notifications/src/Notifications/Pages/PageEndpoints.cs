using Microsoft.Extensions.FileProviders;

using Notifications.Api;
using Notifications.Sending;

using PlatformAuth;

using PlatformData;

namespace Notifications.Pages;

/// <summary>
/// The notification service's page: one application, web/, built into web/dist. Its index.html
/// answers the page's address, and its built files are served under /notifications/assets/. See
/// "What it serves" in notifications/README.md.
/// </summary>
public static partial class PageEndpoints
{
    /// <summary>The addresses of the application, the page that opens one notification among
    /// them, as a route pattern. Anything else under /notifications is 404.</summary>
    public static readonly IReadOnlyList<string> Addresses = ["/notifications", "/notifications/settings", "/notifications/open/{id}"];

    /// <summary>The service worker's address, sw.js in the build. Its scope is the folder it is
    /// in, /notifications/, so it is served from there, see "The service worker" in
    /// notifications/README.md.</summary>
    public const string Worker = "/notifications/sw.js";

    /// <summary>
    /// Stops the service at start when <paramref name="webRoot"/> holds no build, rather than
    /// serving a page that is not there. CI and the runner build every frontend before starting
    /// services.
    /// </summary>
    /// <exception cref="StartupException">index.html or assets/ is missing, named in full.</exception>
    public static void CheckBuild(string webRoot)
    {
        ArgumentNullException.ThrowIfNull(webRoot);
        var index = Path.Combine(webRoot, "index.html");
        if (!File.Exists(index))
        {
            throw new StartupException($"{index} is missing: build the page with npm ci and npm run build in notifications/web, see notifications/README.md");
        }

        var worker = Path.Combine(webRoot, "sw.js");
        if (!File.Exists(worker))
        {
            throw new StartupException($"{worker} is missing: build the page with npm ci and npm run build in notifications/web, see notifications/README.md");
        }

        var assets = Path.Combine(webRoot, "assets");
        if (!Directory.Exists(assets))
        {
            throw new StartupException($"{assets} is missing: build the page with npm ci and npm run build in notifications/web, see notifications/README.md");
        }
    }

    /// <summary>
    /// The built files, /notifications/assets/*, with no token, as review serves its own: they are
    /// the same for everyone and hold no data. Runs before routing, so a file that is not there
    /// falls through to a 404.
    /// </summary>
    public static IApplicationBuilder UseBuiltFiles(this IApplicationBuilder app, string webRoot)
    {
        ArgumentNullException.ThrowIfNull(webRoot);
        // The service worker, with no token, as the built files: the browser fetches it again to
        // look for a new version, without the page's session if that has ended. no-cache, so a
        // new build is seen at once.
        var worker = Path.Combine(webRoot, "sw.js");
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == Worker && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
            {
                context.Response.Headers.CacheControl = "no-cache";
                await Results.File(worker, "text/javascript; charset=utf-8").ExecuteAsync(context);
                return;
            }

            await next(context);
        });
        return app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(Path.Combine(webRoot, "assets")),
            RequestPath = "/notifications/assets",
        });
    }

    /// <summary>index.html for each address in <see cref="Addresses"/>, with any query, behind
    /// the <see cref="PlatformAuthPolicies.Page"/> policy, which answers an agent token as no
    /// token.</summary>
    public static IEndpointRouteBuilder MapPages(this IEndpointRouteBuilder routes, string webRoot)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(webRoot);
        var index = Path.Combine(webRoot, "index.html");
        foreach (var address in Addresses)
        {
            routes.MapGet(address, async (HttpContext context, UserDb db, TimeProvider time, ILoggerFactory logs) =>
                {
                    // Opening a page makes the account a recipient, see "Who it is for" in
                    // notifications/README.md. The page needs nothing from the database, so it is
                    // served when that fails, and the next page tries again.
                    try
                    {
                        await Recipients.Record(db, context.UserId(), time.GetUtcNow(), context.RequestAborted);
                    }
                    catch (Exception failed) when (failed is not OperationCanceledException)
                    {
                        LogRecordFailed(logs.CreateLogger(typeof(PageEndpoints)), failed);
                    }

                    // Revalidated on every load, so a new build is seen at once.
                    context.Response.Headers.CacheControl = "no-cache";
                    return TypedResults.PhysicalFile(index, "text/html; charset=utf-8");
                })
                .RequireAuthorization(PlatformAuthPolicies.Page)
                .ExcludeFromDescription();
        }

        return routes;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recording the account as a recipient failed; the page is served all the same")]
    private static partial void LogRecordFailed(ILogger logger, Exception failed);
}