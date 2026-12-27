using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Tests.Features;
using DevFlow.Tests.Jobs;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

using Merged = DevFlow.Tests.Merging.Merged;

// The tests are named as the card that asked for them names them, #710, rather than in Dev flow's
// own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Reading;

/// <summary>
/// The one list of what needs the owner, <c>GET /devflow/api/waiting</c>, and the one number every
/// count says: a feature's open decisions, his own steps that can be done now, and what comes later
/// apart and in no count. Against real Postgres and the fake code host. See "What waits" in
/// devflow/README.md.
/// </summary>
public sealed class NeedsYouTests
{
    private const string OwnerTask = "owner-task";

    private static CancellationToken Ct => Jobs.Jobs.Ct;

    private static async Task<JsonObject> Get(Jobs.Jobs jobs, string path)
    {
        var (status, body) = await Built.Get(jobs, path);
        Assert.Equal(StatusCodes.Status200OK, status);
        return body!.AsObject();
    }

    private static Task<JsonObject> Waiting(Jobs.Jobs jobs) => Get(jobs, "/devflow/api/waiting");

    private static Task<JsonObject> Board(Jobs.Jobs jobs) => Get(jobs, $"/devflow/api/projects/{jobs.Project}/board");

    /// <summary>The card with the number on the board, never the whole feature's.</summary>
    private static JsonNode Placed(JsonObject board, int number) =>
        board["lanes"]!.AsArray().SelectMany(lane => lane!["cards"]!.AsArray())
            .Single(card => (int)card!["number"]! == number && !(bool)card["whole_feature"]!)!;

    private static int NeedsYou(JsonObject board) =>
        (int)board["columns"]!.AsArray().Single(column => (string)column!["key"]! == "needs_you")!["count"]!;

    private static IEnumerable<int> Numbers(JsonObject list, string key) =>
        list[key]!.AsArray().Select(item => (int)item!["number"]!);

