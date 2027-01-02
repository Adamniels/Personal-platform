using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

using Microsoft.Extensions.DependencyInjection;

using Notifications.Devices;
using Notifications.Push;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// Devices, each one browser's push subscription, through <c>/notifications/api/devices</c>, on a
/// database of each test's own. See "Devices" in notifications/README.md.
/// </summary>
public sealed class DeviceTests : IAsyncLifetime
{
    private const string Devices = "/notifications/api/devices";

    private Api? _api;

    private Api Api => _api!;

    public async ValueTask InitializeAsync() => _api = await Api.Start();

    public async ValueTask DisposeAsync() => await Api.DisposeAsync();

    private async Task<JsonArray> List() => (await Api.Get(Devices)).Body!.AsArray();

    [Fact]
    public async Task Turning_on_a_device_keeps_it_and_turning_it_on_again_keeps_one()
    {
        using var browser = new Browser();

        var made = await Api.Post(Devices, browser.Subscription());

        Assert.Equal(StatusCodes.Status201Created, made.Status);
        Assert.StartsWith("application/json", made.ContentType, StringComparison.Ordinal);
        // Its endpoint and keys stay in the service.
        Assert.Equal(["added_at", "id", "last_sent_at", "name", "off_at"], made.Body!.AsObject().Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal("Chrome on Mac", (string)made.Body["name"]!);
        Assert.Equal(Api.Service.Clock.GetUtcNow(), Api.Time(made.Body["added_at"]));
        Assert.Null(made.Body["last_sent_at"]);
        Assert.Null(made.Body["off_at"]);
        Assert.Equal(7, made.Id.Version);
        Assert.True(JsonNode.DeepEquals(made.Body, (await List()).Single()));
        Assert.Equal(
            [(browser.Endpoint, browser.P256dh, browser.Auth)],
            await Api.AsAdmin<(string, string, string)>("SELECT endpoint, p256dh, auth FROM devices WHERE user_id = @me", new { me = Api.Me }));

        // The same browser again, with new keys, once its push service had turned it off, from
        // another browser's name: still one device, on, with the new keys, its name and id kept.
        await Api.AsUser(Api.Me, "UPDATE devices SET off_at = now()");
        using var renewed = new Browser(browser.Endpoint);
        Api.Service.Clock.Advance(TimeSpan.FromMinutes(1));
        var again = await Api.Post(Devices, renewed.Subscription(), userAgent: "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1");

        Assert.Equal(StatusCodes.Status200OK, again.Status);
        Assert.Equal(made.Id, again.Id);
        Assert.Equal("Chrome on Mac", (string)again.Body!["name"]!);
        Assert.Equal(Api.Time(made.Body["added_at"]), Api.Time(again.Body["added_at"]));
        Assert.Null(again.Body["off_at"]);
        Assert.Single(await List());
        Assert.Equal(
            [(renewed.P256dh, renewed.Auth)],
            await Api.AsAdmin<(string, string)>("SELECT p256dh, auth FROM devices"));

        // A second browser is a second device, after the first.
        using var phone = new Browser("https://fcm.googleapis.com/fcm/send/dGVzdA:APA91b");
        var second = await Api.Post(Devices, phone.Subscription(), userAgent: "Mozilla/5.0 (Linux; Android 15) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36");
        Assert.Equal(StatusCodes.Status201Created, second.Status);
        Assert.Equal(["Chrome on Mac", "Chrome on Android"], (await List()).Select(device => (string)device!["name"]!));
    }

    [Fact]
    public async Task Another_users_device_is_not_seen_or_sent_to()
    {
        using var browser = new Browser();
        await Api.BobsDevice(browser);

        Assert.Empty(await List());

        // The same browser turned on by this user is a device of this user's, and Bob's stays his.
        var mine = await Api.TurnOn(browser);
        Assert.Equal(StatusCodes.Status201Created, mine.Status);
        Assert.Equal([mine.Id], (await List()).Select(device => Guid.Parse((string)device!["id"]!)));
        Assert.Equal(
            new[] { (Api.Bob, "Firefox on Linux"), (Api.Me, "Chrome on Mac") }.Order(),
            (await Api.AsAdmin<(Guid, string)>("SELECT user_id, name FROM devices")).Order());

        // Nor sent to: his device is not there for this user, and nothing is sent.
        var bobs = (await Api.AsAdmin<Guid>("SELECT id FROM devices WHERE user_id = @bob", new { bob = Api.Bob })).Single();
        var refused = await Api.Post($"{Devices}/{bobs}/test");
        Assert.Equal(StatusCodes.Status404NotFound, refused.Status);
        var fake = Assert.IsType<FakePushSender>(Api.Service.Services.GetRequiredService<IPushSender>());
        Assert.Empty(fake.Sent);
        Assert.Equal([(DateTime?)null], await Api.AsAdmin<DateTime?>("SELECT last_sent_at FROM devices WHERE id = @bobs", new { bobs }));

        // While this user's own is.
        Assert.Equal(StatusCodes.Status200OK, (await Api.Post($"{Devices}/{mine.Id}/test")).Status);
        Assert.Equal([browser.Endpoint], fake.Sent.Select(sent => sent.Target.Endpoint));
    }

    public static TheoryData<string> NoPushService() =>
    [
        "http://web.push.apple.com/QGuQyavXutnMH5uGzy",
        "https://example.com/push",
        "https://evilpush.apple.com/QGuQyavXutnMH5uGzy",
        "https://web.push.apple.com.example.com/QGuQyavXutnMH5uGzy",
        "https://push.apple.com/QGuQyavXutnMH5uGzy",
        "https://fcm.googleapis.com.example/fcm/send/x",
        "https://x.fcm.googleapis.com/fcm/send/x",
        "https://web.push.apple.com:443/QGuQyavXutnMH5uGzy",
        "https://web.push.apple.com:8443/QGuQyavXutnMH5uGzy",
        "https://user:password@web.push.apple.com/QGuQyavXutnMH5uGzy",
        "https://example.com@web.push.apple.com/QGuQyavXutnMH5uGzy",
        "https://web.push.apple.com\\@example.com/QGuQyavXutnMH5uGzy",
        "https://17.0.0.1/QGuQyavXutnMH5uGzy",
        "https://[::1]/QGuQyavXutnMH5uGzy",
        "https://localhost/push",
        "https://localhost.push.apple.com./x",
        "https://web.push.apple.com/a b",
        "web.push.apple.com/QGuQyavXutnMH5uGzy",
        "",
    ];

    [Theory]
    [MemberData(nameof(NoPushService))]
    public async Task An_address_that_is_no_push_service_is_refused(string endpoint)
    {
        using var browser = new Browser();

        var refused = await Api.Post(Devices, browser.Subscription(endpoint));

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Status);
        Assert.StartsWith("application/problem+json", refused.ContentType, StringComparison.Ordinal);
        Assert.Equal(["endpoint"], refused.Fields);
        Assert.Empty(await Api.AsAdmin<Guid>("SELECT id FROM devices"));
    }

