using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

using DevFlow.CodeHost;

using Microsoft.Extensions.Time.Testing;

namespace DevFlow.Tests.GitHub;

/// <summary>
/// Whether a project's installation has granted the app <c>workflows: write</c>, which the switch
/// "Agents may change CI" needs: read as the app, <c>GET /app/installations/{id}</c>, for the
/// project's installation, granted only for <c>"write"</c>, and kept for five minutes; against the
/// fake code host and against the GitHub adapter's request, with GitHub's documented answer in
/// contracts/github/installation.json. Whether it has granted <c>actions: write</c>, which running
/// failed CI again needs, is read from the same read of it, kept the same five minutes. See
/// "Settings" in devflow/README.md.
/// </summary>
public sealed class InstallationGrantTests
{
    private static CancellationToken Ct => GitHubHost.Ct;

    private const string InstallationPath = "/app/installations/41";

    /// <summary>The recorded installation, its <c>workflows</c> permission set to
    /// <paramref name="workflows"/>, or left out when null.</summary>
    private static string Installation(string? workflows)
    {
        var installation = Fixture.Node("installation.json").AsObject();
        var permissions = installation["permissions"]!.AsObject();
        permissions.Remove("workflows");
        if (workflows is not null)
        {
            permissions["workflows"] = workflows;
        }

        return installation.ToJsonString();
    }

    /// <summary>A world whose one installation, 41, has granted <paramref name="workflows"/>.</summary>
    private static FakeWorld Granting(string? workflows) =>
        new([new FakeInstallation(GitHubHost.Platform.Installation, "Adamniels",
            [new FakeRepository(GitHubHost.Platform.Id, "Adamniels", "Personal-platform", [], [], [], [], [])], workflows)]);

