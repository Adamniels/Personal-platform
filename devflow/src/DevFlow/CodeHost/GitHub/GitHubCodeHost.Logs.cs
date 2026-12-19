using System.Net;

namespace DevFlow.CodeHost.GitHub;

/// <summary>
/// The jobs that failed on a commit's GitHub Actions workflow runs, and their logs, as the app with
/// the same <see cref="WritePurpose.RerunCi"/> key as the other Actions reads. A job's log is not in
/// GitHub's API: asked for there, GitHub answers with a redirect to a short lived address on its
/// storage, signed in itself. The redirect is followed by hand, once, only to an <c>https</c>
/// address, and asked with no key and no header of the client's, through
/// <see cref="LogClientName"/>, which follows no redirect by itself: a client that did would carry
/// the request's headers on. See "The GitHub adapter" in devflow/README.md and "Security decisions
/// and accepted risks" in devflow/docs/devflow-architecture.md.
/// </summary>
public sealed partial class GitHubCodeHost
{
    /// <summary>The name of the <see cref="HttpClient"/> logs are read with: no base address, no
    /// header of its own, and no redirect followed by itself.</summary>
    public const string LogClientName = "github-logs";

    /// <summary>How long a log may take to read whole, the redirect and its body.</summary>
    internal static readonly TimeSpan LogTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The commit's workflow runs, as <see cref="WorkflowRuns"/>; for each that completed
    /// <c>failure</c> or <c>timed_out</c>, by id,
    /// <c>GET /repos/{owner}/{repo}/actions/runs/{run_id}/jobs?filter=latest&amp;per_page=100</c>,
    /// every page, its latest attempt's jobs; and for each of those that concluded <c>failure</c> or
    /// <c>timed_out</c>, the first <see cref="FailedJob.MostJobs"/> in that order,
    /// <c>GET /repos/{owner}/{repo}/actions/jobs/{job_id}/logs</c>, see <see cref="Log"/>. One key
    /// for them all. A read that fails fails the whole, and a log GitHub does not have, <c>404</c>
    /// or <c>410</c>, is empty.
    /// </summary>
    public async Task<CodeHostResult<IReadOnlyList<FailedJob>>> FailedJobs(Guid userId, Repository repository, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(commit);
        var key = await _tokens.ForWrite(repository, WritePurpose.RerunCi, cancellationToken);
        if (key is not CodeHostResult<AppWriteToken>.Found found)
        {
            return Fail<AppWriteToken, IReadOnlyList<FailedJob>>(key);
        }

        if (await Runs(repository, commit, found.Value, cancellationToken) is not CodeHostResult<IReadOnlyList<WorkflowRun>>.Found { Value: var runs })
        {
            return new CodeHostResult<IReadOnlyList<FailedJob>>.Unavailable(RetryAt: null);
        }

        var failed = new List<JobAnswer>();
        foreach (var run in runs.Where(run => run is { Status: CheckStatus.Completed, Conclusion: CheckConclusion.Failure or CheckConclusion.TimedOut }).OrderBy(run => run.Id))
        {
            var jobs = await List<JobsAnswer, JobAnswer>(
                Invariant($"{Repo(repository)}/actions/runs/{run.Id}/jobs?filter=latest&per_page=100"),
                page => page.Jobs,
                WithKey(found.Value, cancellationToken));
            if (jobs is not CodeHostResult<IReadOnlyList<JobAnswer>>.Found { Value: var listed })
            {
                return Fail<IReadOnlyList<JobAnswer>, IReadOnlyList<FailedJob>>(jobs);
            }

            failed.AddRange(listed.Where(job => job.Conclusion is "failure" or "timed_out"));
        }

        var read = new List<FailedJob>();
        foreach (var job in failed.Take(FailedJob.MostJobs))
        {
            var log = await Log(repository, job.Id, found.Value, cancellationToken);
            if (log is not CodeHostResult<string>.Found { Value: var text })
            {
                return Fail<string, IReadOnlyList<FailedJob>>(log);
            }

            read.Add(new FailedJob(job.Id, job.Name, job.HtmlUrl, text));
        }

        return new CodeHostResult<IReadOnlyList<FailedJob>>.Found(read);
    }

