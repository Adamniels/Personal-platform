using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

using PlatformAuth;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// A source's key, <c>Authorization: Bearer ntf_…</c>, opens the source routes and nothing else,
/// and nothing else opens them. See "Sources" in notifications/README.md.
/// </summary>
public sealed partial class SourceKeyTests : IAsyncLifetime
{
    private Api? _api;

    private Api Api => _api!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _api = await Api.Start();

    public async ValueTask DisposeAsync() => await Api.DisposeAsync();

    /// <summary>Each route's method, a path it answers with its parameters filled, and whether it
    /// is a source's, from the routes the app maps, so a route added later is covered.</summary>
    private List<(string Method, string Path, bool Source)> Routes() =>
    [
        .. from route in Api.Service.Routes
           where route.Metadata.GetMetadata<IAuthorizeData>() is not null
           let policy = route.Metadata.GetMetadata<IAuthorizeData>()!.Policy
           from method in route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]
           select (method, "/" + string.Join('/', route.RoutePattern.PathSegments.Select(segment =>
               string.Concat(segment.Parts.Select(part => part is RoutePatternLiteralPart literal
                   ? literal.Content
                   : "01900000-0000-7000-8000-000000000001")))) + (route.RoutePattern.RawText!.Contains("waiting", StringComparison.Ordinal) ? $"?to={Api.Me}" : ""),
               policy == "Notifications.Source"),
    ];

    private async Task<int> Status(string method, string path, params (string Name, string Value)[] headers)
    {
        var sent = await Api.Service.Send(method, path, token: null, headers);
        return sent.Response.StatusCode;
    }

    [Fact]
    public async Task Only_a_sources_key_opens_its_routes()
    {
        var routes = Routes();
        var source = routes.Where(route => route.Source).ToList();
        Assert.Equal(
            ["DELETE /notifications/api/source/waiting/01900000-0000-7000-8000-000000000001", "POST /notifications/api/source/notifications", "PUT /notifications/api/source/groups"],
            source.Select(route => $"{route.Method} {route.Path[..(route.Path.IndexOf('?', StringComparison.Ordinal) is var q and >= 0 ? q : route.Path.Length)]}").Order(StringComparer.Ordinal));

        var wrongKey = "ntf_" + new string('a', 48);
        foreach (var (method, path, _) in source)
        {
            var refusals = new (string Name, string Value)[][]
            {
                [],
                [("Authorization", $"Bearer {wrongKey}")],
                [("Authorization", "Bearer ntf_")],
                [("Authorization", $"Basic {Harness.DevflowKey}")],
                [("Authorization", $"Bearer {Harness.DevflowKey}"), ("Authorization", $"Bearer {Harness.DevflowKey}")],
                [("Authorization", $"Bearer {Contract.Token}")],
                [("Authorization", $"Bearer {Contract.Agent(Level.Everything)}")],
                // A browser's session, with the platform's own Origin: never read here.
                [("Cookie", $"__Host-access={Contract.Token}"), ("Origin", Api.Origin)],
                // A key in the cookie is no key either.
                [("Cookie", $"__Host-access={Harness.DevflowKey}")],
            };
            foreach (var headers in refusals)
            {
                Assert.True(
                    await Status(method, path, headers) == StatusCodes.Status401Unauthorized,
                    $"{method} {path} with {string.Join(", ", headers.Select(header => header.Name))} was not 401");
            }
        }

        // The key itself is taken, with no Origin, as a source sends it.
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, (await Api.AsSource(Harness.DevflowKey, "PUT", "/notifications/api/source/groups", new JsonObject())).Status);
        Assert.Equal(StatusCodes.Status204NoContent, (await Api.AsSource(Harness.DevflowKey, "DELETE", $"/notifications/api/source/waiting/slot?to={Api.Me}")).Status);

        // And a source's key opens no user's route: answered as no token is.
        foreach (var (method, path, _) in routes.Where(route => !route.Source))
        {
            var asSource = await Status(method, path, ("Authorization", $"Bearer {Harness.DevflowKey}"), ("Origin", Api.Origin));
            var withNone = await Status(method, path, ("Origin", Api.Origin));
            Assert.True(asSource is StatusCodes.Status401Unauthorized or StatusCodes.Status303SeeOther, $"{method} {path} answered a source's key with {asSource}");
            Assert.Equal(withNone, asSource);
        }
    }

    [Fact]
    public async Task A_source_never_touches_anothers_groups_or_notifications()
    {
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true));
        await Api.SayGroups(Harness.BackupKey, "Platform", ("stopped", true), ("backups", true));
        var later = Api.Service.Clock.GetUtcNow().AddHours(1).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        await Api.Notify(Harness.BackupKey, "same-id", body => { body["slot"] = "same-slot"; body["send_at"] = later; });

        // Dev flow saying its groups leaves backup's alone, a group with the same key included.
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("ready", true));
        Assert.Equal(
            [("backup", "stopped"), ("backup", "backups"), ("devflow", "ready")],
            await Api.AsAdmin<(string, string)>("SELECT source, key FROM groups ORDER BY source, position"));

        // A group of another source's is not its own.
        Assert.Equal(["group"], (await Api.Notify(Harness.DevflowKey, "x", body => body["group"] = "backups")).Fields);

        // The same id from another source is another notification, and the same slot another
        // slot: neither replaces nor takes back backup's.
        Assert.Equal(StatusCodes.Status202Accepted, (await Api.Notify(Harness.DevflowKey, "same-id", body => { body["group"] = "ready"; body["slot"] = "same-slot"; body["send_at"] = later; })).Status);
        Assert.Equal(StatusCodes.Status202Accepted, (await Api.Notify(Harness.DevflowKey, "other-id", body => { body["group"] = "ready"; body["slot"] = "same-slot"; body["send_at"] = later; })).Status);
        Assert.Equal(StatusCodes.Status204NoContent, (await Api.AsSource(Harness.DevflowKey, "DELETE", $"/notifications/api/source/waiting/same-slot?to={Api.Me}")).Status);

        Assert.Equal(
            [("backup", "same-id", "waiting"), ("devflow", "other-id", "withdrawn"), ("devflow", "same-id", "replaced")],
            (await Api.Rows()).Select(row => (row.Source, row.SourceId, row.State)));
    }
}