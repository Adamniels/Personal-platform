using System.Text.Json.Nodes;

using DevFlow.CodeHost;
using DevFlow.Features;
using DevFlow.Tests.Jobs;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Features;

using Merged = DevFlow.Tests.Merging.Merged;

/// <summary>
/// What follows a feature's pull request leaving the list of open ones: merged, the parent is closed
/// by its <c>Closes</c> line and any card of the feature still open is closed by the app with a
/// comment; closed without merging, each of its cards is opened again by the app with a comment,
/// and the feature is <c>closed</c>, until it is labelled again later and starts afresh. Either way
/// its branch is no longer watched. Against real Postgres and the fake code host, with the fake
/// worker. See "Merging a feature" in devflow/README.md.
/// </summary>
public sealed class AfterTheMergeTests
{
    [Fact]
    public async Task TheParentAndItsCardsAreClosed()
    {
        await using var jobs = await FeatureMerging.Feature();
        var head = await FeatureMerging.Reviewed(jobs);
        var pull = await FeatureMerging.Pull(jobs);
        // Card 11 landed and was closed by the app as it landed; card 12 is still open.
        Assert.False(FeatureMerging.Issue(jobs, Ending.First).Open);
        Assert.True(FeatureMerging.Issue(jobs, Ending.Second).Open);
        var told = FeatureMerging.AppWritesTo(jobs, Ending.First).Count;

        Assert.Equal(StatusCodes.Status204NoContent, (await FeatureMerging.Merge(jobs, head)).Response.StatusCode);

        // The parent is closed by its Closes line as the pull request merged into main, not by the
        // app.
        Assert.False(FeatureMerging.Issue(jobs, Ending.Parent).Open);
        Assert.Empty(FeatureMerging.AppWritesTo(jobs, Ending.Parent));

        await FeatureMerging.Tell(jobs);

        // Card 12, still open, is closed by the app with a comment saying where its feature went;
        // card 11, closed already, is left as it was.
        Assert.Equal(
            [("comment", FeatureOutcomes.MergedComment(Ending.Parent, pull, "main")), ("issue_closed", (string?)null)],
            FeatureMerging.AppWritesTo(jobs, Ending.Second).Select(write => (write.Kind, write.Body)));
        Assert.False(FeatureMerging.Issue(jobs, Ending.Second).Open);
        Assert.Equal(told, FeatureMerging.AppWritesTo(jobs, Ending.First).Count);

        // Told once: the next minute writes nothing more.
        var writes = jobs.Fake.Writes(FeatureMerging.User).Count;
        await FeatureMerging.Tell(jobs);
        Assert.Equal(writes, jobs.Fake.Writes(FeatureMerging.User).Count);

        // Merged, its branch is no longer watched: the next read does not read it.
        var watched = await FeatureMerging.WatchedAt(jobs);
        var reads = jobs.Routes.Host.Calls.Count(call => call.Operation == "Activity" && call.Argument == Ending.Branch);
        await Reviewing.ReadAgain(jobs);
        Assert.Equal(watched, await FeatureMerging.WatchedAt(jobs));
        Assert.Equal(reads, jobs.Routes.Host.Calls.Count(call => call.Operation == "Activity" && call.Argument == Ending.Branch));
        Assert.Equal("merged", (await Ending.Row(jobs)).State);
        Assert.False(await Ending.Stopped(jobs));
    }

    private const int Step = 13;

    private const string StepTitle = "Turn on the bucket";

    /// <summary>The feature of <see cref="Ending"/> with the owner's own step, 13, after its two
    /// cards, merged as the owner merges it with both cards still open on GitHub, and its cards
    /// told. The step is his to do once the feature is merged. The pull request's number.</summary>
    private static async Task<(Jobs.Jobs Jobs, int Pull)> MergedWithAStep()
    {
        var jobs = await Jobs.Jobs.Start(
        [
            FeatureJobs.Parent(Ending.Parent, "Dev flow: features", [Ending.First, Ending.Second, Step]),
            FeatureJobs.Sub(Ending.First, "Read the sub-issues"),
            FeatureJobs.Sub(Ending.Second, "Show each feature"),
            FeatureJobs.Sub(Step, StepTitle, labels: ["owner-task"]),
        ],
        signIn: true);
        Assert.Equal("owner_step", (await jobs.Card(Step)).State);
        var head = await FeatureMerging.Reviewed(jobs);

        // Card 11 was closed as it landed; I opened it again on GitHub, so two cards are open as the
        // feature merges, beside the step.
        Merged.Issue(jobs, Ending.First, issue => issue with { Open = true, ClosedAt = null });
        Assert.True(FeatureMerging.Issue(jobs, Ending.Second).Open);
        Assert.True(FeatureMerging.Issue(jobs, Step).Open);

        Assert.Equal(StatusCodes.Status204NoContent, (await FeatureMerging.Merge(jobs, head)).Response.StatusCode);
        await FeatureMerging.Tell(jobs);
        return (jobs, await FeatureMerging.Pull(jobs));
    }

