using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

using DevFlow.CodeHost;
using DevFlow.Settings;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using NSec.Cryptography;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Tests;

/// <summary>The repository's files the tests read.</summary>
internal static class Repository
{
    /// <summary>The repository root, found by walking up from the test binary to the folder
    /// holding contracts/, so the tests run from any working directory.</summary>
    public static string Root { get; } = FindRoot();

    public static string Path(params string[] parts) => System.IO.Path.Combine([Root, .. parts]);

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(System.IO.Path.Combine(dir.FullName, "contracts", "token")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("contracts/token/ not found above the test binary");
    }
}

/// <summary>The access token as the core produces it, from contracts/token/, see contracts/README.md.</summary>
internal static class Contract
{
    public static string Token => File.ReadAllText(Repository.Path("contracts", "token", "token.jwt"));

    public static string Jwks => File.ReadAllText(Repository.Path("contracts", "token", "jwks.json"));

    private static JsonObject Claims =>
        JsonNode.Parse(File.ReadAllText(Repository.Path("contracts", "token", "claims.json")))!.AsObject();

    public static string Sub => (string)Claims["sub"]!;

    public static string Kid => (string)Claims["kid"]!;

    public static long IssuedAt => (long)Claims["iat"]!;

    public static long ExpiresAt => (long)Claims["exp"]!;

    /// <summary>The fixture's claims in a token signed with <paramref name="key"/> under
    /// <paramref name="kid"/>, so a test controls which key signed it.</summary>
    public static string SignedWith(Key key, string kid)
    {
        static string Segment(JsonNode value) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(value.ToJsonString()));

        var payload = Claims;
        payload.Remove("kid");
        var header = new JsonObject { ["typ"] = "JWT", ["alg"] = "EdDSA", ["kid"] = kid };
        var signingInput = $"{Segment(header)}.{Segment(payload)}";
        var signature = SignatureAlgorithm.Ed25519.Sign(key, Encoding.ASCII.GetBytes(signingInput));
        return $"{signingInput}.{Base64Url.EncodeToString(signature)}";
    }

    /// <summary>The key id of <see cref="AgentKey"/>, which <see cref="StubCore"/> serves beside
    /// the committed key set.</summary>
    public const string AgentKid = "devflow-test-agent";

    /// <summary>The agent key id the tests' agent tokens carry, one the owner, <see cref="Sub"/>,
    /// would have made.</summary>
    public const string AgentKeyId = "01900000-0000-7000-8000-0000000000d1";

    /// <summary>A signing key of the tests' own, for agent tokens at every level: the committed
    /// fixture is a user's token, and the core's private key is not committed.</summary>
    public static Key AgentKey { get; } = Key.Create(SignatureAlgorithm.Ed25519);

    /// <summary>An agent token for <see cref="Sub"/> at <paramref name="level"/>, shaped as the
    /// core's exchange gives one: <c>lvl</c> and <c>akid</c> and no <c>sid</c>, living five minutes
    /// from the fixture's <c>iat</c>, signed with <see cref="AgentKey"/>.</summary>
    public static string Agent(Level level)
    {
        static string Segment(JsonNode value) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(value.ToJsonString()));

        var header = new JsonObject { ["typ"] = "JWT", ["alg"] = "EdDSA", ["kid"] = AgentKid };
        var payload = new JsonObject
        {
            ["sub"] = Sub,
            ["akid"] = AgentKeyId,
            ["lvl"] = level.Name(),
            ["jti"] = Guid.NewGuid().ToString(),
            ["iat"] = IssuedAt,
            ["exp"] = IssuedAt + 300,
        };
        var signingInput = $"{Segment(header)}.{Segment(payload)}";
        var signature = SignatureAlgorithm.Ed25519.Sign(AgentKey, Encoding.ASCII.GetBytes(signingInput));
        return $"{signingInput}.{Base64Url.EncodeToString(signature)}";
    }

    /// <summary>contracts/token/jwks.json with <see cref="AgentKey"/> added under
    /// <see cref="AgentKid"/>.</summary>
    public static string JwksWithAgentKey()
    {
        var set = JsonNode.Parse(Jwks)!.AsObject();
        set["keys"]!.AsArray().Add(new JsonObject
        {
            ["kty"] = "OKP",
            ["crv"] = "Ed25519",
            ["alg"] = "EdDSA",
            ["use"] = "sig",
            ["kid"] = AgentKid,
            ["x"] = Base64Url.EncodeToString(AgentKey.PublicKey.Export(KeyBlobFormat.RawPublicKey)),
        });
        return set.ToJsonString();
    }
}

