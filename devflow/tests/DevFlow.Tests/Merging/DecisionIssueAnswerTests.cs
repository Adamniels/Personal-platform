using System.Text.Json;

using DevFlow.Acting;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

// The tests the card #796 names are named as it names them, rather than in Dev flow's own
// PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Merging;

/// <summary>
/// Answering the issue of a decision of a card Dev flow merged, from Needs you or through an agent:
/// the owner's comment posted on it and the issue closed, both as his linked GitHub account and
/// never as the app, so GitHub stays the record, exactly as he would by hand; and the decision gone
/// from Needs you at once. See "On Needs you" in devflow/README.md.
/// </summary>
public sealed class DecisionIssueAnswerTests
{
    [Fact]
    public async Task Answering_a_decision_issue_closes_it_as_the_owner_with_his_comment()
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        var (id, issue) = await Opened(jobs);

        var answered = await Answer(jobs, id, new { comment = "  Keep it on every list.\n" });
        Assert.Equal(StatusCodes.Status204NoContent, answered.Response.StatusCode);

        // His comment, trimmed, then the close, both on the decision's issue, as his account with
        // his linked token, never as the app.
        var writes = jobs.Fake.Writes(Jobs.Jobs.User).Where(write => write.Number == issue && write.Kind is "comment" or "issue_closed").ToList();
        Assert.Equal(["comment", "issue_closed"], writes.Select(write => write.Kind));
        Assert.All(writes, write => Assert.Equal((Jobs.Jobs.Owner, (string?)null), (write.By, write.Purpose)));
        Assert.Equal("Keep it on every list.", writes[0].Body);
        Assert.False(jobs.Fake.World(Jobs.Jobs.User).Installations[0].Repositories[0].Issues.Single(each => each.Number == issue).Open);

        // Gone from Needs you at once, and still gone once the project is read again.
        var (_, body) = await Built.Get(jobs, Reading.Routes.WaitingPath);
        Assert.Empty(body!["decisions"]!.AsArray());
        Assert.Equal(0, (int)body["count"]!);
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        Assert.Empty((await Built.Get(jobs, Reading.Routes.WaitingPath)).Body!["decisions"]!.AsArray());
    }

    [Fact]
    public async Task Answering_a_decision_issue_that_is_closed_changes_nothing()
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        var (id, issue) = await Opened(jobs);

        // Answered without words: the decision stands, said so on the issue.
        Assert.Equal(StatusCodes.Status204NoContent, (await Answer(jobs, id, new { })).Response.StatusCode);
        var comment = Assert.Single(jobs.Fake.Writes(Jobs.Jobs.User), write => write.Kind == "comment" && write.Number == issue);
        Assert.Equal(ActionEndpoints.DecisionStands, comment.Body);
        var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;

        // A second answer is refused, and nothing more is written on GitHub.
        var again = await Acting.Acting.Problem(await Answer(jobs, id, new { comment = "And again." }), StatusCodes.Status409Conflict);
        Assert.Equal("This decision is answered", (string)again["title"]!);
        Assert.Equal(before, jobs.Fake.Writes(Jobs.Jobs.User).Count);

        // So is one closed by hand on GitHub, once a read has seen it closed.
        await using var other = await Jobs.Jobs.Start(signIn: true);
        var (otherId, otherIssue) = await Opened(other);
        Merged.Issue(other, otherIssue, each => each with { Open = false });
        await other.Routes.Read(other.Project, Jobs.Jobs.User);
        var count = other.Fake.Writes(Jobs.Jobs.User).Count;
        await Acting.Acting.Problem(await Answer(other, otherId, new { comment = "Fine." }), StatusCodes.Status409Conflict);
        Assert.Equal(count, other.Fake.Writes(Jobs.Jobs.User).Count);

        // A decision that is none of the caller's is not found.
        await Acting.Acting.Problem(await Answer(jobs, Guid.CreateVersion7(), new { }), StatusCodes.Status404NotFound);
    }

    /// <summary>The card merged with its decision for the owner and its issue opened: the
    /// decision's id, as Needs you lists it, and the issue's number.</summary>
    private static async Task<(Guid Id, int Issue)> Opened(Jobs.Jobs jobs)
    {
        await Merged.Approved(jobs);
        await Merged.OpenDecisions(jobs);
        var opened = Assert.Single(Merged.IssuesOpened(jobs));
        var (_, body) = await Built.Get(jobs, Reading.Routes.WaitingPath);
        var decision = Assert.Single(body!["decisions"]!.AsArray())!;
        Assert.Equal(opened.Number, (int)decision["issue_number"]!);
        return (Guid.Parse((string)decision["id"]!), opened.Number);
    }

    private static Task<HttpContext> Answer(Jobs.Jobs jobs, Guid id, object body) =>
        jobs.Routes.App.AndRead(jobs.Routes.App.SendJson("POST", $"/devflow/api/decisions/{id}/answer", Contract.Token, JsonSerializer.Serialize(body)), jobs.Project);
}