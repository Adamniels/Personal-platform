using System.Net;
using System.Text.Json.Nodes;

using DevFlow.CodeHost;

namespace DevFlow.Tests.GitHub;

/// <summary>
/// GitHub Actions through the adapter, against GitHub's documented form and the answer recorded in
/// contracts/github/workflow-runs.json: a commit's workflow runs are
/// <c>GET /repos/{owner}/{repo}/actions/runs?head_sha={sha}</c>, and running a run's failed jobs
/// again <c>POST /repos/{owner}/{repo}/actions/runs/{run_id}/rerun-failed-jobs</c>, both with a
/// <see cref="WritePurpose.RerunCi"/> key, <c>actions: write</c> and <c>metadata: read</c> alone,
/// never the read key; the key itself is AppWriteTokenTests', and the grant
/// InstallationGrantTests'. See "GitHub" in devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class GitHubActionsTests
{
    private const string Repo = "/repos/Adamniels/Personal-platform";

    /// <summary>The commit the recorded runs are on.</summary>
    private const string Commit = "25702b070601b488642d75b66df411891a1ba11e";

    private static CancellationToken Ct => GitHubHost.Ct;

    private static readonly JsonObject RerunPermissions = new() { ["actions"] = "write", ["metadata"] = "read" };

    private static HttpResponseMessage Message(HttpStatusCode status, string message) =>
        StubGitHub.Json(new JsonObject { ["message"] = message, ["documentation_url"] = "https://docs.github.com/rest" }.ToJsonString(), status);

    /// <summary>The recorded answer, its one run changed to <paramref name="id"/> and
    /// <paramref name="attempt"/>, in progress, as a second page would hold another run.</summary>
    private static string SecondPage(long id, int attempt)
    {
        var page = Fixture.Node("workflow-runs.json").AsObject();
        var run = page["workflow_runs"]![0]!.AsObject();
        run["id"] = id;
        run["name"] = "Release";
        run["status"] = "in_progress";
        run["conclusion"] = null;
        run["run_attempt"] = attempt;
        return page.ToJsonString();
    }

    [Fact]
    public async Task WorkflowRunsAreReadForACommit()
    {
        using var host = new GitHubHost();
        var next = $"https://api.github.com{Repo}/actions/runs?head_sha={Commit}&per_page=100&page=2";
        host.Stub.Answer = request => (request.Path, request.Query.GetValueOrDefault("page")) switch
        {
            ($"{Repo}/actions/runs", null) => Linked(StubGitHub.Json(Fixture.Text("workflow-runs.json")), next),
            ($"{Repo}/actions/runs", "2") => StubGitHub.Json(SecondPage(47097112099, 3)),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        var runs = Results.Value(await host.CodeHost.WorkflowRuns(GitHubHost.User, GitHubHost.Platform, Commit, Ct));

        // The recorded run, field by field, then the second page's.
        var recorded = Fixture.Node("workflow-runs.json")["workflow_runs"]![0]!;
        Assert.Equal(Commit, (string?)recorded["head_sha"]);
        Assert.Equal(
            [
                new WorkflowRun((long)recorded["id"]!, (string)recorded["name"]!, CheckStatus.Completed, CheckConclusion.Failure, (int)recorded["run_attempt"]!),
                new WorkflowRun(47097112099, "Release", CheckStatus.InProgress, null, 3),
            ],
            runs);

        // Both pages read, for the commit, a hundred a page, with the rerun key and never the read
        // token: one key asked for, with Actions alone.
        Assert.Equal(2, host.Stub.Reads.Count);
        var first = host.Stub.Reads[0];
        Assert.Equal(HttpMethod.Get, first.Method);
        Assert.Equal(Commit, first.Query["head_sha"]);
        Assert.Equal("100", first.Query["per_page"]);
        Assert.Equal(next, host.Stub.Reads[1].Uri.AbsoluteUri);
        Assert.All(host.Stub.Reads, read => Assert.Equal($"Bearer {StubGitHub.FixtureToken}", read.Header("Authorization")));
        var key = Assert.Single(host.Stub.TokenRequests);
        Assert.True(JsonNode.DeepEquals(RerunPermissions, JsonNode.Parse(key.Body!)!["permissions"]), key.Body);

        // A page that fails fails the list, and so does one that does not parse.
        host.Stub.Answer = request => request.Query.GetValueOrDefault("page") is null
            ? Linked(StubGitHub.Json(Fixture.Text("workflow-runs.json")), next)
            : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        Assert.IsType<CodeHostResult<IReadOnlyList<WorkflowRun>>.Unavailable>(await host.CodeHost.WorkflowRuns(GitHubHost.User, GitHubHost.Platform, Commit, Ct));
        host.Stub.Answer = _ => StubGitHub.Json("""{"total_count": 1, "workflow_runs": [{"id": 1, "name": "CI", "status": "exploded", "conclusion": null, "run_attempt": 1}]}""");
        Assert.IsType<CodeHostResult<IReadOnlyList<WorkflowRun>>.Unavailable>(await host.CodeHost.WorkflowRuns(GitHubHost.User, GitHubHost.Platform, Commit, Ct));

        // No key, as before the installation granted Actions: not found, and nothing read.
        var reads = host.Stub.Reads.Count;
        host.Stub.TokenAnswer = _ => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity);
        Assert.IsType<CodeHostResult<IReadOnlyList<WorkflowRun>>.NotFound>(await host.CodeHost.WorkflowRuns(GitHubHost.User, GitHubHost.Platform, Commit, Ct));
        Assert.Equal(reads, host.Stub.Reads.Count);
    }

    private static HttpResponseMessage Linked(HttpResponseMessage page, string next)
    {
        page.Headers.Add("Link", $"<{next}>; rel=\"next\"");
        return page;
    }

    [Fact]
    public async Task RerunFailedJobsPostsWithTheRerunKey()
    {
        using var host = new GitHubHost();
        host.Stub.Answer = request => (request.Method.Method, request.Path) switch
        {
            ("POST", $"{Repo}/actions/runs/47097112054/rerun-failed-jobs") => StubGitHub.Json("{}", HttpStatusCode.Created),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        var rerun = await host.CodeHost.RerunFailedJobs(GitHubHost.User, GitHubHost.Platform, 47097112054, Ct);

        Assert.Equal(new WriteResult<long>.Written(47097112054), rerun);
        var post = Assert.Single(host.Stub.Reads);
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.Equal($"https://api.github.com{Repo}/actions/runs/47097112054/rerun-failed-jobs", post.Uri.AbsoluteUri);
        Assert.Equal($"Bearer {StubGitHub.FixtureToken}", post.Header("Authorization"));
        Assert.Equal("application/vnd.github+json", post.Header("Accept"));
        Assert.Equal("2022-11-28", post.Header("X-GitHub-Api-Version"));

        // The key was asked for the one repository, with Actions to write and metadata to read
        // alone.
        var key = Assert.Single(host.Stub.TokenRequests);
        var body = JsonNode.Parse(key.Body!)!;
        Assert.True(JsonNode.DeepEquals(RerunPermissions, body["permissions"]), key.Body);
        Assert.True(JsonNode.DeepEquals(new JsonArray(GitHubHost.Platform.Id), body["repository_ids"]), key.Body);
        Assert.DoesNotContain(StubGitHub.FixtureToken, string.Join('\n', host.Logs.Lines), StringComparison.Ordinal);

        // GitHub documents no body for the 201, so an empty one is success too.
        host.Stub.Answer = _ => new HttpResponseMessage(HttpStatusCode.Created);
        Assert.Equal(new WriteResult<long>.Written(5), await host.CodeHost.RerunFailedJobs(GitHubHost.User, GitHubHost.Platform, 5, Ct));
    }

    [Fact]
    public async Task ARerunRefusedOrUnansweredIsAFailure()
    {
        using var host = new GitHubHost();

        // 403 and 404, a run the app may not run again or does not see: refused with GitHub's
        // status and words, the write result's not found.
        host.Stub.Answer = _ => Message(HttpStatusCode.Forbidden, "Resource not accessible by integration");
        Assert.Equal(new WriteResult<long>.Refused(403, "Resource not accessible by integration"),
            await host.CodeHost.RerunFailedJobs(GitHubHost.User, GitHubHost.Platform, 1, Ct));
        host.Stub.Answer = _ => Message(HttpStatusCode.NotFound, "Not Found");
        Assert.Equal(new WriteResult<long>.Refused(404, "Not Found"),
            await host.CodeHost.RerunFailedJobs(GitHubHost.User, GitHubHost.Platform, 1, Ct));

        // A 5xx, or no answer: unavailable, since whether it is running is not known.
        foreach (var status in new[] { HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway, HttpStatusCode.ServiceUnavailable })
        {
            host.Stub.Answer = _ => new HttpResponseMessage(status);
            Assert.Equal(new WriteResult<long>.Unavailable(null), await host.CodeHost.RerunFailedJobs(GitHubHost.User, GitHubHost.Platform, 1, Ct));
        }

        host.Stub.Answer = _ => throw new HttpRequestException("the network is down");
        Assert.Equal(new WriteResult<long>.Unavailable(null), await host.CodeHost.RerunFailedJobs(GitHubHost.User, GitHubHost.Platform, 1, Ct));

        // No key: refused as not found when the installation has not granted Actions, or the
        // repository is not in it, with nothing posted; unavailable when GitHub does not answer.
        var reads = host.Stub.Reads.Count;
        foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.UnprocessableEntity })
        {
            host.Stub.TokenAnswer = _ => new HttpResponseMessage(status);
            Assert.Equal(new WriteResult<long>.Refused(404, null), await host.CodeHost.RerunFailedJobs(GitHubHost.User, GitHubHost.Platform, 1, Ct));
        }

        host.Stub.TokenAnswer = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        Assert.Equal(new WriteResult<long>.Unavailable(null), await host.CodeHost.RerunFailedJobs(GitHubHost.User, GitHubHost.Platform, 1, Ct));
        Assert.Equal(reads, host.Stub.Reads.Count);
    }
}