/// <summary>The core's key set endpoint, answered from memory with contracts/token/jwks.json and
/// the tests' own agent key, <see cref="Contract.AgentKey"/>.</summary>
internal sealed class StubCore : HttpMessageHandler
{
    public const string Url = "http://127.0.0.1:8080";

    public KeyCache Cache(TimeProvider time) => new(new HttpClient(this), new Uri(Url), time);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Contract.JwksWithAgentKey()) });
}

/// <summary>
/// Dev flow on a <see cref="TestServer"/>, over a build folder of its own holding an index.html and
/// one asset, with a key cache over <see cref="StubCore"/> and a clock fixed at the fixture token's
/// <c>iat</c> unless a test moves it, so the committed token is valid. A test that calls a route
/// using the database hands it a door over a database of its own.
/// </summary>
internal sealed class Harness : IAsyncDisposable
{
    public const string IndexHtml = "<!doctype html><title>Dev flow</title><div id=\"root\"></div>\n";
    public const string Asset = "console.log(\"devflow\");\n";
    public const string AssetName = "index-abc123.js";

    private readonly StubCore _core;
    private readonly WebApplication _app;
    private readonly UserDb _database;
    private readonly string _webRoot;

    private Harness(WebApplication app, StubCore core, UserDb database, string webRoot, FakeTimeProvider time)
    {
        _app = app;
        _core = core;
        _database = database;
        _webRoot = webRoot;
        Time = time;
    }

    /// <summary>The app's clock, which a test moves.</summary>
    public FakeTimeProvider Time { get; }

    /// <summary>A clock at the fixture token's <c>iat</c>, for a test that makes what it hands the
    /// harness on the same clock.</summary>
    public static FakeTimeProvider Clock(long? at = null) => new(DateTimeOffset.FromUnixTimeSeconds(at ?? Contract.IssuedAt));

    public TestServer Server => _app.GetTestServer();

    /// <summary>The smallest environment the settings load from: the one required setting, the
    /// app's database URL, which nothing here connects to, and the loop turned off.</summary>
    public static readonly IReadOnlyDictionary<string, string> MinimalEnvironment = new Dictionary<string, string>
    {
        ["DEVFLOW_APP_DATABASE_URL"] = "postgres://devflow_app:secret-a1b2@127.0.0.1:5432/devflow",
        // The loop does not run, so no test's app reads the database on its own; the loop's
        // tests start it themselves.
        ["DEVFLOW_POLL_SECONDS"] = "0",
    };

    public static DevFlowSettings Defaults => DevFlowSettings.Load(name => MinimalEnvironment.GetValueOrDefault(name));

    /// <summary>A folder shaped like web/dist, removed with the harness.</summary>
    private static string MakeBuild()
    {
        var root = Directory.CreateTempSubdirectory("devflow-web-").FullName;
        Directory.CreateDirectory(System.IO.Path.Combine(root, "assets"));
        File.WriteAllText(System.IO.Path.Combine(root, "index.html"), IndexHtml);
        File.WriteAllText(System.IO.Path.Combine(root, "assets", AssetName), Asset);
        return root;
    }

    /// <param name="database">The door the app uses, disposed with the harness. Without one it is
    /// never opened: the test takes no database, and no route it calls uses one.</param>
    /// <param name="codeHost">A code host registered before the app's own, which it keeps, so a
    /// test can put a code host of its own behind the app.</param>
    /// <param name="signIn">A sign in registered before the app's own, which it keeps.</param>
    /// <param name="time">The app's clock, made by <see cref="Clock"/> unless the test made it
    /// first, for a code host on the same clock.</param>
    /// <param name="configure">More, run after the harness's own, such as a log provider.</param>
    public static async Task<Harness> Start(
        DevFlowSettings? settings = null,
        long? clockAt = null,
        UserDb? database = null,
        ICodeHost? codeHost = null,
        ICodeHostSignIn? signIn = null,
        FakeTimeProvider? time = null,
        Action<WebApplicationBuilder>? configure = null)
    {
        var webRoot = MakeBuild();
        time ??= Clock(clockAt);
        var core = new StubCore();
        settings ??= Defaults;
        database ??= UserDb.Unopened(DevFlowSettings.Service, settings.AppDatabase);
        WebApplication app;
        try
        {
            app = DevFlowApp.Build(settings, database, webRoot, builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton<TimeProvider>(time);
                // Registered first, so AddPlatformAuth keeps it rather than reaching a real core.
                builder.Services.AddSingleton(core.Cache(time));
                if (codeHost is not null)
                {
                    builder.Services.AddSingleton(codeHost);
                }

                if (signIn is not null)
                {
                    builder.Services.AddSingleton(signIn);
                }

                configure?.Invoke(builder);
            });
        }
        catch
        {
            // A test that expects the app to refuse leaves nothing behind.
            core.Dispose();
            Directory.Delete(webRoot, recursive: true);
            throw;
        }