    [Fact]
    public async Task ReadsWhetherWorkflowsIsGranted()
    {
        // The fake: granted for write alone, not for read or nothing, not found without the
        // installation, and unavailable when the account says so.
        var fake = new FakeCodeHost(new FakeTimeProvider());
        var user = GitHubHost.User;
        foreach (var (workflows, granted) in new (string?, bool)[] { ("write", true), ("read", false), (null, false) })
        {
            fake.Replace(user, Granting(workflows));
            Assert.Equal(granted, Results.Value(await fake.WorkflowsGranted(user, GitHubHost.Platform, Ct)));
        }

        Assert.IsType<CodeHostResult<bool>.NotFound>(await fake.WorkflowsGranted(user, GitHubHost.Platform with { Installation = 42 }, Ct));

        // A world staging anything else is refused, naming the field.
        Assert.Equal("installations[0].workflows", FakeJson.Check(Granting("admin"))?.Field);
        Assert.Null(FakeJson.Check(Granting("write")));
        fake.Replace(user, Granting("write"));
        fake.SetUnavailable(user, true);
        Assert.IsType<CodeHostResult<bool>.Unavailable>(await fake.WorkflowsGranted(user, GitHubHost.Platform, Ct));

        // GitHub: the same three answers, each read fresh by a host of its own.
        foreach (var (workflows, granted) in new (string?, bool)[] { ("write", true), ("read", false), (null, false) })
        {
            using var host = new GitHubHost();
            host.Stub.Answer = request => request.Path == InstallationPath
                ? StubGitHub.Json(Installation(workflows))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            Assert.Equal(granted, Results.Value(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
        }

        // Read as the app, for the repository's installation, with no installation token asked for.
        using (var host = new GitHubHost())
        {
            host.Stub.Answer = request => request.Path == InstallationPath
                ? StubGitHub.Json(Installation("write"))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            Assert.True(Results.Value(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            var read = Assert.Single(host.Stub.Requests);
            Assert.Equal(HttpMethod.Get, read.Method);
            Assert.Equal($"https://api.github.com{InstallationPath}", read.Uri.AbsoluteUri);
            Assert.Empty(host.Stub.TokenRequests);
            var bearer = read.Header("Authorization")!;
            Assert.StartsWith("Bearer ", bearer, StringComparison.Ordinal);
            var parts = bearer["Bearer ".Length..].Split('.');
            Assert.Equal(3, parts.Length);
            using var publicHalf = RSA.Create();
            publicHalf.ImportParameters(TestApp.Key.ExportParameters(includePrivateParameters: false));
            Assert.True(publicHalf.VerifyData(
                Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"),
                System.Buffers.Text.Base64Url.DecodeFromChars(parts[2]),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1));
            var claims = JsonNode.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(parts[1]))!;
            Assert.Equal(TestApp.ClientId, (string?)claims["iss"]);

            // Kept for five minutes: within them GitHub is not asked again, even when the grant
            // changed there.
            host.Stub.Answer = request => request.Path == InstallationPath
                ? StubGitHub.Json(Installation(null))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            host.Time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
            Assert.True(Results.Value(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            Assert.Single(host.Stub.Requests);

            // Another installation is read on its own.
            await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform with { Installation = 42 }, Ct);
            Assert.Equal("/app/installations/42", host.Stub.Requests[^1].Path);

            // At five minutes, read again.
            host.Time.Advance(TimeSpan.FromSeconds(1));
            Assert.False(Results.Value(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            Assert.Equal(3, host.Stub.Requests.Count);
        }

        // Not found on 404, an installation GitHub does not have; that answer is kept too.
        using (var host = new GitHubHost())
        {
            host.Stub.Answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
            Assert.IsType<CodeHostResult<bool>.NotFound>(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct));
            Assert.IsType<CodeHostResult<bool>.NotFound>(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct));
            Assert.Single(host.Stub.Requests);
        }

        // Unread when GitHub does not answer, or answers what does not parse; never kept, so the
        // next read asks again.
        foreach (var failure in new Func<HttpResponseMessage>[]
        {
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            () => new HttpResponseMessage(HttpStatusCode.Unauthorized),
            () => StubGitHub.Json("{\"id\": 41}"),
            () => StubGitHub.Json("not json"),
        })
        {
            using var host = new GitHubHost();
            host.Stub.Answer = _ => failure();
            Assert.IsType<CodeHostResult<bool>.Unavailable>(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct));
            host.Stub.Answer = request => StubGitHub.Json(Installation("write"));
            Assert.True(Results.Value(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            Assert.Equal(2, host.Stub.Requests.Count);
        }
    }

    [Fact]
    public void TheRecordedInstallationHoldsWhatTheAdapterReads()
    {
        var installation = Fixture.Node("installation.json");
        Assert.Equal(GitHubHost.Platform.Installation, (long)installation["id"]!);
        Assert.Equal("write", (string?)installation["permissions"]!["workflows"]);
    }

    /// <summary>The recorded installation with <c>actions</c> set to <paramref name="actions"/>, or
    /// left out when null.</summary>
    private static string InstallationGranting(string? actions)
    {
        var installation = Fixture.Node("installation.json").AsObject();
        var permissions = installation["permissions"]!.AsObject();
        permissions.Remove("actions");
        if (actions is not null)
        {
            permissions["actions"] = actions;
        }

        return installation.ToJsonString();
    }

    [Fact]
    public async Task ActionsGrantIsReadFromTheInstallation()
    {
        // Granted for write alone, not for read or nothing.
        foreach (var (actions, granted) in new (string?, bool)[] { ("write", true), ("read", false), (null, false) })
        {
            using var host = new GitHubHost();
            host.Stub.Answer = request => request.Path == InstallationPath
                ? StubGitHub.Json(InstallationGranting(actions))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            Assert.Equal(granted, Results.Value(await host.CodeHost.ActionsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
        }

        // The recorded installation grants Actions to write.
        Assert.Equal("write", (string?)Fixture.Node("installation.json")["permissions"]!["actions"]);

        // One read of the installation serves both grants for five minutes, whichever is asked
        // first.
        using (var host = new GitHubHost())
        {
            host.Stub.Answer = request => request.Path == InstallationPath
                ? StubGitHub.Json(Fixture.Text("installation.json"))
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            Assert.True(Results.Value(await host.CodeHost.ActionsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            Assert.True(Results.Value(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            host.Time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
            Assert.True(Results.Value(await host.CodeHost.ActionsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            var read = Assert.Single(host.Stub.Requests);
            Assert.Equal(HttpMethod.Get, read.Method);
            Assert.Equal(InstallationPath, read.Path);
            Assert.Empty(host.Stub.TokenRequests);

            // At five minutes, read again, once for both.
            host.Stub.Answer = request => StubGitHub.Json(InstallationGranting("read"));
            host.Time.Advance(TimeSpan.FromSeconds(1));
            Assert.True(Results.Value(await host.CodeHost.WorkflowsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            Assert.False(Results.Value(await host.CodeHost.ActionsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
            Assert.Equal(2, host.Stub.Requests.Count);
        }

        // Not found for an installation GitHub does not have.
        using (var host = new GitHubHost())
        {
            host.Stub.Answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
            Assert.IsType<CodeHostResult<bool>.NotFound>(await host.CodeHost.ActionsGranted(GitHubHost.User, GitHubHost.Platform, Ct));
        }

        // Unavailable when GitHub does not answer, or answers without permissions; never kept.
        foreach (var failure in new Func<HttpResponseMessage>[]
        {
            () => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            () => throw new HttpRequestException("the network is down"),
            () => StubGitHub.Json("{\"id\": 41}"),
        })
        {
            using var host = new GitHubHost();
            host.Stub.Answer = _ => failure();
            Assert.IsType<CodeHostResult<bool>.Unavailable>(await host.CodeHost.ActionsGranted(GitHubHost.User, GitHubHost.Platform, Ct));
            host.Stub.Answer = _ => StubGitHub.Json(Fixture.Text("installation.json"));
            Assert.True(Results.Value(await host.CodeHost.ActionsGranted(GitHubHost.User, GitHubHost.Platform, Ct)));
        }
    }
}