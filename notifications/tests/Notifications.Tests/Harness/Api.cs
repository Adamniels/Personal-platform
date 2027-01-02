using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

using Dapper;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Notifications.Settings;

using PlatformData;
using PlatformData.Testing;

namespace Notifications.Tests;

/// <summary>
/// The notification service's API as the browser calls it, over a database of its own: a copy of
/// the migrated one, a door to it as notifications_app, and the app on a test server using that
/// door. Every call carries the committed token, so it is made as <see cref="Contract.Sub"/>, and
/// the platform's own <c>Origin</c>, which a request that changes state needs.
///
/// Another user's rows are written by <see cref="AsUser"/>, through the door as that user, in SQL
/// rather than through the API, since the committed token names one user only.
/// </summary>
internal sealed class Api : IAsyncDisposable
{
    public const string Origin = "https://platform.test";

    /// <summary>What Chrome on a Mac sends, for a device's name.</summary>
    public const string ChromeOnMac = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";

    /// <summary>A user who is not the token's, for rows the caller must not reach.</summary>
    public static readonly Guid Bob = Guid.Parse("0190a8f0-0000-7000-8000-000000000b0b");

    private readonly TestDatabase _database;

    private Api(TestDatabase database, UserDb door, Harness service)
    {
        _database = database;
        Door = door;
        Service = service;
    }

    public UserDb Door { get; }

    public Harness Service { get; }

    public static Guid Me => Guid.Parse(Contract.Sub);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A time on the wire, an RFC 3339 string, as an instant.</summary>
    public static DateTimeOffset Time(JsonNode? value) =>
        DateTimeOffset.Parse((string)value!, System.Globalization.CultureInfo.InvariantCulture);

    /// <param name="settings">The service's settings, <see cref="Harness.Defaults"/> unless given.</param>
    /// <param name="services">What the test stands in for, see <see cref="Harness.Start"/>.</param>
    public static async Task<Api> Start(NotificationsSettings? settings = null, Action<IServiceCollection>? services = null)
    {
        var database = await Databases.Notifications.Migrated(Ct);
        var door = await UserDb.Open(NotificationsSettings.Service, database.App(), NotificationsSettings.AppDatabaseUrl, Ct);
        var service = await Harness.Start(settings, database: door, services: services);
        return new Api(database, door, service);
    }