    private static async Task Sql(Jobs.Jobs jobs, string sql)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        await admin.ExecuteAsync(new CommandDefinition(sql, new { project = jobs.Project }, cancellationToken: Ct));
    }

    /// <summary>A feature, 10, of the cards given, each a sub-issue the owner wrote, those in
    /// <paramref name="steps"/> carrying the owner step label.</summary>
    private static Task<Jobs.Jobs> Feature(IReadOnlyList<(int Number, string Title)> cards, params int[] steps) =>
        Jobs.Jobs.Start(
        [
            FeatureJobs.Parent(FeaturePage.Parent, "Dev flow: features", [.. cards.Select(card => card.Number)]),
            .. cards.Select(card => FeatureJobs.Sub(card.Number, card.Title, labels: steps.Contains(card.Number) ? [OwnerTask] : null)),
        ]);

    [Fact]
    public async Task An_open_decision_of_a_feature_waits_and_leaves_once_answered()
    {
        await using var jobs = await FeaturePage.Feature();
        var before = await Waiting(jobs);
        Assert.Empty(before["feature_decisions"]!.AsArray());

        await FeaturePage.Landed(jobs);

        // Its card landed while the feature is still being built: its decision for me waits, one
        // item, headed by its question, with its feature and card, and counted.
        var list = await Waiting(jobs);
        var item = Assert.Single(list["feature_decisions"]!.AsArray())!;
        Assert.Equal(
            (jobs.Project.ToString(), FeaturePage.Parent, "Dev flow: features", FeaturePage.First, "Read the sub-issues"),
            ((string)item["project_id"]!, (int)item["feature_number"]!, (string)item["feature_title"]!, (int)item["card_number"]!, (string)item["card_title"]!));
        Assert.Equal("Should every list say when it is empty?", (string)item["question"]!);
        Assert.Equal("Show it on every list", (string)item["chosen"]!);
        Assert.Equal(1, (int)item["position"]!);
        Assert.Equal(1, (int)list["count"]!);

        // Answered "Fine as it is" on the feature's page, it leaves the list and every count.
        var answered = await jobs.Routes.App.SendJson("POST", FeaturePage.FinePath(jobs.Project, (Guid)item["run_id"]!, (int)item["position"]!), Contract.Token, "{}");
        Assert.Equal(StatusCodes.Status200OK, answered.Response.StatusCode);
        list = await Waiting(jobs);
        Assert.Empty(list["feature_decisions"]!.AsArray());
        Assert.Equal(0, (int)list["count"]!);
    }

    [Fact]
    public async Task A_decision_can_be_sent_back_once_its_card_has_landed()
    {
        // Its card's report is in but the card has not landed: the decision waits, and cannot be
        // sent back yet, as the send back route would refuse.
        await using (var jobs = await FeaturePage.Feature())
        {
            await FeatureJobs.FirstCommit(jobs);
            await Built.Run(jobs, Built.Prepared(Built.Report()));
            await jobs.Routes.Read(jobs.Project, FeaturePage.User);
            var early = Assert.Single((await Waiting(jobs))["feature_decisions"]!.AsArray())!;
            Assert.False((bool)early["can_send_back"]!);
        }

        // Landed, it can.
        await using var landed = await FeaturePage.Feature();
        await FeaturePage.Landed(landed);
        var late = Assert.Single((await Waiting(landed))["feature_decisions"]!.AsArray())!;
        Assert.True((bool)late["can_send_back"]!);
    }

    [Fact]
    public async Task A_step_waits_once_the_cards_before_it_are_done()
    {
        await using var jobs = await Feature([(11, "Read the sub-issues"), (12, "Order the keys"), (13, "Show each feature")], 12);

        // Card 11 is not done: the step comes later, with what it waits for, and counts nowhere.
        var list = await Waiting(jobs);
        Assert.Empty(list["steps"]!.AsArray());
        var later = Assert.Single(list["later"]!.AsArray())!;
        Assert.Equal((12, "Order the keys", "Waits for Read the sub-issues"), ((int)later["number"]!, (string)later["title"]!, (string)later["waits"]!));
        Assert.Equal(FeaturePage.Parent, (int)later["feature_number"]!);
        Assert.Equal(0, (int)list["count"]!);
        var board = await Board(jobs);
        Assert.Equal(("queued", "Waits for Read the sub-issues"), ((string)Placed(board, 12)["column"]!, (string)Placed(board, 12)["line"]!));
        Assert.Equal(0, NeedsYou(board));

        // Card 11 done: the step can be done now, though card 13 is not.
        await FeatureJobs.SetState(jobs, 11, "done");
        list = await Waiting(jobs);
        Assert.Equal([12], Numbers(list, "steps"));
        Assert.Empty(list["later"]!.AsArray());
        Assert.Equal(1, (int)list["count"]!);
        board = await Board(jobs);
        Assert.Equal(("needs_you", "Nothing blocks it"), ((string)Placed(board, 12)["column"]!, (string)Placed(board, 12)["line"]!));
        Assert.Equal(1, NeedsYou(board));
    }

    [Fact]
    public async Task A_step_after_every_card_waits_once_the_feature_is_merged()
    {
        await using var jobs = await Feature([(11, "Read the sub-issues"), (12, "Rotate the keys")], 12);

        // Before card 11 is done, it waits for it.
        Assert.Equal("Waits for Read the sub-issues", (string)Assert.Single((await Waiting(jobs))["later"]!.AsArray())!["waits"]!);

        // Every card before it done, and none after it: it is under what comes later until the
        // feature is merged, in Queued on the board, and in no count.
        await FeatureJobs.SetState(jobs, 11, "done");
        var list = await Waiting(jobs);
        Assert.Empty(list["steps"]!.AsArray());
        var later = Assert.Single(list["later"]!.AsArray())!;
        Assert.Equal((12, "Can start when the feature is merged"), ((int)later["number"]!, (string)later["waits"]!));
        Assert.Equal(0, (int)list["count"]!);
        var board = await Board(jobs);
        Assert.Equal(("queued", "Can start when the feature is merged"), ((string)Placed(board, 12)["column"]!, (string)Placed(board, 12)["line"]!));

        // Merged, it waits for me.
        await Sql(jobs, $"UPDATE features SET state = 'merged' WHERE project_id = @project AND number = {FeaturePage.Parent}");
        list = await Waiting(jobs);
        Assert.Equal([12], Numbers(list, "steps"));
        Assert.Empty(list["later"]!.AsArray());
        Assert.Equal(1, (int)list["count"]!);
        Assert.Equal("needs_you", (string)Placed(await Board(jobs), 12)["column"]!);
    }

    [Fact]
    public async Task A_step_is_still_read_after_its_feature_is_merged()
    {
        await using var jobs = await Feature([(11, "Read the sub-issues"), (12, "Rotate the keys")], 12);
        await FeatureJobs.SetState(jobs, 11, "done");
        await Sql(jobs, $"UPDATE features SET state = 'merged' WHERE project_id = @project AND number = {FeaturePage.Parent}");

        // The feature's pull request closed its parent as it merged: the parent is no longer picked,
        // and the step is still read, from the project's issues, and still waits for me.
        Merged.Issue(jobs, FeaturePage.Parent, issue => issue with { Open = false, ClosedAt = jobs.Routes.Time.GetUtcNow() });
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        var list = await Waiting(jobs);
        var step = Assert.Single(list["steps"]!.AsArray())!;
        Assert.Equal((12, "Rotate the keys"), ((int)step["number"]!, (string)step["title"]!));
        Assert.Equal(1, (int)list["count"]!);

        // Until its issue is closed, which is the step done.
        Merged.Issue(jobs, 12, issue => issue with { Open = false, ClosedAt = jobs.Routes.Time.GetUtcNow() });
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        list = await Waiting(jobs);
        Assert.Empty(list["steps"]!.AsArray());
        Assert.Empty(list["later"]!.AsArray());
        Assert.Equal(0, (int)list["count"]!);
    }

    [Fact]
    public async Task A_blocked_step_never_waits()
    {
        // A step that is a card on its own, and one that is only an issue, both blocked by an open
        // issue, and a feature's step whose cards before it are done but is blocked.
        await using var jobs = await Jobs.Jobs.Start(
        [
            Jobs.Jobs.Card(1, "Sign the contract", labels: ["devflow", OwnerTask]) with { BlockedBy = [2] },
            Jobs.Jobs.Card(2, "Order the parts", labels: []),
            Jobs.Jobs.Card(3, "Book the room", labels: [OwnerTask]) with { BlockedBy = [2] },
            FeatureJobs.Parent(FeaturePage.Parent, "Dev flow: features", [11, 12, 13]),
            FeatureJobs.Sub(11, "Read the sub-issues"),
            FeatureJobs.Sub(12, "Rotate the keys", blockedBy: [2], labels: [OwnerTask]),
            FeatureJobs.Sub(13, "Show each feature"),
        ]);
        await FeatureJobs.SetState(jobs, 11, "done");

        var list = await Waiting(jobs);
        Assert.Empty(list["steps"]!.AsArray());
        Assert.Equal([1, 3, 12], Numbers(list, "later").Order());
        Assert.All(list["later"]!.AsArray(), later => Assert.Equal("Waits for Order the parts", (string)later!["waits"]!));
        Assert.Equal(0, (int)list["count"]!);
        var board = await Board(jobs);
        foreach (var number in new[] { 1, 3, 12 })
        {
            Assert.Equal(("queued", "Waits for Order the parts"), ((string)Placed(board, number)["column"]!, (string)Placed(board, number)["line"]!));
        }

        Assert.Equal(0, NeedsYou(board));

        // Unblocked, each waits for me.
        Merged.Issue(jobs, 2, issue => issue with { Open = false, ClosedAt = jobs.Routes.Time.GetUtcNow() });
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        list = await Waiting(jobs);
        Assert.Equal([1, 3, 12], Numbers(list, "steps").Order());
        Assert.Equal(3, (int)list["count"]!);
    }

    /// <summary>A feature: 11 my step, first, so it can be done now; 12 built with two decisions for
    /// me, its pull request waiting for my merge; 13 stopped. Five things need me.</summary>
    private static async Task<Jobs.Jobs> FiveThings()
    {
        var jobs = await Feature([(11, "Rotate the keys"), (12, "Read the sub-issues"), (13, "Show each feature")], 11);
        await Merged.Waits(jobs, "always");
        await FeatureJobs.FirstCommit(jobs);
        var report = Built.Report();
        report["decisions"]!.AsArray().Add(new JsonObject
        {
            ["question"] = "Should the count be shown in words?",
            ["chosen"] = "A number",
            ["alternative"] = "Words",
            ["why"] = "It is read at a glance",
            ["for_owner"] = true,
        });
        var built = await Built.Run(jobs, Built.Prepared(report));
        Assert.Equal(12, (int)built["card"]!);
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        Merged.Ci(jobs, (string)built["head_commit"]!, Merged.GreenRuns, Merged.GreenStatuses);
        await Built.Review(jobs, Built.Verdict("approve"));
        await FeatureJobs.SetState(jobs, 13, "stopped");
        return jobs;
    }

    [Fact]
    public async Task The_list_the_attention_the_display_and_the_board_agree()
    {
        await using var jobs = await FiveThings();

        var list = await Waiting(jobs);
        Assert.Equal([12], Numbers(list, "cards"));
        Assert.Equal([13], Numbers(list, "stopped_cards"));
        Assert.Equal(2, list["feature_decisions"]!.AsArray().Count);
        Assert.Equal([11], Numbers(list, "steps"));
        Assert.Equal(5, (int)list["count"]!);

        // The menu's number, Home's, the board's Needs you and the Projects page's are that one.
        var attention = await Get(jobs, "/devflow/api/attention");
        Assert.Equal(5, (int)attention["counts"]!["/devflow"]!);
        var display = await Get(jobs, "/devflow/api/display");
        Assert.Equal(5, (int)display["needs"]!["count"]!);
        Assert.Equal(5, NeedsYou(await Board(jobs)));
        var project = Assert.Single((await Get(jobs, "/devflow/api/projects"))["projects"]!.AsArray())!;
        Assert.Equal(5, (int)project["summary"]!["cards"]!["needs_you"]!);
    }

    [Fact]
    public async Task The_display_sends_the_first_three_and_the_count_of_all()
    {
        await using var jobs = await FiveThings();
        var list = await Waiting(jobs);
        var card = list["cards"]![0]!;
        var name = (string)card["project_name"]!;
        // The list's decisions oldest first, as Needs you draws them; both ended in the one run.
        var decisions = list["feature_decisions"]!.AsArray()
            .OrderBy(each => DateTimeOffset.Parse((string)each!["at"]!, System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds())
            .ToList();
        static string Heading(JsonNode decision) =>
            string.IsNullOrWhiteSpace((string?)decision["question"]) ? (string)decision["chosen"]! : (string)decision["question"]!;
        string DecisionPath(JsonNode decision) =>
            $"/devflow?item=decision/{jobs.Project}/{(int)decision["card_number"]!}/{(string)decision["run_id"]!}/{(int)decision["position"]!}";

        var needs = (await Get(jobs, "/devflow/api/display"))["needs"]!;

        // The count of all five, and the first three in the list's order: the card to merge, then
        // its two decisions; the step and the stopped card come after, and are not sent.
        Assert.Equal((int)list["count"]!, (int)needs["count"]!);
        JsonArray expected =
        [
            new JsonObject
            {
                ["kind"] = "merge",
                ["title"] = "Read the sub-issues",
                ["project"] = name,
                ["feature"] = null,
                ["path"] = $"/devflow?item=card/{jobs.Project}/12",
            },
            .. decisions.Take(2).Select(decision => (JsonNode)new JsonObject
            {
                ["kind"] = "decision",
                ["title"] = Heading(decision!),
                ["project"] = name,
                ["feature"] = (string)decision!["feature_title"]!,
                ["path"] = DecisionPath(decision),
            }),
        ];
        Assert.True(JsonNode.DeepEquals(expected, needs["first"]), needs["first"]!.ToJsonString());
        Assert.Contains("Should the count be shown in words?", needs["first"]!.AsArray().Select(each => (string)each!["title"]!));
    }
}