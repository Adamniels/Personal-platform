using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Boards;

/// <summary>
/// <c>GET /devflow/api/projects/{id}/board</c>: the board of the caller's project, read from what
/// Dev flow stored after a read of its issues, never from GitHub. See "The board" in
/// devflow/README.md.
/// </summary>
public sealed class BoardRouteTests
{
    private const string Head = "abcdefabcdefabcdefabcdefabcdefabcdefabcd";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PathOf(Guid project) => $"/devflow/api/projects/{project}/board";

    private static FakeIssue Issue(int number, IReadOnlyList<string>? labels = null, IReadOnlyList<int>? subIssues = null, IReadOnlyList<int>? blockedBy = null, bool open = true, DateTimeOffset? closedAt = null) => new(
        number, $"Issue {number}", "octo-owner", labels ?? [], "Build it.",
        new Uri($"https://github.com/Adamniels/Personal-platform/issues/{number}"),
        new DateTimeOffset(2026, 11, 17, 8, number, 0, TimeSpan.Zero), open, blockedBy ?? [], [],
        subIssues is null ? null : [.. subIssues.Select(sub => new FakeSubIssue(sub, null))],
        ClosedAt: closedAt);

    private static void Stage(Routes routes, Guid user, params FakeIssue[] issues) =>
        routes.Fake.Replace(user, new FakeWorld([
            new FakeInstallation(Reading.Reading.Installation, "Adamniels",
            [
                new FakeRepository(Reading.Reading.RepositoryId, "Adamniels", "Personal-platform", [], [], [], [], issues),
            ]),
        ]));

    private static async Task<JsonObject> Board(Routes routes, Guid project)
    {
        var answer = await routes.App.Get(PathOf(project), Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, answer.Response.StatusCode);
        return JsonNode.Parse(await Harness.Body(answer))!.AsObject();
    }

    private static JsonObject CardOf(JsonObject board, int number) =>
        board["lanes"]!.AsArray().SelectMany(lane => lane!["cards"]!.AsArray()).Single(card => (int)card!["number"]! == number)!.AsObject();