    /// <summary>A call as the token's user, with the platform's origin and Chrome on a Mac's
    /// <c>User-Agent</c>, through the test server's own client.</summary>
    public async Task<Answer> Call(string method, string pathAndQuery, JsonNode? body = null, string userAgent = ChromeOnMac)
    {
        using var client = Service.Server.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), pathAndQuery);
        request.Headers.Add("Cookie", $"__Host-access={Contract.Token}");
        request.Headers.Add("Origin", Origin);
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return new Answer(
            (int)response.StatusCode,
            response.Content.Headers.ContentType?.ToString(),
            text.Length == 0 || response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.Ordinal) != true ? null : JsonNode.Parse(text),
            text);
    }

    /// <summary>A call as a source makes it: its key in the <c>Authorization</c> header, with no
    /// cookie and no <c>Origin</c>, as a program that is not a browser sends it.</summary>
    public async Task<Answer> AsSource(string key, string method, string pathAndQuery, JsonNode? body = null)
    {
        using var client = Service.Server.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), pathAndQuery);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {key}");
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return new Answer(
            (int)response.StatusCode,
            response.Content.Headers.ContentType?.ToString(),
            text.Length == 0 || response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.Ordinal) != true ? null : JsonNode.Parse(text),
            text);
    }

    /// <summary>A source's groups said, asserted taken.</summary>
    public async Task SayGroups(string key, string name, params (string Key, bool On)[] groups)
    {
        var answer = await AsSource(key, "PUT", "/notifications/api/source/groups", new JsonObject
        {
            ["name"] = name,
            ["groups"] = new JsonArray([.. groups.Select(group => (JsonNode)new JsonObject
            {
                ["key"] = group.Key,
                ["name"] = $"The {group.Key} group",
                ["description"] = $"What {group.Key} tells.",
                ["on_by_default"] = group.On,
            })]),
        });
        Assert.True(answer.Status == StatusCodes.Status204NoContent, answer.Text);
    }

    /// <summary>A notification as <paramref name="key"/>'s source sends it: to the token's user,
    /// in the group <c>stopped</c>, now, unless <paramref name="change"/> says otherwise.</summary>
    public Task<Answer> Notify(string key, string id, Action<JsonObject>? change = null)
    {
        var body = new JsonObject
        {
            ["id"] = id,
            ["group"] = "stopped",
            ["to"] = Me.ToString(),
            ["title"] = $"Card {id} stopped",
            ["body"] = "Its check failed twice.",
            ["path"] = "/devflow/cards/1",
        };
        change?.Invoke(body);
        return AsSource(key, "POST", "/notifications/api/source/notifications", body);
    }

    /// <summary>Every notification's row, by source, its id and user.</summary>
    public Task<List<Row>> Rows() => AsAdmin<Row>($"{Row.Select} ORDER BY source, source_id, user_id");

    /// <summary>The loop's one look, as the service's own loop makes it, waited for.</summary>
    public Task Tick() => Service.Services.GetRequiredService<Notifications.Sending.Sender>().RunOnce(Ct);

    /// <summary>What the fake push sender kept, with <c>NOTIFICATIONS_PUSH=fake</c>.</summary>
    public IReadOnlyList<(Notifications.Push.PushTarget Target, Notifications.Push.PushMessage Message)> Pushed =>
        ((Notifications.Push.FakePushSender)Service.Services.GetRequiredService<Notifications.Push.IPushSender>()).Sent;

    /// <summary>Another door to this test's database, as a second process of the service would
    /// hold, disposed by the caller.</summary>
    public Task<UserDb> OpenDoor() => UserDb.Open(NotificationsSettings.Service, _database.App(), NotificationsSettings.AppDatabaseUrl, Ct);

    public Task<Answer> Get(string pathAndQuery) => Call("GET", pathAndQuery);

    public Task<Answer> Post(string path, JsonNode? body = null, string userAgent = ChromeOnMac) => Call("POST", path, body, userAgent);

    /// <summary>Turns on <paramref name="browser"/> as the token's user, the device answered.</summary>
    public async Task<Answer> TurnOn(Browser browser, string userAgent = ChromeOnMac)
    {
        var answer = await Post("/notifications/api/devices", browser.Subscription(), userAgent);
        Assert.True(answer.Status is StatusCodes.Status201Created or StatusCodes.Status200OK, answer.Text);
        return answer;
    }

    /// <summary>Runs <paramref name="sql"/> through the door as <paramref name="user"/>.</summary>
    public Task<int> AsUser(Guid user, string sql, object? parameters = null) =>
        Door.InUserTransaction(user, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            sql, parameters, transaction, cancellationToken: Ct)), Ct);

    /// <summary>A device of <see cref="Bob"/>'s for <paramref name="browser"/>, written as he
    /// would have, its id.</summary>
    public async Task<Guid> BobsDevice(Browser browser)
    {
        var id = Guid.CreateVersion7();
        await AsUser(Bob, """
            INSERT INTO devices (user_id, id, name, endpoint, p256dh, auth, added_at)
            VALUES (@user, @id, 'Firefox on Linux', @endpoint, @p256dh, @auth, now())
            """, new { user = Bob, id, endpoint = browser.Endpoint, p256dh = browser.P256dh, auth = browser.Auth });
        return id;
    }

    /// <summary>Rows read as the superuser, past every policy, as a test checks what was
    /// written.</summary>
    public async Task<List<T>> AsAdmin<T>(string sql, object? parameters = null)
    {
        await using var admin = await _database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<T>(new CommandDefinition(sql, parameters, cancellationToken: Ct))];
    }

    public async ValueTask DisposeAsync()
    {
        // The harness disposes the door.
        await Service.DisposeAsync();
        await _database.DisposeAsync();
    }
}

