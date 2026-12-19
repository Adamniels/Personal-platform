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

    /// <summary>Where the stub sends a log on to, GitHub's storage as its documentation shows it,
    /// signed in the address itself.</summary>
    private static string Storage(long job) =>
        $"https://productionresultssa1.blob.core.windows.net/actions-results/{job}/logs/job-logs.txt?sv=2025-01-05&sig=made-up";

    /// <summary>The recorded runs, the recorded one failed, with <paramref name="more"/>, each an id,
    /// a conclusion and an attempt, on the same page.</summary>
    private static string Runs(params (long Id, string Conclusion, int Attempt)[] more)
    {
        var page = Fixture.Node("workflow-runs.json").AsObject();
        var runs = page["workflow_runs"]!.AsArray();
        foreach (var (id, conclusion, attempt) in more)
        {
            var run = runs[0]!.DeepClone().AsObject();
            run["id"] = id;
            run["conclusion"] = conclusion;
            run["run_attempt"] = attempt;
            runs.Add(run);
        }

        return page.ToJsonString();
    }

    /// <summary>A page of jobs, each an id, a name and a conclusion, of the run
    /// <paramref name="run"/>, in the shape of the recorded jobs.</summary>
    private static string Jobs(long run, params (long Id, string Name, string? Conclusion)[] jobs)
    {
        var page = Fixture.Node("workflow-jobs.json").AsObject();
        var template = page["jobs"]![1]!;
        page["jobs"] = new JsonArray([.. jobs.Select(job =>
        {
            var each = template.DeepClone().AsObject();
            each["id"] = job.Id;
            each["run_id"] = run;
            each["name"] = job.Name;
            each["conclusion"] = job.Conclusion;
            each["html_url"] = $"https://github.com/Adamniels/Personal-platform/actions/runs/{run}/job/{job.Id}";
            return (JsonNode)each;
        })]);
        page["total_count"] = jobs.Length;
        return page.ToJsonString();
    }

    /// <summary>A redirect to <paramref name="location"/>, as GitHub answers a job's log.</summary>
    private static HttpResponseMessage Redirect(string location)
    {
        var answer = new HttpResponseMessage(HttpStatusCode.Found);
        answer.Headers.Location = new Uri(location);
        return answer;
    }

    /// <summary>The job whose log the stub is asked for at <paramref name="read"/>, on GitHub's API
    /// or its storage, or null for another address.</summary>
    private static long? LogOf(Received read, string host)
    {
        var path = read.Path;
        if (read.Uri.Host != host)
        {
            return null;
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return host == "api.github.com" && path.StartsWith($"{Repo}/actions/jobs/", StringComparison.Ordinal) && path.EndsWith("/logs", StringComparison.Ordinal)
            ? long.Parse(parts[^2], System.Globalization.CultureInfo.InvariantCulture)
            : host != "api.github.com" && parts.Length > 2 ? long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    private const string StorageHost = "productionresultssa1.blob.core.windows.net";

    /// <summary>GitHub with the runs <paramref name="runs"/> on the commit, the jobs
    /// <paramref name="jobs"/> answers for a run, and every log sent on to storage, where
    /// <paramref name="log"/> is its text.</summary>
    private static Func<Received, HttpResponseMessage> Answers(string runs, Func<long, string?> jobs, Func<long, string> log) => request =>
    {
        if (request.Uri.Host == "api.github.com" && request.Path == $"{Repo}/actions/runs")
        {
            return StubGitHub.Json(runs);
        }

        if (request.Uri.Host == "api.github.com" && request.Path.StartsWith($"{Repo}/actions/runs/", StringComparison.Ordinal) && request.Path.EndsWith("/jobs", StringComparison.Ordinal)
            && jobs(long.Parse(request.Path.Split('/')[^2], System.Globalization.CultureInfo.InvariantCulture)) is { } page)
        {
            return StubGitHub.Json(page);
        }

        if (LogOf(request, "api.github.com") is { } asked)
        {
            return Redirect(Storage(asked));
        }

        if (LogOf(request, StorageHost) is { } fetched)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(log(fetched)) };
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    };

    [Fact]
    public async Task TheFailedJobsOfAHeadAreRead()
    {
        using var host = new GitHubHost();
        const long recorded = 47097112054;
        host.Stub.Answer = Answers(
            Runs((47097112070, "timed_out", 2), (47097112080, "success", 1)),
            run => run switch
            {
                // The recorded jobs: one passed, and two failed, ci-ok, which judges the others,
                // among them.
                recorded => Fixture.Text("workflow-jobs.json"),
                47097112070 => Jobs(47097112070, (9001, "e2e", "timed_out"), (9002, "web", "success"), (9003, "lint", "cancelled")),
                _ => null,
            },
            job => $"2026-12-06T09:14:02.1234567Z the log of {job}\n");

        var jobs = Results.Value(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));

        // The failed and timed out jobs of each failed run, the runs by id, each with its name, its
        // address on GitHub and its log as it was read.
        Assert.Equal(
            [
                new FailedJob(136551301180, "dotnet (devflow)", new Uri("https://github.com/Adamniels/Personal-platform/actions/runs/47097112054/job/136551301180"), "2026-12-06T09:14:02.1234567Z the log of 136551301180\n"),
                new FailedJob(136551355002, "ci-ok", new Uri("https://github.com/Adamniels/Personal-platform/actions/runs/47097112054/job/136551355002"), "2026-12-06T09:14:02.1234567Z the log of 136551355002\n"),
                new FailedJob(9001, "e2e", new Uri("https://github.com/Adamniels/Personal-platform/actions/runs/47097112070/job/9001"), "2026-12-06T09:14:02.1234567Z the log of 9001\n"),
            ],
            jobs);

        // The jobs of the failed runs alone, their latest attempt's, a hundred a page; and the logs
        // of the failed jobs alone, all with the rerun key, asked for once.
        var reads = host.Stub.Reads;
        var listed = reads.Where(read => read.Path.EndsWith("/jobs", StringComparison.Ordinal)).ToList();
        Assert.Equal([$"{Repo}/actions/runs/{recorded}/jobs", $"{Repo}/actions/runs/47097112070/jobs"], listed.Select(read => read.Path));
        Assert.All(listed, read => Assert.Equal(("latest", "100"), (read.Query["filter"], read.Query["per_page"])));
        Assert.Equal([136551301180L, 136551355002L, 9001L], reads.Select(read => LogOf(read, "api.github.com")).OfType<long>());
        Assert.All(reads.Where(read => read.Uri.Host == "api.github.com"), read => Assert.Equal($"Bearer {StubGitHub.FixtureToken}", read.Header("Authorization")));
        var key = Assert.Single(host.Stub.TokenRequests);
        Assert.True(JsonNode.DeepEquals(RerunPermissions, JsonNode.Parse(key.Body!)!["permissions"]), key.Body);

        // A commit with no failed run has no failed jobs, and nothing is listed.
        host.Stub.Answer = Answers(Fixture.Text("workflow-runs.json").Replace("\"failure\"", "\"success\"", StringComparison.Ordinal), _ => null, _ => "");
        Assert.Empty(Results.Value(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct)));

        // A list that fails, or a log, fails the whole; a log GitHub no longer has is empty.
        host.Stub.Answer = Answers(Runs(), _ => null, _ => "");
        Assert.IsType<CodeHostResult<IReadOnlyList<FailedJob>>.NotFound>(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));
        var gone = Answers(Runs(), _ => Fixture.Text("workflow-jobs.json"), _ => "");
        host.Stub.Answer = request => LogOf(request, "api.github.com") is not null ? new HttpResponseMessage(HttpStatusCode.Gone) : gone(request);
        Assert.All(Results.Value(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct)), job => Assert.Equal("", job.Log));
        host.Stub.Answer = request => LogOf(request, StorageHost) is not null ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : gone(request);
        Assert.IsType<CodeHostResult<IReadOnlyList<FailedJob>>.Unavailable>(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));
        host.Stub.Answer = request => LogOf(request, "api.github.com") is not null ? throw new HttpRequestException("the network is down") : gone(request);
        Assert.IsType<CodeHostResult<IReadOnlyList<FailedJob>>.Unavailable>(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));

        // No key: not found, and nothing read.
        var before = host.Stub.Reads.Count;
        host.Stub.TokenAnswer = _ => new HttpResponseMessage(HttpStatusCode.UnprocessableEntity);
        Assert.IsType<CodeHostResult<IReadOnlyList<FailedJob>>.NotFound>(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));
        Assert.Equal(before, host.Stub.Reads.Count);
    }

    [Fact]
    public async Task ALogIsFetchedWithoutTheKey()
    {
        using var host = new GitHubHost();
        var answers = Answers(Runs(), _ => Fixture.Text("workflow-jobs.json"), job => $"the log of {job}\n");
        host.Stub.Answer = answers;

        Assert.Equal(2, Results.Value(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct)).Count);

        // GitHub's API is asked with the key; the address it sends the reader on to with nothing but
        // the address: no key, and no header at all, so nothing says whose log it is.
        var asked = host.Stub.Reads.Where(read => LogOf(read, "api.github.com") is not null).ToList();
        Assert.Equal(2, asked.Count);
        Assert.All(asked, read => Assert.Equal($"Bearer {StubGitHub.FixtureToken}", read.Header("Authorization")));
        var fetched = host.Stub.Reads.Where(read => read.Uri.Host == StorageHost).ToList();
        Assert.Equal([Storage(136551301180), Storage(136551355002)], fetched.Select(read => read.Uri.OriginalString));
        Assert.All(fetched, read => Assert.Empty(read.Headers));

        // An address that is not https is not followed, nor is a second redirect, nor one with no
        // address: the read is unavailable.
        foreach (var location in new[] { "http://productionresultssa1.blob.core.windows.net/actions-results/1/logs/job-logs.txt", "ftp://example.com/log" })
        {
            var reads = host.Stub.Reads.Count;
            host.Stub.Answer = request => LogOf(request, "api.github.com") is not null ? Redirect(location) : answers(request);
            Assert.IsType<CodeHostResult<IReadOnlyList<FailedJob>>.Unavailable>(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));
            Assert.DoesNotContain(host.Stub.Reads.Skip(reads), read => read.Uri.Scheme != Uri.UriSchemeHttps);
        }

        var before = host.Stub.Reads.Count;
        host.Stub.Answer = request => LogOf(request, StorageHost) is not null ? Redirect("https://example.com/elsewhere/1/2/3") : answers(request);
        Assert.IsType<CodeHostResult<IReadOnlyList<FailedJob>>.Unavailable>(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));
        Assert.DoesNotContain(host.Stub.Reads.Skip(before), read => read.Uri.Host == "example.com");
        host.Stub.Answer = request => LogOf(request, "api.github.com") is not null ? new HttpResponseMessage(HttpStatusCode.Found) : answers(request);
        Assert.IsType<CodeHostResult<IReadOnlyList<FailedJob>>.Unavailable>(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));
        Assert.DoesNotContain(StubGitHub.FixtureToken, string.Join('\n', host.Logs.Lines), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALongLogIsCut()
    {
        using var host = new GitHubHost();

        // Over five MB of numbered lines, the last ones what matter.
        var lines = Enumerable.Range(1, 400_000).Select(i => $"2026-12-06T09:14:02.1234567Z line {i}").ToList();
        var log = string.Join('\n', lines) + "\n";
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(log) > FailedJob.MostLogBytes);

        // Twelve failed jobs on the run.
        var twelve = Enumerable.Range(1, 12).Select(i => ((long)i, $"job {i}", (string?)"failure")).ToArray();
        host.Stub.Answer = Answers(Runs(), run => Jobs(run, twelve), _ => log);

        var jobs = Results.Value(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct));

        // The first ten jobs, and the logs of those alone.
        Assert.Equal(FailedJob.MostJobs, jobs.Count);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => (long)i), jobs.Select(job => job.Id));
        Assert.Equal(10, host.Stub.Reads.Count(read => read.Uri.Host == StorageHost));

        // Each log its last five MB, from its first whole line, to its last.
        var kept = jobs[0].Log;
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(kept) <= FailedJob.MostLogBytes);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(kept) > FailedJob.MostLogBytes - 100);
        Assert.EndsWith("line 400000\n", kept, StringComparison.Ordinal);
        var first = kept.Split('\n')[0];
        Assert.Contains(first, lines);
        Assert.Contains(lines[lines.IndexOf(first) - 1], log, StringComparison.Ordinal);
        Assert.DoesNotContain(lines[lines.IndexOf(first) - 1] + "\n", kept, StringComparison.Ordinal);

        // A log within the limit is read whole.
        host.Stub.Answer = Answers(Runs(), run => Jobs(run, twelve[0]), _ => "short\nlog\n");
        Assert.Equal("short\nlog\n", Assert.Single(Results.Value(await host.CodeHost.FailedJobs(GitHubHost.User, GitHubHost.Platform, Commit, Ct))).Log);
    }
}