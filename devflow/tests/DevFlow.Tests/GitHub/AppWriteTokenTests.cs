using System.Net;
using System.Reflection;
using System.Text.Json.Nodes;

using DevFlow.CodeHost;
using DevFlow.CodeHost.GitHub;

namespace DevFlow.Tests.GitHub;

/// <summary>
/// The keys the app makes for its own writes, <see cref="AppWriteToken"/>: made only by a code
/// host's issuer, each asked for with exactly its purpose's permissions on the one repository, and
/// none but <see cref="WritePurpose.PushCi"/> and <see cref="WritePurpose.MergeCi"/> naming
/// <c>workflows</c>, the bring in alone taking the second. The request body's test is
/// what keeps each key narrow by construction. See "The program's own writes" in devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class AppWriteTokenTests
{
    private static CancellationToken Ct => GitHubHost.Ct;

    /// <summary>Every purpose and exactly what its key asks for. A purpose added to the enum and
    /// not here fails <see cref="EachPurposeAsksForExactlyItsPermissions"/>.</summary>
    private static readonly Dictionary<WritePurpose, JsonObject> Expected = new()
    {
        [WritePurpose.Push] = new() { ["contents"] = "write", ["metadata"] = "read" },
        [WritePurpose.PushCi] = new() { ["contents"] = "write", ["workflows"] = "write", ["metadata"] = "read" },
        [WritePurpose.Post] = new() { ["issues"] = "write", ["pull_requests"] = "write", ["metadata"] = "read" },
        [WritePurpose.Merge] = new() { ["contents"] = "write", ["pull_requests"] = "read", ["metadata"] = "read" },
        [WritePurpose.MergeCi] = new() { ["contents"] = "write", ["workflows"] = "write", ["metadata"] = "read" },
        [WritePurpose.Fetch] = new() { ["contents"] = "read", ["metadata"] = "read" },
        [WritePurpose.RerunCi] = new() { ["actions"] = "write", ["metadata"] = "read" },
    };

    [Fact]
    public void OnlyTheIssuerMakesOne()
    {
        // One constructor, internal, so nothing outside the service can make a key; read from the
        // compiled code, a target typed new() included, the only code calling it is each code
        // host's issuer: GitHub's installation tokens, and the fake, which issues its own.
        var constructor = Assert.Single(typeof(AppWriteToken).GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
        Assert.True(constructor.IsAssembly);
        Assert.Empty(typeof(AppWriteToken).GetConstructors());
        Assert.DoesNotContain(typeof(AppWriteToken).GetMethods(BindingFlags.Public | BindingFlags.Static), method => method.Name is "op_Implicit" or "op_Explicit");

        var makers = IlScan.MethodsCalling(typeof(AppWriteToken).Assembly, [constructor])
            .Select(method => IlScan.Outermost(method.DeclaringType!))
            .Distinct()
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .ToList();
        Assert.Equal([typeof(FakeCodeHost), typeof(InstallationTokens)], makers);
    }

    [Fact]
    public async Task EachPurposeAsksForExactlyItsPermissions()
    {
        Assert.Equal(Enum.GetValues<WritePurpose>().Order(), Expected.Keys.Order());
        foreach (var (purpose, permissions) in Expected)
        {
            using var host = new GitHubHost();

            var token = Results.Value(await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, purpose, Ct));

            var request = Assert.Single(host.Stub.TokenRequests);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.github.com/app/installations/41/access_tokens", request.Uri.AbsoluteUri);
            var body = JsonNode.Parse(request.Body!)!.AsObject();
            Assert.Equal(["permissions", "repository_ids"], body.Select(field => field.Key).Order(StringComparer.Ordinal));
            Assert.True(JsonNode.DeepEquals(permissions, body["permissions"]), $"{purpose}: {body["permissions"]!.ToJsonString()}");
            Assert.True(JsonNode.DeepEquals(new JsonArray(GitHubHost.Platform.Id), body["repository_ids"]), body["repository_ids"]!.ToJsonString());

            // The key GitHub gave, for that purpose and repository, until GitHub's expiry.
            Assert.Equal(StubGitHub.FixtureToken, token.Value);
            Assert.Equal(purpose, token.Purpose);
            Assert.Equal(GitHubHost.Platform, token.Repository);
            Assert.Equal(host.Time.GetUtcNow().AddHours(1), token.ExpiresAt);
            Assert.DoesNotContain(StubGitHub.FixtureToken, token.ToString(), StringComparison.Ordinal);
            Assert.Empty(host.Stub.Reads);
        }
    }

    [Fact]
    public async Task OnlyTheBringInAndAConflictsPushAskForWorkflowsBeyondPushCi()
    {
        using var host = new GitHubHost();

        // Every key Dev flow can ask for, the read one with them.
        foreach (var purpose in Enum.GetValues<WritePurpose>())
        {
            Results.Value(await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, purpose, Ct));
        }

        await host.CodeHost.PullRequest(GitHubHost.User, GitHubHost.Platform, 1, Ct);

        Assert.Equal(Enum.GetValues<WritePurpose>().Length + 1, host.Stub.TokenRequests.Count);
        var asking = host.Stub.TokenRequests
            .Select(request => JsonNode.Parse(request.Body!)!.AsObject())
            .Where(body => body.ToJsonString().Contains("workflow", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Two requests name it, PushCi's, a conflict's push among the runs it serves, and MergeCi's:
        // each asks exactly contents and workflows to write with metadata to read, for the one
        // repository, and MergeCi nothing of pull requests, since a bring in merges no pull request.
        // The two differ in which write takes them, below.
        Assert.Equal(2, asking.Count);
        Assert.True(JsonNode.DeepEquals(Expected[WritePurpose.PushCi], Expected[WritePurpose.MergeCi]));
        Assert.All(asking, body =>
        {
            Assert.True(JsonNode.DeepEquals(Expected[WritePurpose.MergeCi], body["permissions"]), body["permissions"]!.ToJsonString());
            Assert.True(JsonNode.DeepEquals(new JsonArray(GitHubHost.Platform.Id), body["repository_ids"]), body["repository_ids"]!.ToJsonString());
        });
        Assert.All(Expected.Where(pair => pair.Key is not WritePurpose.PushCi and not WritePurpose.MergeCi), pair => Assert.False(pair.Value.ContainsKey("workflows"), pair.Key.ToString()));

        // Only the bring in takes a MergeCi key: merging a pull request, pushing and posting refuse it
        // before GitHub is asked, so it can never merge a card's work into its base.
        host.Stub.Answer = _ => new HttpResponseMessage(HttpStatusCode.NoContent);
        var mergeCi = Results.Value(await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, WritePurpose.MergeCi, Ct));
        var reads = host.Stub.Reads.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => host.CodeHost.MergeAsApp(GitHubHost.User, mergeCi, GitHubHost.Platform, 1, new string('a', 40), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => host.CodeHost.MakeBranch(GitHubHost.User, mergeCi, GitHubHost.Platform, "a-branch", "main", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => host.CodeHost.CommentOnIssue(GitHubHost.User, mergeCi, GitHubHost.Platform, 1, "said", Ct));
        Assert.Equal(reads, host.Stub.Reads.Count);
        Assert.IsType<BringInResult.NothingToBringIn>(await host.CodeHost.BringIn(GitHubHost.User, mergeCi, GitHubHost.Platform, "feature-1", "main", "Bring main in", Ct));
        Assert.Equal(reads + 1, host.Stub.Reads.Count);
    }

    [Fact]
    public async Task AWriteKeyIsNeverKeptNorUsedToRead()
    {
        using var host = new GitHubHost();

        // A read keeps its read token; a write key is asked for anew each time, and never from
        // the kept read token.
        await host.CodeHost.PullRequest(GitHubHost.User, GitHubHost.Platform, 1, Ct);
        var first = Results.Value(await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, WritePurpose.Push, Ct));
        var second = Results.Value(await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, WritePurpose.Push, Ct));
        await host.CodeHost.PullRequest(GitHubHost.User, GitHubHost.Platform, 2, Ct);

        Assert.NotSame(first, second);
        Assert.Equal(3, host.Stub.TokenRequests.Count);
        var permissions = host.Stub.TokenRequests.Select(request => (string)JsonNode.Parse(request.Body!)!["permissions"]!["contents"]!).ToList();
        Assert.Equal(["read", "write", "write"], permissions);
        // The second read used the read token kept from the first, so no write key was kept for it.
        Assert.Equal(2, host.Stub.Reads.Count);
    }

    [Fact]
    public async Task AKeyThatCannotBeHadIsAFailure()
    {
        using var host = new GitHubHost();

        // The installation is gone, the repository is not in it, or it has not granted what the
        // purpose needs, such as Issues at write level before the owner approves it: not found.
        foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.UnprocessableEntity })
        {
            host.Stub.TokenAnswer = _ => new HttpResponseMessage(status);
            Assert.IsType<CodeHostResult<AppWriteToken>.NotFound>(
                await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, WritePurpose.Post, Ct));
        }

        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.InternalServerError })
        {
            host.Stub.TokenAnswer = _ => new HttpResponseMessage(status);
            Assert.Equal(new CodeHostResult<AppWriteToken>.Unavailable(null),
                await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, WritePurpose.Merge, Ct));
        }

        host.Stub.TokenAnswer = _ => StubGitHub.Json("""{"token": 1}""", HttpStatusCode.Created);
        Assert.Equal(new CodeHostResult<AppWriteToken>.Unavailable(null),
            await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, WritePurpose.Push, Ct));

        host.Stub.TokenAnswer = _ =>
        {
            var limited = new HttpResponseMessage(HttpStatusCode.Forbidden);
            limited.Headers.Add("retry-after", "30");
            return limited;
        };
        Assert.Equal(new CodeHostResult<AppWriteToken>.Unavailable(host.Time.GetUtcNow().AddSeconds(30)),
            await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, WritePurpose.Push, Ct));
        Assert.Empty(host.Stub.Reads);
    }

    [Fact]
    public async Task TheRerunKeyAsksForActionsAlone()
    {
        using var host = new GitHubHost();

        var key = Results.Value(await host.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, WritePurpose.RerunCi, Ct));
        await host.CodeHost.PullRequest(GitHubHost.User, GitHubHost.Platform, 1, Ct);

        Assert.Equal(WritePurpose.RerunCi, key.Purpose);
        Assert.Equal(2, host.Stub.TokenRequests.Count);
        var rerun = JsonNode.Parse(host.Stub.TokenRequests[0].Body!)!;
        Assert.True(JsonNode.DeepEquals(Expected[WritePurpose.RerunCi], rerun["permissions"]), rerun.ToJsonString());

        // The read key asks for no Actions, so an installation that has not granted it still reads.
        var read = JsonNode.Parse(host.Stub.TokenRequests[1].Body!)!;
        Assert.False(read["permissions"]!.AsObject().ContainsKey("actions"), read.ToJsonString());

        // No other purpose asks for it.
        foreach (var purpose in Enum.GetValues<WritePurpose>().Where(purpose => purpose != WritePurpose.RerunCi))
        {
            using var other = new GitHubHost();
            Results.Value(await other.CodeHost.ForWrite(GitHubHost.User, GitHubHost.Platform, purpose, Ct));
            Assert.False(JsonNode.Parse(Assert.Single(other.Stub.TokenRequests).Body!)!["permissions"]!.AsObject().ContainsKey("actions"), purpose.ToString());
        }
    }
}