    /// <summary>What needs the owner, as "Needs you" and Home read it.</summary>
    private static async Task<JsonObject> Waiting(Jobs.Jobs jobs)
    {
        var (status, list) = await Built.Get(jobs, "/devflow/api/waiting");
        Assert.Equal(StatusCodes.Status200OK, status);
        return list!.AsObject();
    }

    /// <summary>Merged, the app closes the two cards still open with its comment and leaves the
    /// owner's step as he left it, with neither a comment nor a closing, so a step he has not done
    /// never looks done.</summary>
    [Fact]
    public async Task AMergedFeatureLeavesItsOwnersStepsOpen()
    {
        var (jobs, pull) = await MergedWithAStep();
        await using var owned = jobs;

        foreach (var card in new[] { Ending.First, Ending.Second })
        {
            Assert.False(FeatureMerging.Issue(jobs, card).Open);
            var told = FeatureMerging.AppWritesTo(jobs, card).Where(write => write.Kind == "comment" && write.Body?.StartsWith("Its feature", StringComparison.Ordinal) == true).ToList();
            Assert.Equal(FeatureOutcomes.MergedComment(Ending.Parent, pull, "main"), Assert.Single(told).Body);
            Assert.Equal("issue_closed", FeatureMerging.AppWritesTo(jobs, card)[^1].Kind);
        }

        Assert.True(FeatureMerging.Issue(jobs, Step).Open);
        Assert.Empty(FeatureMerging.AppWritesTo(jobs, Step));

        // The feature is told all the same: a later minute writes nothing more, to the step or any
        // card.
        var writes = jobs.Fake.Writes(FeatureMerging.User).Count;
        await FeatureMerging.Tell(jobs);
        Assert.Equal(writes, jobs.Fake.Writes(FeatureMerging.User).Count);
        Assert.Equal("merged", (await Ending.Row(jobs)).State);
    }

    /// <summary>A step the owner put under the feature on GitHub after the last read, so the read
    /// has not stored it, is known by its label as GitHub lists it, and left open too.</summary>
    [Fact]
    public async Task AStepTheReadHasNotStoredIsLeftOpenToo()
    {
        await using var jobs = await FeatureMerging.Feature();
        var head = await FeatureMerging.Reviewed(jobs);
        Assert.Equal(StatusCodes.Status204NoContent, (await FeatureMerging.Merge(jobs, head)).Response.StatusCode);

        // I add the step on GitHub before the next minute reads it; 13 is the feature's pull
        // request here.
        const int late = 30;
        Merged.Change(jobs, repository => repository with
        {
            Issues =
            [
                .. repository.Issues.Select(issue => issue.Number == Ending.Parent ? issue with { SubIssues = [.. issue.SubIssues!, new FakeSubIssue(late, null)] } : issue),
                FeatureJobs.Sub(late, StepTitle, labels: ["Owner-Task"]),
            ],
        });
        await FeatureMerging.Tell(jobs);

        Assert.False(FeatureMerging.Issue(jobs, Ending.Second).Open);
        Assert.True(FeatureMerging.Issue(jobs, late).Open);
        Assert.Empty(FeatureMerging.AppWritesTo(jobs, late));
    }

    /// <summary>After the merge the open step still needs the owner: it is among the steps he can
    /// do now, with its feature, counted with everything that needs him, and its feature's page
    /// names it, not done.</summary>
    [Fact]
    public async Task AMergedFeaturesOpenStepStillNeedsTheOwner()
    {
        var (jobs, _) = await MergedWithAStep();
        await using var owned = jobs;

        // Later minutes read the project again, with the parent closed by the merge.
        await Reviewing.ReadAgain(jobs);
        await Reviewing.ReadAgain(jobs);
        Assert.False(FeatureMerging.Issue(jobs, Ending.Parent).Open);

        var list = await Waiting(jobs);
        var step = Assert.Single(list["steps"]!.AsArray())!;
        Assert.Equal((jobs.Project.ToString(), Step, StepTitle, Ending.Parent),
            ((string)step["project_id"]!, (int)step["number"]!, (string)step["title"]!, (int)step["feature_number"]!));
        Assert.Empty(list["later"]!.AsArray());
        Assert.Equal(1, (int)list["count"]!);
        var (_, display) = await Built.Get(jobs, "/devflow/api/display");
        Assert.Equal(1, (int)display!["needs"]!["count"]!);

        // Its page still says what to do, as its issue says it, under its feature.
        var (_, page) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/steps/{Step}");
        Assert.Equal((FeatureMerging.Issue(jobs, Step).Body, Ending.Parent, (string?)null),
            ((string?)page!["text"], (int)page["feature"]!["number"]!, (string?)page["waits"]));

        var story = await FeatureMerging.Story(jobs);
        Assert.Equal("merged", (string)story["state"]!);
        var listed = Assert.Single(story["owner_steps"]!.AsArray())!;
        Assert.Equal((Step, StepTitle, false), ((int)listed["number"]!, (string)listed["title"]!, (bool)listed["done"]!));
    }

