using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using NSec.Cryptography;

using PlatformAuth;

using PlatformData;

using Review.Brain;
using Review.Settings;
using Review.Tests.Brain;

namespace Review.Tests;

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
    public const string AgentKid = "review-test-agent";

    /// <summary>The agent key id the tests' agent tokens carry, one the owner, <see cref="Sub"/>,
    /// would have made.</summary>
    public const string AgentKeyId = "01900000-0000-7000-8000-0000000000a1";

    /// <summary>A signing key of the tests' own, for agent tokens at every level: the committed
    /// fixture is one token at one level, and the core's private key is not committed.</summary>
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
/// Review on a <see cref="TestServer"/>, over a build folder of its own holding an index.html and
/// one asset, a key cache over <see cref="StubCore"/>, and a clock fixed at the fixture token's
/// <c>iat</c> unless a test moves it, so the committed token is valid. A test that calls a route
/// using the database hands it a door over a database of its own, see <see cref="Api"/>.
/// </summary>
internal sealed class Harness : IAsyncDisposable
{
    public const string IndexHtml = "<!doctype html><title>Review</title><div id=\"root\"></div>\n";
    public const string Asset = "console.log(\"review\");\n";
    public const string AssetName = "index-abc123.js";

    private readonly StubCore _core;
    private readonly WebApplication _app;
    private readonly UserDb _database;
    private readonly string _webRoot;

    private Harness(WebApplication app, StubCore core, UserDb database, string webRoot, FakeTimeProvider clock)
    {
        _app = app;
        _core = core;
        _database = database;
        _webRoot = webRoot;
        Clock = clock;
    }

    public TestServer Server => _app.GetTestServer();

    /// <summary>What sends grades to the brain, for a test to wait on.</summary>
    internal GradeSender Sender => _app.Services.GetRequiredService<GradeSender>();

    /// <summary>The app's clock, which a test may move, within the token's half hour.</summary>
    public FakeTimeProvider Clock { get; }

    /// <summary>The smallest environment the settings load from: the one required setting, the
    /// app's database URL, which nothing here connects to.</summary>
    public static readonly IReadOnlyDictionary<string, string> MinimalEnvironment = new Dictionary<string, string>
    {
        ["REVIEW_APP_DATABASE_URL"] = "postgres://review_app:secret-a1b2@127.0.0.1:5432/review",
    };

    public static ReviewSettings Defaults => ReviewSettings.Load(name => MinimalEnvironment.GetValueOrDefault(name));

    /// <summary>A folder shaped like web/dist, removed with the harness.</summary>
    private static string MakeBuild()
    {
        var root = Directory.CreateTempSubdirectory("review-web-").FullName;
        Directory.CreateDirectory(System.IO.Path.Combine(root, "assets"));
        File.WriteAllText(System.IO.Path.Combine(root, "index.html"), IndexHtml);
        File.WriteAllText(System.IO.Path.Combine(root, "assets", AssetName), Asset);
        return root;
    }

    /// <param name="database">The door the app uses, disposed with the harness. Without one it is
    /// never opened: the test takes no database, and no route it calls uses one.</param>
    /// <param name="brain">The brain grades are sent to. Without one it is a brain that never
    /// answers in time, <see cref="FakeBrain.Down"/>, so no test reaches a real brain and no grade
    /// is marked sent behind a test's back.</param>
    public static async Task<Harness> Start(ReviewSettings? settings = null, long? clockAt = null, UserDb? database = null, IBrain? brain = null)
    {
        var webRoot = MakeBuild();
        var time = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(clockAt ?? Contract.IssuedAt));
        var core = new StubCore();
        settings ??= Defaults;
        database ??= UserDb.Unopened(ReviewSettings.Service, settings.AppDatabase);
        var app = ReviewApp.Build(settings, database, webRoot, builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<TimeProvider>(time);
            // Registered first, so AddPlatformAuth keeps it rather than reaching a real core.
            builder.Services.AddSingleton(core.Cache(time));
            // Registered first, so AddBrain keeps it rather than the adapter.
            builder.Services.AddSingleton(brain ?? FakeBrain.Down());
        });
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