/// <summary>
/// A browser's side of a push subscription, RFC 8291: its own P-256 key pair and auth secret,
/// made for the test, and the push service's endpoint, so a test can read what was sent to it as
/// the browser would.
/// </summary>
internal sealed class Browser : IDisposable
{
    public Browser(string endpoint = "https://web.push.apple.com/QGuQyavXutnMH5uGzy_nRqU9JqESwlb3Cr5SHk1GMXIh")
    {
        Endpoint = endpoint;
        Key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = Key.ExportParameters(includePrivateParameters: false).Q;
        PublicKey = [0x04, .. point.X!, .. point.Y!];
        AuthSecret = RandomNumberGenerator.GetBytes(16);
    }

    public string Endpoint { get; }

    public ECDiffieHellman Key { get; }

    public byte[] PublicKey { get; }

    public byte[] AuthSecret { get; }

    public string P256dh => Base64Url.EncodeToString(PublicKey);

    public string Auth => Base64Url.EncodeToString(AuthSecret);

    /// <summary>The subscription as <c>PushSubscription.toJSON()</c> gives it.</summary>
    public JsonObject Subscription(string? endpoint = null) => new()
    {
        ["endpoint"] = endpoint ?? Endpoint,
        ["expirationTime"] = null,
        ["keys"] = new JsonObject { ["p256dh"] = P256dh, ["auth"] = Auth },
    };

    public void Dispose() => Key.Dispose();
}

/// <summary>A response: its status, content type, JSON body, if any, and its body as text.</summary>
internal sealed record Answer(int Status, string? ContentType, JsonNode? Body, string Text = "")
{
    public Guid Id => Guid.Parse((string)Body!["id"]!);

    /// <summary>The fields a 422's problem document names, from its <c>errors</c>.</summary>
    public IEnumerable<string> Fields =>
        Body?["errors"]?.AsObject().Select(pair => pair.Key) ?? [];
}
/// <summary>A notification's row as the tests read it, past every policy.</summary>
internal sealed record Row(Guid UserId, string Source, string SourceId, string GroupKey, string Title, string? Slot, string State)
{
    public const string Select = "SELECT user_id AS UserId, source AS Source, source_id AS SourceId, group_key AS GroupKey, title AS Title, slot AS Slot, state AS State FROM notifications";
}
/// <summary>A push sender that answers as a test says, for each send, and keeps each, in order.</summary>
internal sealed class ScriptedPush(Func<Notifications.Push.PushTarget, Notifications.Push.PushMessage, CancellationToken, Task<Notifications.Push.PushResult>> answer)
    : Notifications.Push.IPushSender
{
    private readonly List<(Notifications.Push.PushTarget Target, Notifications.Push.PushMessage Message)> _sent = [];

    public static ScriptedPush Answering(Notifications.Push.PushOutcome outcome) =>
        new((_, _, _) => Task.FromResult(new Notifications.Push.PushResult(outcome, outcome.ToString())));

    public IReadOnlyList<(Notifications.Push.PushTarget Target, Notifications.Push.PushMessage Message)> Sent
    {
        get
        {
            lock (_sent)
            {
                return [.. _sent];
            }
        }
    }

    public Task<Notifications.Push.PushResult> Send(Notifications.Push.PushTarget target, Notifications.Push.PushMessage message, CancellationToken cancellationToken)
    {
        lock (_sent)
        {
            _sent.Add((target, message));
        }

        return answer(target, message, cancellationToken);
    }
}

/// <summary>A logger that keeps each entry, for a test that says what was logged.</summary>
internal sealed class ListLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
{
    private readonly List<string> _entries = [];

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_entries)
            {
                return [.. _entries];
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        lock (_entries)
        {
            _entries.Add(exception is null ? formatter(state, exception) : $"{formatter(state, exception)}: {exception}");
        }
    }
}