    /// <summary>Once the owner closes the step on GitHub it leaves what needs him, and its feature
    /// counts it done; the app still writes nothing to it.</summary>
    [Fact]
    public async Task AStepClosedByTheOwnerAfterTheMergeIsDone()
    {
        var (jobs, _) = await MergedWithAStep();
        await using var owned = jobs;
        await Reviewing.ReadAgain(jobs);
        Assert.Equal(1, (int)(await Waiting(jobs))["count"]!);

        // I do the step, and close its issue.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        Merged.Issue(jobs, Step, issue => issue with { Open = false, ClosedAt = jobs.Routes.Time.GetUtcNow() });
        await Reviewing.ReadAgain(jobs);

        var list = await Waiting(jobs);
        Assert.Empty(list["steps"]!.AsArray());
        Assert.Empty(list["later"]!.AsArray());
        Assert.Equal(0, (int)list["count"]!);

        var story = await FeatureMerging.Story(jobs);
        var listed = Assert.Single(story["owner_steps"]!.AsArray())!;
        Assert.Equal((Step, StepTitle, true), ((int)listed["number"]!, (string)listed["title"]!, (bool)listed["done"]!));

        await FeatureMerging.Tell(jobs);
        Assert.Empty(FeatureMerging.AppWritesTo(jobs, Step));
    }

    [Fact]
    public async Task AClosedPullRequestGivesTheCardsBack()
    {
        await using var jobs = await FeatureMerging.Feature();
        await FeatureMerging.Reviewed(jobs);
        var pull = await FeatureMerging.Pull(jobs);
        // Both cards landed, and both issues are closed.
        Merged.Issue(jobs, Ending.Second, issue => issue with { Open = false });

        // I close the feature's pull request on GitHub without merging it.
        Built.OnGitHub(jobs, pull, PullRequestState.Closed);
        await Reviewing.ReadAgain(jobs);

        var row = await Ending.Row(jobs);
        Assert.Equal(("closed", (string?)null), (row.State, row.Reason));
        Assert.Null((await FeatureMerging.Story(jobs))["merge"]);

        await FeatureMerging.Tell(jobs);

        // Each card is open again, by the app, with the comment saying why.
        var comment = $"The feature's pull request #{pull} was closed without merging, so this card is open again.";
        Assert.Equal(comment, FeatureOutcomes.ClosedComment(pull));
        foreach (var card in new[] { Ending.First, Ending.Second })
        {
            Assert.True(FeatureMerging.Issue(jobs, card).Open);
            Assert.Equal(
                [("comment", comment), ("issue_opened", (string?)null)],
                FeatureMerging.AppWritesTo(jobs, card).Where(write => write.Kind != "issue_closed" && write.Body?.StartsWith("Built and merged", StringComparison.Ordinal) != true)
                    .Select(write => (write.Kind, write.Body)));
        }

        // Told once.
        var writes = jobs.Fake.Writes(FeatureMerging.User).Count;
        await FeatureMerging.Tell(jobs);
        Assert.Equal(writes, jobs.Fake.Writes(FeatureMerging.User).Count);

        // Closed, its branch is no longer watched, and it stays closed while it is labelled.
        var watched = await FeatureMerging.WatchedAt(jobs);
        await Reviewing.ReadAgain(jobs);
        Assert.Equal(watched, await FeatureMerging.WatchedAt(jobs));
        Assert.Equal("closed", (await Ending.Row(jobs)).State);
        Assert.False(await Ending.Stopped(jobs));
    }

    [Fact]
    public async Task AClosedFeatureLabelledAgainStartsAfresh()
    {
        await using var jobs = await FeatureMerging.Feature();
        await FeatureMerging.Reviewed(jobs);
        Built.OnGitHub(jobs, await FeatureMerging.Pull(jobs), PullRequestState.Closed);
        await Reviewing.ReadAgain(jobs);
        await FeatureMerging.Tell(jobs);
        Assert.Equal("closed", (await Ending.Row(jobs)).State);

        // I take the label off the parent, and later put it back.
        Merged.Issue(jobs, Ending.Parent, issue => issue with { Labels = [] });
        await Reviewing.ReadAgain(jobs);
        Merged.Issue(jobs, Ending.Parent, issue => issue with { Labels = ["devflow"] });
        await Reviewing.ReadAgain(jobs);

        // A feature as new: queued, no branch and no pull request, its cards queued in order.
        var row = await Ending.Row(jobs);
        Assert.Equal(("queued", (string?)null, (int?)null), (row.State, row.Branch, row.PullRequestNumber));
        Assert.Equal(
            [(Ending.First, "queued"), (Ending.Second, "queued")],
            (await jobs.Cards()).Where(card => card.Number != Ending.Parent).OrderBy(card => card.Number).Select(card => (card.Number, card.State)));
        Assert.Null((await FeatureMerging.Story(jobs))["branch"]);
    }
}