    [Fact]
    public async Task TheBoardIsReadFromWhatWasStored()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Routes.User);
        await Reading.Reading.Link(routes.Door, Routes.User, "octo-owner");
        var closed = routes.Time.GetUtcNow().AddDays(-2);
        Stage(
            routes,
            Routes.User,
            // A feature of two cards.
            Issue(10, labels: ["devflow"], subIssues: [12, 11]),
            Issue(11),
            Issue(12),
            // An unlabelled issue with sub-issues, one of them labelled.
            Issue(20, subIssues: [21, 22]),
            Issue(21),
            Issue(22, labels: ["devflow"]),
            // An owner's step something blocks, and what blocks it.
            Issue(30, labels: ["owner-task"], blockedBy: [31]),
            Issue(31),
            // An issue closed by hand two days ago.
            Issue(40, open: false, closedAt: closed),
            // A card on its own, marked for review and high.
            Issue(50, labels: ["devflow", "devflow-review", "priority: high"]));
        await routes.Read(project, Routes.User);

        // Card 12 built and waiting for the merge, 11 under review after a round: the feature has
        // started.
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            var worker = Guid.CreateVersion7();
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO workers (project_id, id, user_id, name, recipe_version, base_image, first_seen_at, last_seen_at)
                VALUES (@project, @worker, @user, 'board-worker', '1', 'base', now(), now());
                INSERT INTO runs (id, project_id, user_id, card_number, worker_id, kind, branch, base, started_at, finished_at, result, run_minutes, head_commit, report)
                VALUES (gen_random_uuid(), @project, @user, 12, @worker, 'build', 'devflow/12', 'main', @started, @started, 'succeeded', 90, @head,
                        '{"summary": "Built.", "decisions": [{"chosen": "A", "for_owner": true}, {"chosen": "B", "for_owner": true}, {"chosen": "C", "for_owner": false}]}');
                UPDATE cards SET state = 'waiting_for_owner', pull_request_number = 90, pull_request_url = 'https://github.com/Adamniels/Personal-platform/pull/90'
                WHERE project_id = @project AND number = 12;
                -- The merge check found everything that must pass, CI among it, held on its head.
                UPDATE cards SET mergeable_commit = @head WHERE project_id = @project AND number = 12;
                UPDATE cards SET state = 'reviewing', fix_rounds = 1 WHERE project_id = @project AND number = 11;
                UPDATE features SET state = 'building' WHERE project_id = @project AND number = 10;
                """,
                new { project, worker, user = Routes.User, started = routes.Time.GetUtcNow().AddHours(-1), head = Head },
                cancellationToken: Ct));
        }

        var board = await Board(routes, project);

        Assert.Equal(
            ["backlog", "queued", "in_progress", "needs_you", "done"],
            board["columns"]!.AsArray().Select(column => (string)column!["key"]!));
        // Backlog: 21, 31 and the whole of 20; queued: 22, 30, which 31 blocks, 50 and the whole of
        // 10; in progress: 11; needs you: the project's number in the list of what needs me, 12 and
        // the two decisions its build marked for me, A and B, read from the report as stored by the
        // merge check's rule, as the feature's page reads them; done: 40.
        Assert.Equal([3, 4, 1, 3, 1], board["columns"]!.AsArray().Select(column => (int)column!["count"]!));
        var lanes = board["lanes"]!.AsArray();
        Assert.Equal([10, 20, null], lanes.Select(lane => (int?)lane!["number"]));

        var feature = lanes[0]!.AsObject();
        Assert.Equal(
            ["actions", "cards", "collapsed", "kind", "merged_on", "number", "progress", "state", "title", "web_url"],
            feature.Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal(("feature", "building", 0, 2), ((string)feature["kind"]!, (string)feature["state"]!, (int)feature["progress"]!["merged"]!, (int)feature["progress"]!["total"]!));
        Assert.Equal([12, 11, 10], feature["cards"]!.AsArray().Select(card => (int)card!["number"]!));
        // Last, the whole feature, which waits for its two cards in their order.
        var whole = CardOf(board, 10);
        Assert.Equal(
            ("The whole feature", false, true, "queued", "Waits for #12 and #11", 0),
            ((string)whole["title"]!, (bool)whole["card"]!, (bool)whole["whole_feature"]!, (string)whole["column"]!, (string)whole["line"]!, whole["actions"]!.AsArray().Count));

        var waiting = CardOf(board, 12);
        Assert.Equal(
            ["actions", "card", "column", "line", "merge", "number", "tags", "title", "web_url", "whole_feature"],
            waiting.Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal(("needs_you", "Approved. Waits for your merge"), ((string)waiting["column"]!, (string)waiting["line"]!));
        // What merging it names and confirms, as "Needs you" says it: the commit, the pull
        // request, its base, and the two decisions marked for the owner, not the third.
        var merge = waiting["merge"]!;
        Assert.Equal(
            (Head, 90, "main", 2),
            ((string)merge["head_commit"]!, (int)merge["pull_request_number"]!, (string)merge["base"]!, (int)merge["decisions"]!));
        Assert.Equal(["review", "merge", "send_back"], waiting["actions"]!.AsArray().Select(action => (string)action!));
        Assert.Equal("Review, round 1 of 3", (string)CardOf(board, 11)["line"]!);
        Assert.Null(CardOf(board, 11)["merge"]);

        Assert.Equal(("not_started", "Issue 20"), ((string)lanes[1]!["state"]!, (string)lanes[1]!["title"]!));
        Assert.Equal([21, 20], lanes[1]!["cards"]!.AsArray().Select(card => (int)card!["number"]!));

        var own = lanes[2]!.AsObject();
        Assert.Equal(("own", "On their own"), ((string)own["kind"]!, (string)own["title"]!));
        Assert.Null(own["number"]);
        Assert.Null(own["progress"]);
        // High first; then the rest oldest first.
        Assert.Equal([50, 22, 30, 31, 40], own["cards"]!.AsArray().Select(card => (int)card!["number"]!));
        Assert.Equal(["For my review", "Priority high"], CardOf(board, 50)["tags"]!.AsArray().Select(tag => (string)tag!));
        Assert.Equal(["Sub-issue of #20"], CardOf(board, 22)["tags"]!.AsArray().Select(tag => (string)tag!));
        Assert.Equal(("queued", "Waits for Issue 31"), ((string)CardOf(board, 30)["column"]!, (string)CardOf(board, 30)["line"]!));
        Assert.Equal(["Your step"], CardOf(board, 30)["tags"]!.AsArray().Select(tag => (string)tag!));
        Assert.Equal(["start", "review", "priority"], CardOf(board, 31)["actions"]!.AsArray().Select(action => (string)action!));
        var day = TimeZoneInfo.ConvertTime(closed, DevFlowTime.DefaultZone).ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(("done", $"Closed by hand · {day}"), ((string)CardOf(board, 40)["column"]!, (string)CardOf(board, 40)["line"]!));
    }

    [Fact]
    public async Task TheBoardIsTheUsersOwn()
    {
        await using var routes = await Routes.Start();
        var bobs = await routes.Project(Routes.Bob);
        await Reading.Reading.Link(routes.Door, Routes.Bob, "octo-owner");
        Stage(routes, Routes.Bob, Issue(1, labels: ["devflow"]));
        await routes.Read(bobs, Routes.Bob);
        await using (var admin = await routes.Database.OpenAdmin(Ct))
        {
            Assert.Equal(1, await admin.QuerySingleAsync<int>(new CommandDefinition("SELECT count(*)::int FROM cards", cancellationToken: Ct)));
        }

        // Another user's project, or none, is 404; without a token, 401.
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.Get(PathOf(bobs), Contract.Token)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await routes.App.Get(PathOf(Guid.CreateVersion7()), Contract.Token)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await routes.App.Get(PathOf(bobs))).Response.StatusCode);

        // A project of the caller's with nothing in it: five empty columns and the last lane.
        var mine = await routes.Project(Routes.User, repository: 9002, name: "other");
        var empty = await Board(routes, mine);
        Assert.All(empty["columns"]!.AsArray(), column => Assert.Equal(0, (int)column!["count"]!));
        var lane = Assert.Single(empty["lanes"]!.AsArray())!;
        Assert.Equal("own", (string)lane["kind"]!);
        Assert.Empty(lane["cards"]!.AsArray());
    }
}