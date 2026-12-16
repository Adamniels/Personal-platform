using System.Diagnostics;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Merging;
using DevFlow.Tests.Jobs;
using DevFlow.Tests.PullRequests;

using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Merging;

/// <summary>
/// What the tests of a card of a feature landing in the feature's branch share: a feature of two
/// cards, its first built and approved, and what was recorded and told of it. See
/// <see cref="FeatureLandingTests"/>.
/// </summary>
internal static class Landing
{
    internal const string Branch = "feature-10-dev-flow-features";

    internal const int Parent = 10;

    internal const int First = 11;

    internal const int Second = 12;

    internal static CancellationToken Ct => Jobs.Jobs.Ct;

    internal static Guid User => Jobs.Jobs.User;

    /// <summary>A feature of two cards, 11 then 12, its parent 10.</summary>
    internal static Task<Jobs.Jobs> Feature(bool signIn = false) =>
        Jobs.Jobs.Start(
            [
                FeatureJobs.Parent(Parent, "Dev flow: features", [First, Second]),
                FeatureJobs.Sub(First, "Read the sub-issues"),
                FeatureJobs.Sub(Second, "Show each feature"),
            ],
            signIn: signIn);

    /// <summary>The feature's first card built by the fake worker with <see cref="Built.Report"/>,
    /// on a branch of its own from the feature's, its pull request opened into the feature's
    /// branch, the project read so the feature's branch is watched, CI staged green on its head
    /// unless <paramref name="green"/> is false, and its review an approve, after which the fake
    /// worker runs the merge check. What the build answered.</summary>
    internal static async Task<JsonObject> Approved(Jobs.Jobs jobs, bool green = true)
    {
        await FeatureJobs.FirstCommit(jobs);
        var built = await Built.Run(jobs, Built.Prepared(Built.Report()));
        Assert.Equal(First, (int)built["card"]!);
        Assert.Equal(Branch, Built.Opened(jobs).Single().Base);
        await jobs.Routes.Read(jobs.Project, User);
        if (green)
        {
            Merged.Ci(jobs, (string)built["head_commit"]!, Merged.GreenRuns, Merged.GreenStatuses);
        }

        await Built.Review(jobs, Built.Verdict("approve"));
        return built;
    }

    /// <summary>The card's issue closed in the fake world, after one comment by the app with
    /// <paramref name="text"/>, both with a post key, the comment first.</summary>
    internal static void AssertClosedWith(Jobs.Jobs jobs, string text)
    {
        var issue = Assert.Single(jobs.Fake.World(User).Installations.Single().Repositories.Single().Issues, each => each.Number == First);
        Assert.False(issue.Open);
        var writes = jobs.Fake.Writes(User).Where(write => write.Number == First && write.Kind is "comment" or "issue_closed").ToList();
        Assert.Equal(["comment", "issue_closed"], writes.Select(write => write.Kind));
        Assert.All(writes, write => Assert.Equal((FakeCodeHost.AppLogin, "post"), (write.By, write.Purpose)));
        Assert.Equal(text, writes[0].Body);
    }

    /// <summary>The landed cards' issues told, as their minute tells them.</summary>
    internal static Task Tell(Jobs.Jobs jobs) =>
        jobs.Routes.App.Services.GetRequiredService<LandedCards>().TellPending(jobs.Project, User, Ct);

    /// <summary>The card's state and reason, as recorded.</summary>
    internal static async Task<(string, string?)> State(Jobs.Jobs jobs)
    {
        var card = await Built.Card(jobs, First);
        return (card.State, card.Reason);
    }

    /// <summary>The merge commits Dev flow recorded for the project, with their branch.</summary>
    internal static async Task<List<(string Branch, string Commit, int Number)>> MergesMade(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<(string, string, int)>(new CommandDefinition(
            "SELECT branch, commit, number FROM merges_made WHERE project_id = @project ORDER BY merged_at",
            new { project = jobs.Project },
            cancellationToken: Ct))];
    }

    /// <summary>The project's stops, by the commit that stopped it.</summary>
    internal static async Task<List<string>> Stops(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<string>(new CommandDefinition(
            "SELECT commit FROM project_stops WHERE project_id = @project", new { project = jobs.Project }, cancellationToken: Ct))];
    }

    /// <summary>The fake's bare git repository of the project's repository.</summary>
    internal static async Task<string> GitDir(Jobs.Jobs jobs) =>
        Assert.IsType<CodeHostResult<Uri>.Found>(await jobs.Fake.CloneAddress(User, FeatureJobs.Repo, Ct)).Value.LocalPath;

    /// <summary>What git printed, trimmed; fails the test when it fails.</summary>
    internal static async Task<string> Git(string gitDir, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("--git-dir");
        start.ArgumentList.Add(gitDir);
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var git = Process.Start(start)!;
        var output = await git.StandardOutput.ReadToEndAsync(Ct);
        var error = await git.StandardError.ReadToEndAsync(Ct);
        await git.WaitForExitAsync(Ct);
        Assert.True(git.ExitCode == 0, error);
        return output.Trim();
    }
}