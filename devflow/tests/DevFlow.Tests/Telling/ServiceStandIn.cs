using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;

namespace DevFlow.Tests.Telling;

/// <summary>
/// A stand in for the notification service's source routes, behind the adapter's
/// <see cref="HttpClient"/>: it keeps what it was sent as the service does, one notification per
/// <c>id</c>, and can be made to fail in each way the service can be down.
/// </summary>
internal sealed class ServiceStandIn : HttpMessageHandler
{
    private readonly ConcurrentQueue<Sent> _requests = new();
    private readonly ConcurrentDictionary<string, JsonObject> _kept = new();
    private readonly object _gate = new();
    private TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>How the service behaves.</summary>
    public enum Mode
    {
        /// <summary>It answers as the service does.</summary>
        Up,

        /// <summary>Nothing listens: no connection.</summary>
        Down,

        /// <summary>It takes the request and never answers, until the call gives up.</summary>
        Silent,

        /// <summary>It keeps what was sent, and the answer to a notification is lost on the way
        /// back; the groups are answered.</summary>
        AnswerLost,

        /// <summary>It answers 503.</summary>
        Failing,
    }

    public Mode Behaves { get; set; } = Mode.Up;

    /// <summary>Every request it was sent, in order, whatever it answered.</summary>
    public IReadOnlyList<Sent> Requests => [.. _requests];

    /// <summary>The groups it was last told, or null before any.</summary>
    public JsonObject? Groups { get; private set; }

    /// <summary>The notifications it keeps, one per id, in no order.</summary>
    public IReadOnlyList<JsonObject> Notifications => [.. _kept.Values];

    /// <summary>The notifications it keeps for <paramref name="user"/>.</summary>
    public IReadOnlyList<JsonObject> For(Guid user) =>
        [.. _kept.Values.Where(each => (string?)each["to"] == user.ToString()).OrderBy(each => (string?)each["id"], StringComparer.Ordinal)];

    /// <summary>The titles it keeps for <paramref name="user"/>, in order.</summary>
    public IReadOnlyList<string> TitlesFor(Guid user) => [.. For(user).Select(each => (string)each["title"]!).Order(StringComparer.Ordinal)];

    /// <summary>Completes once the next request has arrived.</summary>
    public Task Arrived
    {
        get
        {
            lock (_gate)
            {
                return _arrived.Task;
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        _requests.Enqueue(new Sent(request, body));
        lock (_gate)
        {
            _arrived.TrySetResult();
            _arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        switch (Behaves)
        {
            case Mode.Down:
                throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused");
            case Mode.Silent:
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("unreachable");
            case Mode.Failing:
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            default:
                break;
        }

        var status = Keep(request, body);
        if (Behaves == Mode.AnswerLost && request.Method == HttpMethod.Post)
        {
            throw new HttpRequestException(HttpRequestError.ResponseEnded, "The response ended prematurely");
        }

        return new HttpResponseMessage(status);
    }

    private HttpStatusCode Keep(HttpRequestMessage request, string body)
    {
        var path = request.RequestUri!.AbsolutePath;
        var json = JsonNode.Parse(body)!.AsObject();
        if (request.Method == HttpMethod.Put && path == "/notifications/api/source/groups")
        {
            Groups = json;
            return HttpStatusCode.NoContent;
        }

        if (request.Method == HttpMethod.Post && path == "/notifications/api/source/notifications")
        {
            // The same id twice is one notification, the first one.
            _kept.TryAdd((string)json["id"]!, json);
            return HttpStatusCode.Accepted;
        }

        return HttpStatusCode.NotFound;
    }

    /// <summary>A request as it was sent, its body read.</summary>
    internal sealed record Sent(HttpRequestMessage Request, string Body);
}