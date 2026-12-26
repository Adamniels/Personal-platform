using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

using Agents.Settings;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

using ModelContextProtocol.Client;

using NSec.Cryptography;

using PlatformAuth;

namespace Agents.Tests;

/// <summary>
/// The core, answered from memory: the exchange, <c>POST /auth/agent-token</c>, for the keys it
/// knows, each a token signed as the core signs them, with <c>lvl</c> and <c>akid</c>, living five
/// minutes from the clock; and its key set. It counts the exchanges, and can be made to fail.
/// </summary>
internal sealed class FakeCore : HttpMessageHandler
{
    public const string Kid = "fake-core-key";

    private readonly Key _key = Key.Create(SignatureAlgorithm.Ed25519);
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, (Guid Account, Guid KeyId, Level Level)> _keys = new(StringComparer.Ordinal);
    private int _exchanges;

    public FakeCore(TimeProvider clock) => _clock = clock;

    /// <summary>The exchanges asked for, refused ones included.</summary>
    public int Exchanges => _exchanges;

    /// <summary>When set, every request fails as a core that does not answer.</summary>
    public bool Down { get; set; }

    /// <summary>Every token the exchange gave.</summary>
    public ConcurrentBag<string> Issued { get; } = [];

    /// <summary>A new live key at <paramref name="level"/>, for <paramref name="account"/>.</summary>
    public string NewKey(Level level, Guid? account = null, Guid? keyId = null)
    {
        var key = "pak_" + Base64Url.EncodeToString(Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray());
        _keys[key] = (account ?? Guid.NewGuid(), keyId ?? Guid.NewGuid(), level);
        return key;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Down)
        {
            throw new HttpRequestException("connection refused", null, HttpStatusCode.ServiceUnavailable);
        }

        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Get && path == KeyCache.JwksPath)
        {
            var x = Base64Url.EncodeToString(_key.PublicKey.Export(KeyBlobFormat.RawPublicKey));
            var set = new JsonObject
            {
                ["keys"] = new JsonArray(new JsonObject
                {
                    ["kty"] = "OKP",
                    ["crv"] = "Ed25519",
                    ["alg"] = "EdDSA",
                    ["use"] = "sig",
                    ["kid"] = Kid,
                    ["x"] = x,
                }),
            };
            return Task.FromResult(Json(set));
        }

        if (request.Method == HttpMethod.Post && path == "/auth/agent-token")
        {
            Interlocked.Increment(ref _exchanges);
            var header = request.Headers.Authorization;
            if (header is not { Scheme: "Bearer", Parameter: { } presented } || !_keys.TryGetValue(presented, out var known))
            {
                var refused = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                refused.Headers.WwwAuthenticate.ParseAdd("Bearer");
                return Task.FromResult(refused);
            }

            var token = Sign(known.Account, known.KeyId, known.Level);
            Issued.Add(token);
            return Task.FromResult(Json(new JsonObject { ["access_token"] = token, ["expires_in"] = 300 }));
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private string Sign(Guid account, Guid keyId, Level level)
    {
        static string Segment(JsonNode value) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(value.ToJsonString()));

        var now = _clock.GetUtcNow().ToUnixTimeSeconds();
        var header = new JsonObject { ["typ"] = "JWT", ["alg"] = "EdDSA", ["kid"] = Kid };
        var payload = new JsonObject
        {
            ["sub"] = account.ToString(),
            ["akid"] = keyId.ToString(),
            ["lvl"] = level.Name(),
            ["jti"] = Guid.NewGuid().ToString(),
            ["iat"] = now,
            ["exp"] = now + 300,
        };
        var signingInput = $"{Segment(header)}.{Segment(payload)}";
        var signature = SignatureAlgorithm.Ed25519.Sign(_key, Encoding.ASCII.GetBytes(signingInput));
        return $"{signingInput}.{Base64Url.EncodeToString(signature)}";
    }

    private static HttpResponseMessage Json(JsonNode body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _key.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Every log line the app writes, at every level, formatted, with its exception.</summary>
internal sealed class LogCapture : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, Lines);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            lines.Enqueue($"{category} scope: {state}");
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var structured = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? string.Join(" ", pairs.Select(pair => $"{pair.Key}={pair.Value}"))
                : "";
            lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {structured} {exception}");
        }
    }
}

