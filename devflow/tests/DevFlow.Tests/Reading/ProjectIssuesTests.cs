using Dapper;

using DevFlow.CodeHost;
using DevFlow.Reading;

namespace DevFlow.Tests.Reading;

/// <summary>
/// Each read of a project stores every open issue of it and every issue closed in the last 14
/// days, labelled or not, in <c>project_issues</c>, in the transaction that stores its cards, so
/// the board can show a Backlog and a Done that miss nothing; and the open blockers of each open
/// issue carrying the owner's step label. Against the fake and a real Postgres. See "Cards" under
/// "What waits" in devflow/README.md.
/// </summary>
public sealed class ProjectIssuesTests
{
    private const string Owner = "octo-owner";

    private static CancellationToken Ct => Reading.Ct;

    private static FakeIssue Issue(
        int number,
        IReadOnlyList<string>? labels = null,
        bool open = true,
        DateTimeOffset? closedAt = null,
        IReadOnlyList<int>? blockedBy = null,
        IReadOnlyList<string>? assignees = null,
        IReadOnlyList<FakeSubIssue>? subIssues = null) => new(
        number,
        $"Issue {number}",
        Owner,
        labels ?? [],
        $"The body of {number}.",
        new Uri($"https://github.com/Adamniels/Personal-platform/issues/{number}"),
        new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero).AddMinutes(number),
        open,
        blockedBy ?? [],
        [],
        SubIssues: subIssues,
        ClosedAt: closedAt,
        Assignees: assignees);

    private static void Stage(Reading reading, IReadOnlyList<FakeIssue> issues) =>
        reading.Fake.Replace(Reading.Alice, new FakeWorld(
        [
            new FakeInstallation(Reading.Installation, "Adamniels",
            [
                new FakeRepository(Reading.RepositoryId, "Adamniels", "Personal-platform", [], [], [], [], issues),
            ]),
        ]));

    private static async Task<(Reading Reading, Guid Project)> Start()
    {
        var reading = await Reading.Start();
        var project = await reading.Project(Reading.Alice);
        await reading.LinkOwner(Reading.Alice, Owner);
        return (reading, project);
    }

    private static async Task Read(Reading reading, Guid project) =>
        Assert.Equal(ReadResult.Read, await reading.Reader.Read(project, Reading.Alice, Ct));

    /// <summary>The project's stored issues, by number, read as the superuser past row level
    /// security.</summary>
    private static async Task<List<IssueRow>> Issues(Reading reading, Guid project)
    {
        await using var admin = await reading.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<IssueRow>(new CommandDefinition(
            """
            SELECT user_id AS UserId, number AS Number, title AS Title, web_url AS WebUrl, open AS Open, closed_at AS ClosedAt,
                   parent_number AS ParentNumber, sub_issues AS SubIssues, labels AS Labels, assignees AS Assignees,
                   waits_for AS WaitsFor, read_at AS ReadAt
            FROM project_issues WHERE project_id = @project ORDER BY number
            """,
            new { project },
            cancellationToken: Ct))];
    }

    /// <summary>
    /// Closed within the last 14 days is today and the 14 days before it, counted in the user's
    /// zone as every other day Dev flow counts: an issue closed 13 days ago is listed with its
    /// closing time, one closed 15 days ago is not, and one closed in the first hour of the day 14
    /// days back in the user's zone is listed only once that zone is theirs.
    /// </summary>
    [Fact]
    public async Task ClosedIssuesAreTheLast14Days()
    {
        var (reading, project) = await Start();
        await using var owned = reading;
        // 2027-01-15 08:00 UTC, which is 21:00 that day in Auckland, at UTC+13 in summer.
        var now = reading.Time.GetUtcNow();
        Assert.Equal(new DateTimeOffset(2027, 1, 15, 8, 0, 0, TimeSpan.Zero), now);
        var thirteenDays = now.AddDays(-13);
        var fifteenDays = now.AddDays(-15);
        // 2027-01-01 01:00 in Auckland, 14 days back there; 2026-12-31 13:00 in Stockholm, 15 back.
        var firstHourInAuckland = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        Stage(reading,
        [
            Issue(30, open: false, closedAt: thirteenDays),
            Issue(31, open: false, closedAt: fifteenDays),
            Issue(32, open: false, closedAt: firstHourInAuckland),
        ]);

        // The default zone, Stockholm: since its midnight starting 2027-01-01, 23:00 UTC before.
        await Read(reading, project);
        var closed = await Issues(reading, project);
        var listed = Assert.Single(closed);
        Assert.Equal((30, false, thirteenDays.UtcDateTime), (listed.Number, listed.Open, listed.ClosedAt));
        Assert.Contains(reading.Host.Calls, call => call.Operation == "RecentlyClosedIssues" && call.Argument == "2026-12-31T23:00:00.0000000+00:00");

        // Auckland's: since its midnight starting 2027-01-01, 11:00 UTC the day before.
        await DevFlowTime.SetZone(reading.Door, Reading.Alice, "Pacific/Auckland", Ct);
        await Read(reading, project);
        Assert.Equal([30, 32], (await Issues(reading, project)).Select(issue => issue.Number));
        Assert.Contains(reading.Host.Calls, call => call.Operation == "RecentlyClosedIssues" && call.Argument == "2026-12-31T11:00:00.0000000+00:00");
    }

    /// <summary>
    /// Each read replaces the project's stored issues with what it read, every field of each, in
    /// the transaction that stores its cards, so the two never describe different reads; an issue
    /// no longer open or recent is gone. A read whose list of issues fails stores nothing, and the
    /// read is failed as any read is.
    /// </summary>
    [Fact]
    public async Task EachReadStoresTheProjectsIssues()
    {
        var (reading, project) = await Start();
        await using var owned = reading;
        var now = reading.Time.GetUtcNow();
        Stage(reading,
        [
            Issue(40, labels: ["devflow"]),
            Issue(41, labels: ["bug", "priority: high"], assignees: ["octo-owner", "octo-helper"]),
            Issue(42, open: false, closedAt: now.AddDays(-1)),
            Issue(43, subIssues: [new FakeSubIssue(41, null)]),
        ]);

        await Read(reading, project);
        var stored = await Issues(reading, project);
        Assert.Equal([40, 41, 42, 43], stored.Select(issue => issue.Number));
        Assert.All(stored, issue => Assert.Equal(Reading.Alice, issue.UserId));
        var card = stored[0];
        Assert.Equal(("Issue 40", "https://github.com/Adamniels/Personal-platform/issues/40", true, (DateTime?)null, (int?)null, 0),
            (card.Title, card.WebUrl, card.Open, card.ClosedAt, card.ParentNumber, card.SubIssues));
        Assert.Equal(["devflow"], card.Labels);
        Assert.Equal(((int?)null, 1), (stored[3].ParentNumber, stored[3].SubIssues));
        var child = stored[1];
        Assert.Equal((43, 0), (child.ParentNumber, child.SubIssues));
        Assert.Equal(["bug", "priority: high"], child.Labels);
        Assert.Equal(["octo-owner", "octo-helper"], child.Assignees);
        Assert.Empty(child.WaitsFor);
        Assert.Equal((false, now.AddDays(-1).UtcDateTime), (stored[2].Open, stored[2].ClosedAt));

        // Stored with the cards, from the same read: the card's read time is the issues'.
        await using (var admin = await reading.Database.OpenAdmin(Ct))
        {
            var cardRead = await admin.QuerySingleAsync<DateTime>(new CommandDefinition(
                "SELECT read_at FROM cards WHERE project_id = @project AND number = 40", new { project }, cancellationToken: Ct));
            Assert.All(stored, issue => Assert.Equal(cardRead, issue.ReadAt));
        }

        // A list that fails: the read fails, and nothing it read is stored, cards or issues.
        reading.Time.Advance(TimeSpan.FromMinutes(1));
        Stage(reading, [Issue(40, labels: ["devflow"]), Issue(44)]);
        reading.Host.Unavailable["RecentlyClosedIssues"] = true;
        Assert.Equal(ReadResult.Failed, await reading.Reader.Read(project, Reading.Alice, Ct));
        Assert.Equal([40, 41, 42, 43], (await Issues(reading, project)).Select(issue => issue.Number));
        Assert.NotNull((await reading.ReadOf(project))!.LastError);

        // The next read replaces them: 41 and 43 are no longer open, closed with no time staged,
        // 42 is no longer open nor recent, and 44 is new.
        reading.Host.Unavailable.TryRemove("RecentlyClosedIssues", out _);
        reading.Time.Advance(TimeSpan.FromDays(20));
        Stage(reading,
        [
            Issue(40, labels: ["devflow"]),
            Issue(41, open: false),
            Issue(42, open: false, closedAt: now.AddDays(-1)),
            Issue(43, open: false),
            Issue(44),
        ]);
        await Read(reading, project);
        var replaced = await Issues(reading, project);
        Assert.Equal([40, 44], replaced.Select(issue => issue.Number));
        Assert.All(replaced, issue => Assert.Equal(reading.Time.GetUtcNow().UtcDateTime, issue.ReadAt));
    }

    /// <summary>
    /// The open blockers of an open issue carrying the owner's step label, whatever its case, are
    /// read and stored, whether or not it is labelled for Dev flow, so the board can tell a step
    /// something still blocks from one nothing blocks. No other issue's blockers are read: only the
    /// steps need them, and a card's stay with the card.
    /// </summary>
    [Fact]
    public async Task AnOwnerStepsBlockersAreRead()
    {
        var (reading, project) = await Start();
        await using var owned = reading;
        var now = reading.Time.GetUtcNow();
        Stage(reading,
        [
            Issue(20, labels: ["Owner-Task"], blockedBy: [21, 22]),
            Issue(21),
            Issue(22, open: false, closedAt: now.AddDays(-30)),
            Issue(23, labels: ["devflow", "owner-task"], blockedBy: [21]),
            Issue(24, blockedBy: [21]),
            Issue(25, labels: ["owner-task"], open: false, closedAt: now.AddDays(-1), blockedBy: [21]),
            Issue(26, labels: ["owner-task"]),
        ]);

        await Read(reading, project);
        var stored = (await Issues(reading, project)).ToDictionary(issue => issue.Number);
        Assert.Equal([21], stored[20].WaitsFor);
        Assert.Equal([21], stored[23].WaitsFor);
        Assert.Empty(stored[24].WaitsFor);
        Assert.Empty(stored[25].WaitsFor);
        Assert.Empty(stored[26].WaitsFor);

        // Blocked-by is asked of the open steps alone: 23 once more by picking, as a card.
        var asked = reading.Host.Calls.Where(call => call.Operation == "BlockedBy").Select(call => call.Argument).ToList();
        Assert.Equal(["20", "23", "23", "26"], asked.Order(StringComparer.Ordinal));

        // A blocker that closes frees the step at the next read.
        Stage(reading,
        [
            Issue(20, labels: ["Owner-Task"], blockedBy: [21, 22]),
            Issue(21, open: false, closedAt: now),
            Issue(22, open: false, closedAt: now.AddDays(-30)),
        ]);
        await Read(reading, project);
        Assert.Empty((await Issues(reading, project)).Single(issue => issue.Number == 20).WaitsFor);

        // And one the host cannot answer fails the read, as any read does.
        reading.Host.Unavailable["BlockedBy"] = true;
        Assert.Equal(ReadResult.Failed, await reading.Reader.Read(project, Reading.Alice, Ct));
    }

    /// <summary>A stored issue, set by property, since Dapper maps an array column only to a
    /// property.</summary>
    private sealed class IssueRow
    {
        public Guid UserId { get; init; }

        public int Number { get; init; }

        public string Title { get; init; } = "";

        public string WebUrl { get; init; } = "";

        public bool Open { get; init; }

        public DateTime? ClosedAt { get; init; }

        public int? ParentNumber { get; init; }

        public int SubIssues { get; init; }

        public string[] Labels { get; init; } = [];

        public string[] Assignees { get; init; } = [];

        public int[] WaitsFor { get; init; } = [];

        public DateTime ReadAt { get; init; }
    }
}