        await app.StartAsync();
        return new Harness(app, core, database, webRoot, time);
    }

    /// <summary>A request as a browser on the platform sends it, with the token in the cookie
    /// when one is given.</summary>
    public Task<HttpContext> Send(string method, string pathAndQuery, string? token = null, params (string Name, string Value)[] headers) =>
        Server.SendAsync(context =>
        {
            context.Request.Method = method;
            var query = pathAndQuery.IndexOf('?', StringComparison.Ordinal);
            context.Request.Path = query < 0 ? pathAndQuery : pathAndQuery[..query];
            context.Request.QueryString = new QueryString(query < 0 ? "" : pathAndQuery[query..]);
            if (token is not null)
            {
                context.Request.Headers.Cookie = $"__Host-access={token}";
            }

            foreach (var (name, value) in headers)
            {
                context.Request.Headers.Append(name, value);
            }
        }, TestContext.Current.CancellationToken);

    public Task<HttpContext> Get(string pathAndQuery, string? token = null) => Send("GET", pathAndQuery, token);

    /// <summary>A request as the MCP service sends one: <paramref name="token"/> in the
    /// <c>Authorization</c> header, no cookie and no <c>Origin</c>, with <paramref name="json"/> as
    /// the body of a method that has one, an empty JSON object when not given.</summary>
    public Task<HttpContext> AsAgent(string method, string pathAndQuery, string token, string json = "{}") =>
        Server.SendAsync(context =>
        {
            context.Request.Method = method;
            var query = pathAndQuery.IndexOf('?', StringComparison.Ordinal);
            context.Request.Path = query < 0 ? pathAndQuery : pathAndQuery[..query];
            context.Request.QueryString = new QueryString(query < 0 ? "" : pathAndQuery[query..]);
            context.Request.Headers.Authorization = $"Bearer {token}";
            if (method is not ("GET" or "DELETE"))
            {
                var body = Encoding.UTF8.GetBytes(json);
                context.Request.ContentType = "application/json";
                context.Request.ContentLength = body.Length;
                context.Request.Body = new MemoryStream(body);
                context.Features.Set<IHttpRequestBodyDetectionFeature>(HasBody.Instance);
            }
        }, TestContext.Current.CancellationToken);

    /// <summary>A request with <paramref name="json"/> as its body, from the platform's own
    /// origin, as the page sends a change.</summary>
    /// <param name="aborted">Gives the request up, as a browser leaving the page does, when it is
    /// cancelled; the test's own token when not given.</param>
    public Task<HttpContext> SendJson(string method, string path, string? token, string json, CancellationToken? aborted = null) =>
        Server.SendAsync(context =>
        {
            context.Request.Method = method;
            context.Request.Path = path;
            context.Request.Headers.Origin = "https://platform.test";
            context.Request.ContentType = "application/json";
            var body = Encoding.UTF8.GetBytes(json);
            context.Request.ContentLength = body.Length;
            context.Request.Body = new MemoryStream(body);
            // The test server decides whether a request can have a body before this runs, and a
            // route that binds its body reads it only when it can.
            context.Features.Set<IHttpRequestBodyDetectionFeature>(HasBody.Instance);
            if (token is not null)
            {
                context.Request.Headers.Cookie = $"__Host-access={token}";
            }
        }, aborted ?? TestContext.Current.CancellationToken);

    /// <summary>Says a request has a body, as one sent with JSON does.</summary>
    private sealed class HasBody : IHttpRequestBodyDetectionFeature
    {
        public static readonly HasBody Instance = new();

        public bool CanHaveBody => true;
    }

    /// <summary>The app's services, for a test that checks what a route did to one of them.</summary>
    public IServiceProvider Services => _app.Services;

    /// <summary>The answer to an action, once the project's read it asked for is done. A route that
    /// acted answers as soon as GitHub has and does not wait for that read, so a test that then
    /// looks at what is stored waits for it here.</summary>
    public async Task<HttpContext> AndRead(Task<HttpContext> sent, Guid project)
    {
        var answer = await sent;
        await Services.GetRequiredService<DevFlow.Reading.ProjectRefresher>().Settled(project).WaitAsync(TestContext.Current.CancellationToken);
        return answer;
    }

    public static async Task<string> Body(HttpContext context) =>
        await new StreamReader(context.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        await _database.DisposeAsync();
        _core.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }
}