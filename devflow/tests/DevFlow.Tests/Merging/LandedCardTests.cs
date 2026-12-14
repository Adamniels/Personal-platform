
using Dapper;

using DevFlow.CodeHost;
using DevFlow.Tests.Jobs;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Merging.Landing;

namespace DevFlow.Tests.Merging;

/// <summary>
/// A card of a feature once it is done: whoever merged it, the app comments on its issue and closes
/// it, an answer lost is not told twice, and a decision it marked for the owner opens no attention
/// issue. See <see cref="FeatureLandingTests"/>.
/// </summary>
public sealed class LandedCardTests
{
    [Fact]
    public async Task ADecisionForMeOpensNoIssue()
    {
        await using var jobs = await Feature();
        // Built.Report marks "Show it on every list" for the owner.
        await Approved(jobs);
        Assert.Equal("done", (await Built.Card(jobs, First)).State);

        await Merged.OpenDecisions(jobs);

        Assert.Empty(Merged.IssuesOpened(jobs));
        Assert.Empty((await Built.Get(jobs, "/devflow/api/waiting")).Body!["decisions"]!.AsArray());
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        Assert.Equal(0, await admin.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT count(*)::int FROM decision_issues WHERE project_id = @project", new { project = jobs.Project }, cancellationToken: Ct)));
    }

    [Theory]
    [InlineData("dev flow")]
    [InlineData("the owner from the page")]
    [InlineData("someone on github")]
    public async Task TheCardsIssueIsClosedWithAComment(string mergedBy)
    {
        await using var jobs = await Feature(signIn: true);
        if (mergedBy != "dev flow")
        {
            await Merged.Waits(jobs, "always");
        }

        var built = await Approved(jobs);
        var number = (await Built.Card(jobs, First)).PullRequestNumber!.Value;
        switch (mergedBy)
        {
            case "the owner from the page":
                Assert.Equal(StatusCodes.Status204NoContent, (await Built.Merge(jobs, First, (string)built["head_commit"]!)).Response.StatusCode);
                break;
            case "someone on github":
                Built.OnGitHub(jobs, number, PullRequestState.Merged);
                await jobs.Routes.Read(jobs.Project, User);
                break;
        }

        Assert.Equal("done", (await Built.Card(jobs, First)).State);
        // The fake worker waits for the program's writes after its merge, as the minute or the
        // request after a review makes them; any other merge is told on the minute.
        await Tell(jobs);

        // One comment on the card's issue as the app with a post key, then the issue closed.
        var text = $"Built and merged into the feature's branch `{Branch}` in #{number}. It reaches `main` with its feature, #10.";
        AssertClosedWith(jobs, text);

        // Told once: the next minute writes nothing more.
        var writes = jobs.Fake.Writes(User).Count;
        await Tell(jobs);
        Assert.Equal(writes, jobs.Fake.Writes(User).Count);
    }

    [Fact]
    public async Task ALostAnswerIsNotToldTwice()
    {
        await using var jobs = await Feature();
        await Merged.Waits(jobs, "always");
        await Approved(jobs);
        var number = (await Built.Card(jobs, First)).PullRequestNumber!.Value;
        Built.OnGitHub(jobs, number, PullRequestState.Merged);
        await jobs.Routes.Read(jobs.Project, User);

        // The comment was posted, and its answer lost before the issue was closed: GitHub is down.
        var text = $"Built and merged into the feature's branch `{Branch}` in #{number}. It reaches `main` with its feature, #10.";
        var post = Assert.IsType<CodeHostResult<AppWriteToken>.Found>(await jobs.Fake.ForWrite(User, FeatureJobs.Repo, WritePurpose.Post, Ct)).Value;
        Assert.IsType<WriteResult<Comment>.Written>(await jobs.Fake.CommentOnIssue(User, post, FeatureJobs.Repo, First, text, Ct));

        await Tell(jobs);

        // The comment found, not posted again, and the issue closed.
        AssertClosedWith(jobs, text);
    }
}