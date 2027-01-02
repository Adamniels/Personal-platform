using System.Buffers.Text;
using System.Net;
using System.Text.Json;

using Notifications.Devices;
using Notifications.Settings;

namespace Notifications.Push;

/// <summary>
/// The HTTP client every push goes out on: it never follows a redirect, so a push service cannot
/// send the service on to another address, and ends a send after <see cref="Timeout"/>. Tests give
/// it a stand in push service. See "Sending" in notifications/README.md.
/// </summary>
public sealed class PushHttp : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public PushHttp()
        : this(Handler(), Timeout)
    {
    }

    public PushHttp(HttpMessageHandler handler, TimeSpan timeout) =>
        Client = new HttpClient(handler) { Timeout = timeout };

    public HttpClient Client { get; }

    /// <summary>The handler the service sends with: no redirects, no cookies.</summary>
    public static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(15),
    };

    public void Dispose() => Client.Dispose();
}

/// <summary>
/// <c>NOTIFICATIONS_PUSH=web</c>: each message encrypted to the device, RFC 8291, signed with
/// VAPID for the push service's origin, RFC 8292, and posted to the device's endpoint, RFC 8030,
/// with a TTL of a day, so a phone that is off for a night still gets it. A <c>404</c> or
/// <c>410</c> says the subscription is gone; anything else that is not a <c>2xx</c>, a redirect
/// included, and a timeout, is a failure that leaves the device on.
/// </summary>
public sealed class WebPushSender(PushHttp http, VapidKey key, string subject, TimeProvider time) : IPushSender
{
    /// <summary>How long a push service keeps a message for a device it cannot reach, in seconds.</summary>
    public const int TimeToLive = 24 * 60 * 60;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public async Task<PushResult> Send(PushTarget target, PushMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        // Checked again, so nothing but a push service is ever called, whatever the table holds.
        if (PushAddress.Refusal(target.Endpoint) is { } refused)
        {
            return new PushResult(PushOutcome.Failed, $"the endpoint {refused}");
        }

        var endpoint = new Uri(target.Endpoint);
        var body = WebPushCrypto.Encrypt(
            JsonSerializer.SerializeToUtf8Bytes(message, Json),
            Base64Url.DecodeFromChars(target.P256dh),
            Base64Url.DecodeFromChars(target.Auth));
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new("application/octet-stream");
        request.Content.Headers.ContentEncoding.Add("aes128gcm");
        request.Headers.TryAddWithoutValidation("Authorization", Vapid.Authorization(endpoint, subject, key, time.GetUtcNow()));
        request.Headers.Add("TTL", TimeToLive.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add("Urgency", "normal");

        HttpResponseMessage response;
        try
        {
            response = await http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new PushResult(PushOutcome.Failed, $"the push service did not answer within {http.Client.Timeout.TotalSeconds:0} seconds");
        }
        catch (HttpRequestException unreachable)
        {
            return new PushResult(PushOutcome.Failed, $"the push service could not be reached: {unreachable.HttpRequestError}");
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            return response.StatusCode switch
            {
                _ when response.IsSuccessStatusCode => new PushResult(PushOutcome.Sent, $"the push service took it, {status}"),
                HttpStatusCode.NotFound or HttpStatusCode.Gone => new PushResult(PushOutcome.Gone, $"the push service says the subscription is gone, {status}"),
                _ => new PushResult(PushOutcome.Failed, $"the push service answered {status}"),
            };
        }
    }
}