/// <summary>
/// The MCP service on a test server, over a fake core and a fixed clock, with every log line
/// captured. Review, the brain and Dev flow are at addresses nothing listens on unless a test
/// says otherwise.
/// </summary>
internal sealed class Harness : IAsyncDisposable
{
    /// <summary>A port nothing listens on, so a call to it is refused at once.</summary>
    public static readonly Uri Nowhere = new("http://127.0.0.1:9");

    private readonly WebApplication _app;

    private Harness(WebApplication app, FakeCore core, FakeTimeProvider clock, LogCapture logs)
    {
        _app = app;
        Core = core;
        Clock = clock;
        Logs = logs;
        Http = app.GetTestClient();
    }

    public FakeCore Core { get; }

    public FakeTimeProvider Clock { get; }

    public LogCapture Logs { get; }

    public HttpClient Http { get; }

    public IServiceProvider Services => _app.Services;

    public static AgentsSettings Settings(Uri? reviewUrl = null) => new(
        "127.0.0.1", 8085, new Uri("http://core.test"), "https://platform.test", reviewUrl ?? Nowhere, Nowhere, Nowhere);

    /// <param name="tools">The tool types to serve, the service's own when null.</param>
    /// <param name="review">Review, answered from memory, when a test gives one.</param>
    /// <param name="brain">The brain, answered from memory, when a test gives one.</param>
    /// <param name="devflow">Dev flow, answered from memory, when a test gives one.</param>
    /// <param name="waits">How long the services have to answer, the service's own when null.</param>
    public static async Task<Harness> Start(IReadOnlyList<Type>? tools = null, Uri? reviewUrl = null, FakeReview? review = null, FakeBrain? brain = null, FakeDevflow? devflow = null, Calls.ServiceWaits? waits = null)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
        var core = new FakeCore(clock);
        var logs = new LogCapture();
        var settings = Settings(reviewUrl);
        var app = AgentsApp.Build(settings, tools, builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
            builder.Logging.AddProvider(logs);
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton(new KeyCache(new HttpClient(core, disposeHandler: false), settings.CoreUrl, clock));
            builder.Services.AddHttpClient(Keys.KeyExchange.ClientName).ConfigurePrimaryHttpMessageHandler(() => core);
            if (waits is not null)
            {
                builder.Services.AddSingleton(waits);
            }

            if (review is not null)
            {
                builder.Services.AddHttpClient(Calls.PlatformServices.ClientName(Calls.PlatformService.Review)).ConfigurePrimaryHttpMessageHandler(() => review);
            }

            if (brain is not null)
            {
                builder.Services.AddHttpClient(Calls.PlatformServices.ClientName(Calls.PlatformService.Brain)).ConfigurePrimaryHttpMessageHandler(() => brain);
            }

            if (devflow is not null)
            {
                builder.Services.AddHttpClient(Calls.PlatformServices.ClientName(Calls.PlatformService.DevFlow)).ConfigurePrimaryHttpMessageHandler(() => devflow);
            }
        });
        await app.StartAsync();
        return new Harness(app, core, clock, logs);
    }

    /// <summary>An MCP client over the test server, initialized, sending <paramref name="key"/>.</summary>
    public async Task<McpClient> Connect(string key)
    {
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(Http.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {key}" },
            },
            Http,
            loggerFactory: null,
            ownsHttpClient: false);
        return await McpClient.CreateAsync(transport);
    }

    /// <summary>One JSON-RPC <c>initialize</c>, posted as a client would, with
    /// <paramref name="authorization"/> as the whole header, or none.</summary>
    public Task<HttpResponseMessage> PostInitialize(string? authorization)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        return Http.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await _app.DisposeAsync();
        Core.Dispose();
    }
}