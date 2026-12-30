using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Features;
using DevFlow.Tests.Jobs;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Features.FeaturePage;

namespace DevFlow.Tests.Features;

/// <summary>
/// <c>GET /devflow/api/projects/{id}/features/{number}</c>: a feature's whole story, read from
/// what Dev flow stored and never from the code host, through the door as the user. See "A
/// feature's page" in devflow/README.md.
/// </summary>
public sealed class FeaturePageTests
{
    [Fact]
    public async Task TheStoryIsComplete()
    {
        await using var jobs = await Feature();
        var built = await Landed(jobs);
        var buildRun = (await jobs.Runs()).Single(run => run.CardNumber == First && run.Kind == "build");
        var reads = jobs.Routes.Host.Calls.Count;

        var (status, story) = await Built.Get(jobs, PathOf(jobs.Project));

        Assert.Equal(StatusCodes.Status200OK, status);
        // Nothing is read from the code host to answer it.
        Assert.Equal(reads, jobs.Routes.Host.Calls.Count);
        var feature = await FeatureJobs.Feature(jobs, Parent);
        Assert.Equal(Parent, (int)story!["number"]!);
        // The repository the header names, and the default branch the feature merges into.
        Assert.Equal("Adamniels/Personal-platform", (string)story["repository"]!);
        Assert.Equal("main", (string?)story["default_branch"]);
        Assert.Equal("Dev flow: features", (string)story["title"]!);
        Assert.Equal($"https://github.com/Adamniels/Personal-platform/issues/{Parent}", (string)story["web_url"]!);
        Assert.Equal(feature.State, (string)story["state"]!);
        Assert.Equal(feature.Reason, (string?)story["reason"]);

        // The branch, at the commit the watch last judged on it: the first card's merge.
        Assert.Equal(Branch, (string)story["branch"]!["name"]!);
        Assert.Equal(await MergeCommit(jobs), (string)story["branch"]!["commit"]!);

        // No pull request before the feature's is opened.
        Assert.Null(story["pull_request"]);

        // The cards in their order, each with its state, fix rounds and tokens.
        var cards = story["cards"]!.AsArray();
        Assert.Equal([First, Second, Third], cards.Select(card => (int)card!["number"]!));
        Assert.Equal(["Read the sub-issues", "Show each feature", "The feature's page"], cards.Select(card => (string)card!["title"]!));
        var first = cards[0]!;
        Assert.Equal("done", (string)first["state"]!);
        Assert.Equal($"https://github.com/Adamniels/Personal-platform/issues/{First}", (string)first["web_url"]!);
        Assert.Equal(0, (int)first["fix_rounds"]!);
        var (tokens, cacheReads) = await Tokens(jobs, First);
        Assert.True(tokens > 0);
        Assert.Equal(tokens, (long)first["tokens"]!);
        Assert.Equal(cacheReads, (long)first["cache_reads"]!);
        Assert.Equal("queued", (string)cards[1]!["state"]!);
        Assert.Equal(0, (long)cards[1]!["tokens"]!);
        Assert.Equal(0, (long)cards[1]!["cache_reads"]!);

        // The names of its screenshots, of its head commit, read through the card's route.
        var screenshots = first["screenshots"]!;
        Assert.Equal((string)built["head_commit"]!, (string)screenshots["commit"]!);
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""[{"name": "plan", "images": ["plan-desktop", "plan-phone"]}]"""),
            screenshots["groups"]), screenshots["groups"]!.ToJsonString());
        Assert.Null(cards[1]!["screenshots"]);

        // The decisions its latest report marked for me, the one that is not left out, each with
        // what was chosen, the alternative, why, the reviewer's view, and no answer yet.
        var decision = Assert.Single(first["decisions"]!.AsArray())!;
        Assert.Equal(buildRun.Id, Guid.Parse((string)decision["run_id"]!));
        Assert.Equal(1, (int)decision["position"]!);
        Assert.Equal("Show it on every list", (string)decision["chosen"]!);
        Assert.Equal("Only on habits", (string)decision["alternative"]!);
        Assert.Equal("The lists look the same", (string)decision["why"]!);
        Assert.Equal("Agreed: the lists share one component.", (string)decision["reviewer_view"]!);
        Assert.Null(decision["answer"]);
        Assert.Empty(cards[1]!["decisions"]!.AsArray());

        // Its pull request once it is opened.
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE features SET pull_request_number = 52, pull_request_url = 'https://github.com/Adamniels/Personal-platform/pull/52' WHERE project_id = @project AND number = @number",
                new { project = jobs.Project, number = Parent },
                cancellationToken: Ct));
        }

        var (_, opened) = await Built.Get(jobs, PathOf(jobs.Project));
        Assert.Equal(52, (int)opened!["pull_request"]!["number"]!);
        Assert.Equal("https://github.com/Adamniels/Personal-platform/pull/52", (string)opened["pull_request"]!["url"]!);
    }

    [Fact]
    public async Task TokensByTheOneDefinition()
    {
        await using var jobs = await Feature();
        await Landed(jobs);
        // A run of the feature's own, its read, with figures of its own: 7 in, 300 cache writes,
        // 90,000 cache reads and 2,000 out.
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO runs (id, project_id, user_id, feature_number, worker_id, kind, branch, base, started_at, finished_at, result, run_minutes,
                                  input_tokens, cache_creation_input_tokens, cache_read_input_tokens, output_tokens)
                VALUES (gen_random_uuid(), @project, @user, @feature, @worker, 'read', 'main', 'main', now(), now(), 'succeeded', 90, 7, 300, 90000, 2000)
                """,
                new { project = jobs.Project, user = User, feature = Parent, worker = Jobs.Jobs.FirstWorker },
                cancellationToken: Ct));
        }

        var (_, story) = await Built.Get(jobs, PathOf(jobs.Project));

        // The feature's own runs, input plus cache writes plus output, and their cache reads beside.
        Assert.Equal(7 + 300 + 2_000, (long)story!["tokens"]!);
        Assert.Equal(90_000, (long)story["cache_reads"]!);
        var own = Assert.Single(story["runs"]!.AsArray())!;
        Assert.Equal(2_307, (long)own["tokens"]!);
        Assert.Equal(90_000, (long)own["cache_reads"]!);
        // Each card's, the same over its runs, and never its feature's.
        var (tokens, cacheReads) = await Tokens(jobs, First);
        var first = story["cards"]![0]!;
        Assert.Equal(tokens, (long)first["tokens"]!);
        Assert.Equal(cacheReads, (long)first["cache_reads"]!);
        Assert.True(cacheReads > 0);
        foreach (var shown in new[] { story.AsObject(), first.AsObject(), own.AsObject() })
        {
            Assert.False(shown.ContainsKey("input_tokens"));
            Assert.False(shown.ContainsKey("output_tokens"));
        }
    }

    [Fact]
    public async Task ACardsPageNamesItsFeature()
    {
        await using var jobs = await Feature();
        await jobs.Routes.Read(jobs.Project, User);

        var (_, card) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/{Second}");

        Assert.Equal(Parent, (int)card!["feature"]!["number"]!);
        Assert.Equal("Dev flow: features", (string)card["feature"]!["title"]!);
    }

    [Fact]
    public async Task ABranchNotYetMadeHasNone()
    {
        await using var jobs = await Feature();
        await jobs.Routes.Read(jobs.Project, User);

        var (status, story) = await Built.Get(jobs, PathOf(jobs.Project));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Null(story!["branch"]);
        Assert.Equal(3, story["cards"]!.AsArray().Count);
    }

    [Fact]
    public async Task AnotherUsersFeatureIs404()
    {
        await using var jobs = await Feature();
        await jobs.Routes.Read(jobs.Project, User);
        var bobs = await BobsFeature(jobs);

        // Bob's feature, by his project, is not there for Alice.
        Assert.Equal(StatusCodes.Status404NotFound, (await Built.Get(jobs, PathOf(bobs))).Status);
        // Nor a project that does not exist, a number no feature has, or a card's number.
        Assert.Equal(StatusCodes.Status404NotFound, (await Built.Get(jobs, PathOf(Guid.CreateVersion7()))).Status);
        Assert.Equal(StatusCodes.Status404NotFound, (await Built.Get(jobs, PathOf(jobs.Project, 99))).Status);
        Assert.Equal(StatusCodes.Status404NotFound, (await Built.Get(jobs, PathOf(jobs.Project, First))).Status);

        // Without a token, 401 with an empty body.
        var anonymous = await jobs.Routes.App.Get(PathOf(jobs.Project), null);
        Assert.Equal(StatusCodes.Status401Unauthorized, anonymous.Response.StatusCode);
        Assert.Empty(await Harness.Body(anonymous));
    }

    /// <summary>The owner's steps after every card, which its page's way to done names: open, the
    /// cards in owner_step with no card after them; once the feature is merged, those closed since,
    /// done; never a step between the cards, nor one closed before the merge.</summary>
    [Fact]
    public async Task TheOwnersStepsAfterEveryCard()
    {
        await using var jobs = await Jobs.Jobs.Start(
        [
            FeatureJobs.Parent(Parent, "Dev flow: features", [First, 14, Second, 15, 16]),
            FeatureJobs.Sub(First, "Read the sub-issues"),
            FeatureJobs.Sub(14, "Turn on the bucket", labels: ["owner-task"]),
            FeatureJobs.Sub(Second, "Show each feature"),
            FeatureJobs.Sub(15, "Tell the family", labels: ["owner-task"]),
            FeatureJobs.Sub(16, "Try it on the phone", labels: ["Owner-Task"]),
        ]);
        await jobs.Routes.Read(jobs.Project, User);

        var (_, story) = await Built.Get(jobs, PathOf(jobs.Project));

        Assert.Equal("owner_step", (string)story!["cards"]![1]!["state"]!);
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""[{"number": 15, "title": "Tell the family", "done": false}, {"number": 16, "title": "Try it on the phone", "done": false}]"""),
            story["owner_steps"]), story["owner_steps"]!.ToJsonString());

        // Merged an hour ago; 15 done since, which leaves the cards as a closed step that never
        // started does, and 14, between the cards, done before the merge.
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                UPDATE features SET state = 'merged', changed_at = now() - interval '1 hour' WHERE project_id = @project AND number = @parent;
                UPDATE project_issues SET open = false, closed_at = now() WHERE project_id = @project AND number = 15;
                UPDATE project_issues SET open = false, closed_at = now() - interval '2 hours' WHERE project_id = @project AND number = 14;
                DELETE FROM cards WHERE project_id = @project AND number IN (14, 15);
                """,
                new { project = jobs.Project, parent = Parent },
                cancellationToken: Ct));
        }

        var (_, merged) = await Built.Get(jobs, PathOf(jobs.Project));

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""[{"number": 15, "title": "Tell the family", "done": true}, {"number": 16, "title": "Try it on the phone", "done": false}]"""),
            merged!["owner_steps"]), merged!["owner_steps"]!.ToJsonString());
    }

    /// <summary>A fix whose report holds only its own new decision for the owner hides none of the
    /// build's: the feature's story, the waiting list and its count, and the merge's unanswered all
    /// hold the build's decision and the fix's, in the order they first appeared.</summary>
    [Fact]
    public async Task ADecisionOfTheBuildStaysAfterAFixThatDoesNotRepeatIt()
    {
        await using var jobs = await Feature();
        await Landed(jobs);
        var build = (await jobs.Runs()).Single(run => run.CardNumber == First && run.Kind == "build");
        var (_, before) = await Built.Get(jobs, "/devflow/api/waiting");

        var fix = await FixDeciding(jobs, 1, Decided("Keep the order of the sub-issues", forOwner: false), Decided("Count only the open habits", "Count every habit", "The closed ones are done"));

        var (_, story) = await Built.Get(jobs, PathOf(jobs.Project));
        var decisions = story!["cards"]![0]!["decisions"]!.AsArray();
        Assert.Equal(
            [(build.Id, 1, "Show it on every list"), (fix, 1, "Count only the open habits")],
            decisions.Select(each => (Guid.Parse((string)each!["run_id"]!), (int)each["position"]!, (string)each["chosen"]!)));
        Assert.All(decisions, each => Assert.Null(each!["answer"]));
        Assert.Equal(("Count every habit", "The closed ones are done"), ((string)decisions[1]!["alternative"]!, (string)decisions[1]!["why"]!));

        // "Needs you" lists both, and counts the one more.
        var (_, after) = await Built.Get(jobs, "/devflow/api/waiting");
        Assert.Equal(
            [(build.Id, 1), (fix, 1)],
            after!["feature_decisions"]!.AsArray().Select(each => (Guid.Parse((string)each!["run_id"]!), (int)each["position"]!)));
        Assert.Equal((int)before!["count"]! + 1, (int)after["count"]!);

        // Merging confirms both.
        var read = await FeatureStory.Of(jobs.Routes.Door, User, jobs.Project, Parent, Ct);
        Assert.Equal(2, FeatureMergeConfirmation.Of(read!, "main", 52, "https://github.com/Adamniels/Personal-platform/pull/52", "abc").Unanswered);
    }

    /// <summary>The same choice in the build and the fix, differing in case and surrounding space,
    /// is one decision, with the fix's words, run and position.</summary>
    [Fact]
    public async Task ADecisionMadeAgainIsShownOnce()
    {
        await using var jobs = await Feature();
        await Landed(jobs);

        var fix = await FixDeciding(jobs, 1, Decided("  show it on EVERY list ", "Only on the habits list", "Every list shares one component", "Should each list say when it is empty?"));

        var (_, story) = await Built.Get(jobs, PathOf(jobs.Project));
        var decision = Assert.Single(story!["cards"]![0]!["decisions"]!.AsArray())!;
        Assert.Equal(fix, Guid.Parse((string)decision["run_id"]!));
        Assert.Equal(0, (int)decision["position"]!);
        Assert.Equal(
            ("Should each list say when it is empty?", "show it on EVERY list", "Only on the habits list", "Every list shares one component"),
            ((string)decision["question"]!, (string)decision["chosen"]!, (string)decision["alternative"]!, (string)decision["why"]!));
        var (_, waiting) = await Built.Get(jobs, "/devflow/api/waiting");
        Assert.Equal(fix, Guid.Parse((string)Assert.Single(waiting!["feature_decisions"]!.AsArray())!["run_id"]!));
    }

    /// <summary>A feature merged before a build's decision was shown, as before every report was
    /// read, asks for none again: the decision its fix did not repeat reads as confirmed by the merge,
    /// and answering it keeps nothing.</summary>
    [Fact]
    public async Task ADecisionOfAMergedFeatureIsNotAskedAgain()
    {
        await using var jobs = await Feature();
        await Landed(jobs);
        var fix = await FixDeciding(jobs, 1, Decided("Count only the open habits"));
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE features SET state = 'merged', merged_at = now() WHERE project_id = @project AND number = @number",
                new { project = jobs.Project, number = Parent },
                cancellationToken: Ct));
        }

        var (_, story) = await Built.Get(jobs, PathOf(jobs.Project));
        var decisions = story!["cards"]![0]!["decisions"]!.AsArray();
        Assert.Equal(2, decisions.Count);
        Assert.All(decisions, each => Assert.Equal("merged", (string)each!["answer"]!["answer"]!));
        var answered = await jobs.Routes.App.SendJson("POST", FinePath(jobs.Project, fix, 0), Contract.Token, "{}");
        Assert.Equal(StatusCodes.Status200OK, answered.Response.StatusCode);
        Assert.Equal("merged", (string)JsonNode.Parse(await Harness.Body(answered))!["answer"]!);
        Assert.Empty(await Answers(jobs));
    }
}