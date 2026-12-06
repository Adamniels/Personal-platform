using Dapper;

using DevFlow.CodeHost;
using DevFlow.Tests.PullRequests;

namespace DevFlow.Tests.Merging;

/// <summary>
/// What the tests of running failed CI again share: CI staged on a commit with its GitHub Actions
/// workflow run, as GitHub would hold it before, during and after a re-run; the project's setting
/// and grant; and what was posted and recorded. See "Failed CI is run again once" in
/// devflow/README.md.
/// </summary>
internal static class Rerun
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The workflow run CI is, on the commit these tests stage.</summary>
    public const long RunId = 7001;

    /// <summary>The required check CI's run reports.</summary>
    public const string Check = "ci-ok";

    /// <summary>CI failed on <paramref name="commit"/>: its check failed, and its workflow run
    /// <paramref name="runId"/> failed on <paramref name="attempt"/>.</summary>
    public static void Fail(Jobs.Jobs jobs, string commit, int attempt = 1, long runId = RunId) =>
        Stage(jobs, commit, CheckStatus.Completed, CheckConclusion.Failure, attempt, runId);

    /// <summary>CI running on <paramref name="commit"/> again, on its second attempt.</summary>
    public static void Running(Jobs.Jobs jobs, string commit, long runId = RunId) =>
        Stage(jobs, commit, CheckStatus.InProgress, null, 2, runId);

    /// <summary>CI passed on <paramref name="commit"/>, on its second attempt.</summary>
    public static void Green(Jobs.Jobs jobs, string commit, long runId = RunId) =>
        Stage(jobs, commit, CheckStatus.Completed, CheckConclusion.Success, 2, runId);

    private static void Stage(Jobs.Jobs jobs, string commit, CheckStatus status, CheckConclusion? conclusion, int attempt, long runId) =>
        Merged.Change(jobs, repository => repository with
        {
            Commits =
            [
                .. repository.Commits.Where(each => each.Id != commit),
                new FakeCommit(commit, [], [new CheckRun(Check, status, conclusion, "github-actions")], [new WorkflowRun(runId, "CI", status, conclusion, attempt)]),
            ],
        });

    /// <summary>The project's installation granting the app <paramref name="actions"/>.</summary>
    public static void Grant(Jobs.Jobs jobs, string actions)
    {
        var world = jobs.Fake.World(Jobs.Jobs.User);
        jobs.Fake.Replace(Jobs.Jobs.User, world with
        {
            Installations = [.. world.Installations.Select(installation => installation with { Actions = actions })],
        });
    }

    /// <summary>The project's <c>rerun_failed_ci</c>.</summary>
    public static Task Setting(Jobs.Jobs jobs, bool on) =>
        Merged.Sql(jobs, $"UPDATE project_settings SET rerun_failed_ci = {(on ? "true" : "false")} WHERE project_id = @project");

    /// <summary>The re-runs the app posted in the user's world, oldest first.</summary>
    public static List<FakeWrite> Posted(Jobs.Jobs jobs) =>
        [.. jobs.Fake.Writes(Jobs.Jobs.User).Where(write => write.Kind == "rerun_failed_jobs")];

    /// <summary>How many times a re-run was asked of the code host, taken or not.</summary>
    public static int Asked(Jobs.Jobs jobs) => jobs.Routes.Host.Calls.Count(call => call.Operation == "RerunFailedJobs");

    /// <summary>The project's re-runs as recorded, oldest first, read past row level
    /// security.</summary>
    public static async Task<List<Row>> Rows(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<Row>(new CommandDefinition(
            """
            SELECT user_id AS UserId, head_commit AS HeadCommit, run_ids AS RunIds, checks AS Checks, outcome AS Outcome, decided_at AS DecidedAt
            FROM ci_reruns WHERE project_id = @project ORDER BY requested_at, id
            """,
            new { project = jobs.Project },
            cancellationToken: Ct))];
    }

    /// <summary>The re-runs a story at <paramref name="path"/> answers as <c>ci_reruns</c>, in its
    /// order, each as its page reads it.</summary>
    public static async Task<List<Shown>> Story(Jobs.Jobs jobs, string path)
    {
        var (status, story) = await Built.Get(jobs, path);
        Assert.Equal(200, status);
        return [.. story!["ci_reruns"]!.AsArray().Select(each => new Shown(
            (string)each!["commit"]!,
            [.. each["checks"]!.AsArray().Select(check => (string)check!)],
            (string)each["outcome"]!,
            DateTimeOffset.Parse((string)each["requested_at"]!, System.Globalization.CultureInfo.InvariantCulture)))];
    }

    /// <summary>A re-run as a story answers it.</summary>
    internal sealed record Shown(string Commit, List<string> Checks, string Outcome, DateTimeOffset RequestedAt);

    /// <summary>A re-run as recorded, set by property, since Dapper maps an array column only to a
    /// property.</summary>
    internal sealed class Row
    {
        public Guid UserId { get; init; }

        public string HeadCommit { get; init; } = "";

        public long[] RunIds { get; init; } = [];

        public string[] Checks { get; init; } = [];

        public string Outcome { get; init; } = "";

        public DateTime? DecidedAt { get; init; }
    }
}