    [Theory]
    [InlineData("https://web.push.apple.com/QGuQyavXutnMH5uGzy_nRqU9JqESwlb3Cr5SHk1GMXIh")]
    [InlineData("https://fcm.googleapis.com/fcm/send/dGVzdA:APA91bE6U0iybLYvv0F3mf6uDLB6")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/gAAAAABm")]
    [InlineData("https://wns2-db5p.notify.windows.com/w/?token=BQYAAAB%2b")]
    public void A_push_services_address_is_taken(string endpoint) => Assert.Null(PushAddress.Refusal(endpoint));

    [Fact]
    public async Task Keys_that_are_no_subscriptions_are_refused()
    {
        using var browser = new Browser();
        var body = browser.Subscription();
        var keys = body["keys"]!.AsObject();
        // A point off the curve, and an auth secret of 15 bytes.
        keys["p256dh"] = "B" + new string('A', 86);
        keys["auth"] = "AAAAAAAAAAAAAAAAAAAA";

        var refused = await Api.Post(Devices, body);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Status);
        Assert.Equal(["keys.auth", "keys.p256dh"], refused.Fields.Order(StringComparer.Ordinal));
        Assert.Empty(await Api.AsAdmin<Guid>("SELECT id FROM devices"));
    }

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "iPhone")]
    [InlineData(Api.ChromeOnMac, "Chrome on Mac")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15", "Safari on Mac")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 Edg/140.0.0.0", "Edge on Windows")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0", "Firefox on Linux")]
    [InlineData("curl/8.0", "A browser")]
    [InlineData(null, "A browser")]
    public void A_device_is_named_by_its_browser_and_system(string? userAgent, string name) =>
        Assert.Equal(name, DeviceName.From(userAgent));

    [Fact]
    public async Task The_key_a_browser_subscribes_with_is_the_public_one()
    {
        var answer = await Api.Get("/notifications/api/push-key");

        Assert.Equal(StatusCodes.Status200OK, answer.Status);
        var key = (string)answer.Body!["public_key"]!;
        Assert.Equal(87, key.Length);
        Assert.StartsWith("B", key, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_removed_device_gets_nothing_more()
    {
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true));
        using var computer = new Browser();
        using var phone = new Browser("https://fcm.googleapis.com/fcm/send/dGVzdA:APA91b");
        var removed = (await Api.TurnOn(computer)).Id;
        var kept = (await Api.TurnOn(phone)).Id;
        using var bobs = new Browser("https://web.push.apple.com/bobs");
        var bobsDevice = await Api.BobsDevice(bobs);
        await Api.Notify(Harness.DevflowKey, "before");
        await Api.Tick();
        Assert.Equal(2, Api.Pushed.Count);

        var answer = await Api.Call("DELETE", $"{Devices}/{removed}");

        Assert.Equal(StatusCodes.Status204NoContent, answer.Status);
        Assert.Equal([kept], (await List()).Select(device => Guid.Parse((string)device!["id"]!)));
        // Its deliveries go with it; the notification stays in the list.
        Assert.Empty(await Api.AsAdmin<Guid>("SELECT notification_id FROM deliveries WHERE device_id = @removed", new { removed }));
        Assert.Equal(["sent"], (await Api.Rows()).Select(row => row.State));

        // What is sent after goes to the device kept alone.
        await Api.Notify(Harness.DevflowKey, "after");
        await Api.Tick();
        Assert.Equal(
            [phone.Endpoint],
            Api.Pushed.Where(pushed => pushed.Message.Title == "Card after stopped").Select(pushed => pushed.Target.Endpoint));
        Assert.Equal(StatusCodes.Status404NotFound, (await Api.Post($"{Devices}/{removed}/test")).Status);

        // Removed once is gone: again, and another user's, are a 404, and his stays.
        Assert.Equal(StatusCodes.Status404NotFound, (await Api.Call("DELETE", $"{Devices}/{removed}")).Status);
        Assert.Equal(StatusCodes.Status404NotFound, (await Api.Call("DELETE", $"{Devices}/{bobsDevice}")).Status);
        Assert.Equal([bobsDevice], await Api.AsAdmin<Guid>("SELECT id FROM devices WHERE user_id = @bob", new { bob = Api.Bob }));

        // Turned on again from that browser, it is a new device.
        var again = await Api.TurnOn(computer);
        Assert.Equal(StatusCodes.Status201Created, again.Status);
        Assert.NotEqual(removed, again.Id);
    }
}