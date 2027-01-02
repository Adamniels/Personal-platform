using System.Globalization;

using DevFlow.Telling.Generated;
using DevFlow.Telling.Generated.Models;

using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Bundle;

namespace DevFlow.Telling;

/// <summary>
/// The one <see cref="INotifications"/>: the notification service's source routes through the
/// client Kiota generates from <c>contracts/notifications/openapi.json</c>, into
/// <c>Telling/Generated/</c>, whose types never leave this class. See "Telling the owner" in
/// devflow/README.md.
///
/// Each call carries Dev flow's key as <c>Authorization: Bearer ntf_…</c>, the only header that
/// does, and no <c>Origin</c>, since the source routes take a key and never a session. Each call
/// waits <see cref="Timeout"/> and no more, on <paramref name="time"/>.
/// </summary>
/// <param name="http">Sends the request as it is: no retries, no redirects, see
/// <see cref="Client"/>. Kiota's own handlers are not used, so nothing is added or resent.</param>
/// <param name="url">The service's own address, <c>DEVFLOW_NOTIFICATIONS_URL</c>.</param>
/// <param name="key">Dev flow's key, <c>DEVFLOW_NOTIFICATIONS_KEY</c>.</param>
public sealed class NotificationsAdapter(HttpClient http, Uri url, string key, TimeProvider time) : INotifications
{
    /// <summary>How long one call waits for the service.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly NotificationsClient _client = new(new DefaultRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: http)
    {
        BaseUrl = url.ToString().TrimEnd('/'),
    });

    /// <summary>The client for the life of the service: its connections renewed so a moved service
    /// is found again, redirects not followed, since one would carry the key elsewhere, and no
    /// timeout of its own, since each call has <see cref="Timeout"/>.</summary>
    public static HttpClient Client() => new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AllowAutoRedirect = false,
    })
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
    };

    public Task<ServiceAnswer> SayGroups(string name, IReadOnlyList<TellingGroup> groups, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(groups);
        var body = new GroupsInput
        {
            Name = name,
            Groups = [.. groups.Select(group => new GroupInput
            {
                Key = group.Key,
                Name = group.Name,
                Description = group.Description,
                OnByDefault = group.OnByDefault,
            })],
        };
        return Call((configure, token) => _client.Notifications.Api.Source.Groups.PutAsync(body, configure, token), ct);
    }

    public Task<ServiceAnswer> Send(Notification notification, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var body = new NotificationInput
        {
            Id = notification.Id,
            Group = notification.Group,
            To = notification.To.ToString(),
            Title = notification.Title,
            Body = notification.Body,
            Path = notification.Path,
        };
        return Call((configure, token) => _client.Notifications.Api.Source.Notifications.PostAsync(body, configure, token), ct);
    }

    /// <summary>One call, with the key, the response read as it is rather than as Kiota's errors,
    /// and <see cref="Timeout"/>.</summary>
    private async Task<ServiceAnswer> Call(Func<Action<RequestConfiguration<DefaultQueryParameters>>, CancellationToken, Task> send, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var call = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        var raw = new NativeResponseHandler();
        try
        {
            await send(request =>
            {
                request.Headers.Add("Authorization", $"Bearer {key}");
                request.Options.Add(new ResponseHandlerOption { ResponseHandler = raw });
            }, call.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ServiceAnswer.Unavailable("timeout");
        }
        catch (HttpRequestException failed)
        {
            return ServiceAnswer.Unavailable($"no connection: {failed.HttpRequestError}");
        }

        using var response = raw.Value as HttpResponseMessage
            ?? throw new InvalidOperationException("Kiota gave the response handler no response");
        return Answer((int)response.StatusCode);
    }

    /// <summary>What a status means. 202 is what a notification is accepted with and 204 the
    /// groups. Any other 4xx but 401 and 429 would be refused again, so it is final. Everything
    /// else, 401 and 429 included, may pass.</summary>
    internal static ServiceAnswer Answer(int status) => status switch
    {
        202 or 204 => ServiceAnswer.Accepted,
        401 or 429 => ServiceAnswer.Unavailable(Status(status)),
        >= 400 and < 500 => ServiceAnswer.Refused(status),
        _ => ServiceAnswer.Unavailable(Status(status)),
    };

    private static string Status(int status) => string.Create(CultureInfo.InvariantCulture, $"status {status}");
}