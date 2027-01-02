using System.Buffers.Binary;
using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Notifications.Push;
using Notifications.Settings;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// Sending a test notification with Web Push, RFC 8030, encrypted, RFC 8291, and signed with
/// VAPID, RFC 8292, to a stand in push service, and faked in memory. See "Sending" in
/// notifications/README.md.
/// </summary>
public sealed class PushTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NotificationsSettings Web => NotificationsSettings.Load(name => name switch
    {
        "NOTIFICATIONS_PUSH" => "web",
        "NOTIFICATIONS_VAPID_KEY" => SettingsTests.VapidKey,
        _ => Harness.MinimalEnvironment.GetValueOrDefault(name),
    });

    /// <summary>The service with <paramref name="push"/> standing in for every push service.</summary>
    private static Task<Api> Start(StandIn push, NotificationsSettings? settings = null, TimeSpan? timeout = null) =>
        Api.Start(settings ?? Web, services => services.AddSingleton(new PushHttp(push, timeout ?? PushHttp.Timeout)));

    private static async Task<(Api Api, Guid Device)> WithDevice(StandIn push, Browser browser, NotificationsSettings? settings = null, TimeSpan? timeout = null)
    {
        var api = await Start(push, settings, timeout);
        var device = await api.TurnOn(browser);
        return (api, device.Id);
    }

    private static Task<Answer> SendTest(Api api, Guid device) => api.Post($"/notifications/api/devices/{device}/test");

    private static async Task<(DateTime? LastSentAt, DateTime? OffAt)> State(Api api, Guid device) =>
        (await api.AsAdmin<(DateTime?, DateTime?)>("SELECT last_sent_at, off_at FROM devices WHERE id = @device", new { device })).Single();

    [Fact]
    public async Task A_test_notification_is_sent_to_the_device()
    {
        using var push = StandIn.Answering(HttpStatusCode.Created);
        using var browser = new Browser();
        var (api, device) = await WithDevice(push, browser);
        await using var _ = api;

        var sent = await SendTest(api, device);

        Assert.Equal(StatusCodes.Status200OK, sent.Status);
        Assert.Equal(api.Service.Clock.GetUtcNow(), Api.Time(sent.Body!["last_sent_at"]));
        Assert.Null(sent.Body["off_at"]);
        var request = Assert.Single(push.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(browser.Endpoint, request.Uri.ToString());
        // Kept for a day by a push service that cannot reach the device yet.
        Assert.Equal("86400", request.Header("TTL"));
        Assert.Equal("aes128gcm", request.Header("Content-Encoding"));
        Assert.Equal("application/octet-stream", request.Header("Content-Type"));

        // Signed with VAPID for the push service's origin, by the platform's public origin.
        var authorization = request.Header("Authorization");
        var vapid = System.Text.RegularExpressions.Regex.Match(authorization, "^vapid t=([^,]+), k=([A-Za-z0-9_-]+)$");
        Assert.True(vapid.Success, authorization);
        var key = VapidKey.Parse(SettingsTests.VapidKey);
        Assert.Equal(key.PublicKey, vapid.Groups[2].Value);
        var parts = vapid.Groups[1].Value.Split('.');
        Assert.Equal(3, parts.Length);
        var header = JsonNode.Parse(Base64Url.DecodeFromChars(parts[0]))!;
        Assert.Equal("ES256", (string)header["alg"]!);
        var claims = JsonNode.Parse(Base64Url.DecodeFromChars(parts[1]))!;
        Assert.Equal("https://web.push.apple.com", (string)claims["aud"]!);
        Assert.Equal("https://platform.test", (string)claims["sub"]!);
        var expires = DateTimeOffset.FromUnixTimeSeconds((long)claims["exp"]!);
        Assert.InRange(expires - api.Service.Clock.GetUtcNow(), TimeSpan.FromHours(1), TimeSpan.FromHours(24));
        using (var verifier = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = Base64Url.DecodeFromChars(key.PublicKey)[1..33], Y = Base64Url.DecodeFromChars(key.PublicKey)[33..] },
        }))
        {
            Assert.True(verifier.VerifyData(
                Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]),
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        }

        // Encrypted to the device: only its own key reads it.
        var message = JsonNode.Parse(Decrypt(request.Body, browser))!.AsObject();
        Assert.Equal(["body", "id", "path", "title"], message.Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal("A test from Platform", (string)message["title"]!);
        Assert.Equal("/notifications/settings", (string)message["path"]!);
        Assert.Equal(7, Guid.Parse((string)message["id"]!).Version);
        Assert.Equal(-1, request.Body.AsSpan().IndexOf("A test from Platform"u8));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task A_subscription_that_is_gone_turns_the_device_off(HttpStatusCode status)
    {
        using var push = StandIn.Answering(status);
        using var browser = new Browser();
        var (api, device) = await WithDevice(push, browser);
        await using var _ = api;

        var gone = await SendTest(api, device);

        Assert.Equal(StatusCodes.Status409Conflict, gone.Status);
        Assert.Equal((null, api.Service.Clock.GetUtcNow().UtcDateTime), await State(api, device));
        Assert.Equal(api.Service.Clock.GetUtcNow(), Api.Time((await api.Get("/notifications/api/devices")).Body![0]!["off_at"]));

        // Off, so nothing more is sent to it until it is turned on again on that device.
        Assert.Equal(StatusCodes.Status409Conflict, (await SendTest(api, device)).Status);
        Assert.Single(push.Requests);
        await api.TurnOn(browser);
        Assert.Equal((null, (DateTime?)null), await State(api, device));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_subscription_that_fails_otherwise_stays_on(HttpStatusCode status)
    {
        using var push = StandIn.Answering(status);
        using var browser = new Browser();
        var (api, device) = await WithDevice(push, browser);
        await using var _ = api;

        var failed = await SendTest(api, device);

        Assert.Equal(StatusCodes.Status502BadGateway, failed.Status);
        Assert.Contains(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture), (string)failed.Body!["detail"]!, StringComparison.Ordinal);
        Assert.Equal((null, (DateTime?)null), await State(api, device));
    }

    [Fact]
    public async Task A_push_service_that_does_not_answer_in_time_leaves_the_device_on()
    {
        using var push = new StandIn(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.Created);
        });
        using var browser = new Browser();
        var (api, device) = await WithDevice(push, browser, timeout: TimeSpan.FromMilliseconds(200));
        await using var _ = api;

        var failed = await SendTest(api, device);

        Assert.Equal(StatusCodes.Status502BadGateway, failed.Status);
        Assert.Contains("did not answer", (string)failed.Body!["detail"]!, StringComparison.Ordinal);
        Assert.Equal((null, (DateTime?)null), await State(api, device));
        // The service's own wait is ten seconds.
        Assert.Equal(TimeSpan.FromSeconds(10), PushHttp.Timeout);
        using var http = new PushHttp();
        Assert.Equal(TimeSpan.FromSeconds(10), http.Client.Timeout);
    }

    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    public async Task A_redirect_is_not_followed(HttpStatusCode status)
    {
        using var push = new StandIn((_, _) =>
        {
            var answer = new HttpResponseMessage(status);
            answer.Headers.Location = new Uri("http://127.0.0.1:5432/");
            return Task.FromResult(answer);
        });
        using var browser = new Browser();
        var (api, device) = await WithDevice(push, browser);
        await using var _ = api;

        var failed = await SendTest(api, device);

        Assert.Equal(StatusCodes.Status502BadGateway, failed.Status);
        Assert.Equal([browser.Endpoint], push.Requests.Select(request => request.Uri.ToString()));
        Assert.Equal((null, (DateTime?)null), await State(api, device));
        // And the handler the service sends with never follows one itself.
        using var handler = PushHttp.Handler();
        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public async Task Fake_sends_nothing_and_keeps_what_it_would_have_sent()
    {
        using var push = StandIn.Answering(HttpStatusCode.Created);
        using var browser = new Browser();
        var (api, device) = await WithDevice(push, browser, settings: Harness.Defaults);
        await using var _ = api;

        var sent = await SendTest(api, device);

        Assert.Equal(StatusCodes.Status200OK, sent.Status);
        Assert.Equal(api.Service.Clock.GetUtcNow(), Api.Time(sent.Body!["last_sent_at"]));
        Assert.Empty(push.Requests);
        var fake = Assert.IsType<FakePushSender>(api.Service.Services.GetRequiredService<IPushSender>());
        var (target, message) = Assert.Single(fake.Sent);
        Assert.Equal(new PushTarget(browser.Endpoint, browser.P256dh, browser.Auth), target);
        Assert.Equal("/notifications/settings", message.Path);
        Assert.Equal("A test from Platform", message.Title);
    }

    // RFC 8291, Appendix A: the example message, encrypted with its salt and its sender's key pair,
    // gives the example's body byte for byte.
    [Fact]
    public void The_encryption_is_rfc_8291s()
    {
        static byte[] B(string text) => Base64Url.DecodeFromChars(text);
        var senderPublic = B("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        using var sender = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = senderPublic[1..33], Y = senderPublic[33..] },
            D = B("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw"),
        });

        var body = WebPushCrypto.Encrypt(
            "When I grow up, I want to be a watermelon"u8.ToArray(),
            B("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"),
            B("BTBZMqHH6r4Tts7J_aSIgg"),
            B("DGv6ra1nlYgDCS1FRnbzlw"),
            sender);

        Assert.Equal(
            "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN",
            Base64Url.EncodeToString(body));
    }

    /// <summary>What the browser reads from a body, RFC 8291 and RFC 8188, with its own key.</summary>
    private static byte[] Decrypt(byte[] body, Browser browser)
    {
        var salt = body[..16];
        Assert.Equal(4096u, BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(16, 4)));
        Assert.Equal(65, body[20]);
        var senderPublic = body[21..86];
        using var sender = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = senderPublic[1..33], Y = senderPublic[33..] },
        });
        var shared = browser.Key.DeriveRawSecretAgreement(sender.PublicKey);
        byte[] info = [.. "WebPush: info\0"u8, .. browser.PublicKey, .. senderPublic];
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, browser.AuthSecret, info);
        var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        var key = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, "Content-Encoding: nonce\0"u8.ToArray());
        var sealedRecord = body[86..];
        var record = new byte[sealedRecord.Length - 16];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, sealedRecord[..^16], sealedRecord[^16..], record);
        var end = Array.LastIndexOf(record, (byte)0x02);
        Assert.True(end >= 0 && record[(end + 1)..].All(b => b == 0), "no last record's delimiter");
        return record[..end];
    }
}

/// <summary>A request the stand in push service took, read as it arrived.</summary>
internal sealed record PushRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, byte[] Body)
{
    public string Header(string name) => Headers.GetValueOrDefault(name) ?? "";
}

/// <summary>Every push service, as the tests stand in for them: each request kept, and answered as
/// the test says.</summary>
internal sealed class StandIn(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    private readonly List<PushRequest> _requests = [];

    public IReadOnlyList<PushRequest> Requests
    {
        get
        {
            lock (_requests)
            {
                return [.. _requests];
            }
        }
    }

    public static StandIn Answering(HttpStatusCode status) => new((_, _) => Task.FromResult(new HttpResponseMessage(status)));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(pair => pair.Key, pair => string.Join(", ", pair.Value), StringComparer.OrdinalIgnoreCase);
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        lock (_requests)
        {
            _requests.Add(new PushRequest(request.Method, request.RequestUri!, headers, body));
        }

        return await answer(request, cancellationToken);
    }
}