    /// <summary>
    /// A job's log: asked of GitHub's API with the key, its redirect's <c>Location</c> asked with
    /// nothing but the address, once, when it is an absolute <c>https</c> address; anything else,
    /// a second redirect among it, is unavailable. Its last <see cref="FailedJob.MostLogBytes"/>
    /// are kept as it is read, so a long log takes no more memory than that. Empty when GitHub has
    /// no log, <c>404</c> or <c>410</c>, as for a job whose logs have expired; unavailable when the
    /// read fails or takes longer than <see cref="LogTimeout"/>.
    /// </summary>
    private async Task<CodeHostResult<string>> Log(Repository repository, long job, AppWriteToken key, CancellationToken cancellationToken)
    {
        key.Require(WritePurpose.RerunCi, repository);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(LogTimeout);
        var client = _factory.CreateClient(LogClientName);
        try
        {
            using var ask = GitHubHttp.Request(HttpMethod.Get, Address(Invariant($"{Repo(repository)}/actions/jobs/{job}/logs")), GitHubHttp.JsonMediaType);
            ask.Headers.Authorization = new("Bearer", key.Value);
            ask.Headers.UserAgent.Add(new(GitHubHttp.UserAgent, productVersion: null));
            ask.Headers.Add("X-GitHub-Api-Version", GitHubHttp.ApiVersion);
            using var answer = await client.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return new CodeHostResult<string>.Found("");
            }

            if (answer.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.MovedPermanently or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
            {
                return answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                    ? new CodeHostResult<string>.Unavailable(GitHubHttp.RetryAt(answer.Headers, _time.GetUtcNow()))
                    : new CodeHostResult<string>.Unavailable(RetryAt: null);
            }

            if (answer.Headers.Location is not { IsAbsoluteUri: true } location || location.Scheme != Uri.UriSchemeHttps)
            {
                return new CodeHostResult<string>.Unavailable(RetryAt: null);
            }

            // Nothing but the address: no key, and no header that says whose log it is.
            using var fetch = new HttpRequestMessage(HttpMethod.Get, location);
            using var log = await client.SendAsync(fetch, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (log.StatusCode != HttpStatusCode.OK)
            {
                return new CodeHostResult<string>.Unavailable(RetryAt: null);
            }

            await using var body = await log.Content.ReadAsStreamAsync(timeout.Token);
            return new CodeHostResult<string>.Found(await Tail(body, timeout.Token));
        }
        catch (HttpRequestException)
        {
            return new CodeHostResult<string>.Unavailable(RetryAt: null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The log's own time, not the caller.
            return new CodeHostResult<string>.Unavailable(RetryAt: null);
        }
    }

    /// <summary>The last <see cref="FailedJob.MostLogBytes"/> of <paramref name="body"/>, read
    /// through, kept in a ring of that size, as <see cref="FailedJob.Text"/> makes them text.</summary>
    internal static async Task<string> Tail(Stream body, CancellationToken cancellationToken)
    {
        var ring = new byte[FailedJob.MostLogBytes];
        long total = 0;
        var chunk = new byte[81_920];
        int count;
        while ((count = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            for (var done = 0; done < count;)
            {
                var at = (int)(total % ring.Length);
                var take = Math.Min(count - done, ring.Length - at);
                Array.Copy(chunk, done, ring, at, take);
                done += take;
                total += take;
            }
        }

        if (total <= ring.Length)
        {
            return FailedJob.Text(ring.AsSpan(0, (int)total), cut: false);
        }

        var start = (int)(total % ring.Length);
        var ordered = new byte[ring.Length];
        Array.Copy(ring, start, ordered, 0, ring.Length - start);
        Array.Copy(ring, 0, ordered, ring.Length - start, start);
        return FailedJob.Text(ordered, cut: true);
    }

    /// <summary>A page of a workflow run's jobs, of which only the jobs are read.</summary>
    private sealed record JobsAnswer(IReadOnlyList<JobAnswer> Jobs);

    /// <summary>A job as GitHub answers one, the fields read and no more; GitHub documents its
    /// conclusion as nullable, until it completes.</summary>
    private sealed record JobAnswer(long Id, string Name, string? Conclusion, Uri HtmlUrl);
}