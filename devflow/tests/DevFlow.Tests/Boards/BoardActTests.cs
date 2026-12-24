using System.Text.Json;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Tests.Jobs;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Boards;

/// <summary>
/// <c>POST /devflow/api/projects/{id}/board/{number}/{action}</c>: the owner acts on a card or a
/// lane of his board, which Dev flow writes on GitHub as a label put on or taken off, or the issue
/// closed, as him with his linked token and never as the app, only when the board offers it on what
/// is stored, and then reads the project again. Against real Postgres and the fake code host. See
/// "Acting from the page" in devflow/README.md.
/// </summary>
public sealed class BoardActTests
{
    /// <summary>An unlabelled issue with sub-issues 11 and 12: a lane not started.</summary>
    private const int NotStarted = 10;

    /// <summary>A card on its own, queued.</summary>
    private const int OnItsOwn = 20;

    /// <summary>An open issue on its own, no card.</summary>
    private const int Loose = 30;

    /// <summary>The owner's step, nothing blocking it.</summary>
    private const int Step = 40;

    /// <summary>A labelled feature of cards 51 and 52, queued.</summary>
    private const int Feature = 50;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FakeIssue Issue(int number, IReadOnlyList<string>? labels = null, IReadOnlyList<int>? subIssues = null) =>
        Jobs.Jobs.Card(number, labels: labels ?? []) with
        {
            SubIssues = subIssues is null ? null : [.. subIssues.Select(sub => new FakeSubIssue(sub, null))],
        };

    /// <summary>The board's world: every kind of card and lane its actions are offered on.</summary>
    internal static IReadOnlyList<FakeIssue> World(params string[] ownLabels) =>
    [
        Issue(NotStarted, subIssues: [11, 12]),
        Issue(11),
        Issue(12),
        Issue(OnItsOwn, labels: ["devflow", .. ownLabels]),
        Issue(Loose),
        Issue(Step, labels: ["owner-task"]),
        Issue(Feature, labels: ["devflow"], subIssues: [51, 52]),
        Issue(51),
        Issue(52),
    ];

    /// <summary>The owner presses <paramref name="action"/> on the card or lane, as the page will.</summary>
    internal static Task<HttpContext> Act(Jobs.Jobs jobs, int number, string action, object? body = null, Guid? project = null) =>
        jobs.Routes.App.AndRead(jobs.Routes.App.SendJson("POST", $"/devflow/api/projects/{project ?? jobs.Project}/board/{number}/{action}", Contract.Token, JsonSerializer.Serialize(body ?? new { })), project ?? jobs.Project);

    private static FakeIssue IssueAt(Jobs.Jobs jobs, int number) =>
        Assert.Single(jobs.Fake.World(Jobs.Jobs.User).Installations.SelectMany(installation => installation.Repositories)).Issues.Single(issue => issue.Number == number);

    private static IReadOnlyList<FakeWrite> WritesSince(Jobs.Jobs jobs, int before) => [.. jobs.Fake.Writes(Jobs.Jobs.User).Skip(before)];

    [Fact]
    public async Task StartLabelsAFeaturesParent()
    {
        await using var jobs = await Jobs.Jobs.Start(World(), signIn: true);
        Assert.Equal(0, await Features(jobs, NotStarted));
        var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;

        Assert.Equal(StatusCodes.Status204NoContent, (await Act(jobs, NotStarted, "start")).Response.StatusCode);

        // One write, mine and not the app's: the pick-up label on the parent.
        var write = Assert.Single(WritesSince(jobs, before));
        Assert.Equal(("label_added", NotStarted, "devflow", Jobs.Jobs.Owner, (string?)null), (write.Kind, write.Number, write.Label, write.By, write.Purpose));
        Assert.Contains("devflow", IssueAt(jobs, NotStarted).Labels);
        // Read again before the answer: the parent is a labelled feature now.
        Assert.Equal(1, await Features(jobs, NotStarted));
    }

    [Fact]
    public async Task EachActionWritesItsLabel()
    {
        await using var jobs = await Jobs.Jobs.Start(World(), signIn: true);

        // Each row acts on what the one before left, as the owner would on the board.
        var table = new (int Number, string Action, object? Body, string Kind, string? Label)[]
        {
            (Loose, "start", null, "label_added", "devflow"),
            (OnItsOwn, "hold", null, "label_added", "devflow-hold"),
            (OnItsOwn, "release", null, "label_removed", "devflow-hold"),
            (OnItsOwn, "review", null, "label_added", "devflow-review"),
            (OnItsOwn, "unreview", null, "label_removed", "devflow-review"),
            (OnItsOwn, "priority", new { priority = "high" }, "label_added", "priority: high"),
            (OnItsOwn, "back_to_backlog", null, "label_removed", "devflow"),
            (Feature, "hold", null, "label_added", "devflow-hold"),
            (Feature, "release", null, "label_removed", "devflow-hold"),
            (Feature, "review", null, "label_added", "devflow-review"),
            (Feature, "back_to_backlog", null, "label_removed", "devflow"),
        };
        foreach (var (number, action, body, kind, label) in table)
        {
            var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;

            var answer = await Act(jobs, number, action, body);

            Assert.True(answer.Response.StatusCode == StatusCodes.Status204NoContent, $"{action} on #{number}: {answer.Response.StatusCode} {await Harness.Body(answer)}");
            var write = Assert.Single(WritesSince(jobs, before), each => each.Label == label);
            Assert.Equal((kind, number, Jobs.Jobs.Owner, (string?)null), (write.Kind, write.Number, write.By, write.Purpose));
            Assert.All(WritesSince(jobs, before), each => Assert.Equal(Jobs.Jobs.Owner, each.By));
        }
    }

    [Fact]
    public async Task PriorityKeepsOneLabel()
    {
        await using var jobs = await Jobs.Jobs.Start(World("priority: low"), signIn: true);

        Assert.Equal(StatusCodes.Status204NoContent, (await Act(jobs, OnItsOwn, "priority", new { priority = "high" })).Response.StatusCode);
        Assert.Equal(["devflow", "priority: high"], IssueAt(jobs, OnItsOwn).Labels.Order(StringComparer.Ordinal));

        Assert.Equal(StatusCodes.Status204NoContent, (await Act(jobs, OnItsOwn, "priority", new { priority = "low" })).Response.StatusCode);
        Assert.Equal(["devflow", "priority: low"], IssueAt(jobs, OnItsOwn).Labels.Order(StringComparer.Ordinal));

        Assert.Equal(StatusCodes.Status204NoContent, (await Act(jobs, OnItsOwn, "priority", new { priority = "normal" })).Response.StatusCode);
        Assert.Equal(["devflow"], IssueAt(jobs, OnItsOwn).Labels);
        Assert.All(jobs.Fake.Writes(Jobs.Jobs.User), write => Assert.Equal((Jobs.Jobs.Owner, (string?)null), (write.By, write.Purpose)));

        // Normal again, with neither on, is success: a label already off is off.
        Assert.Equal(StatusCodes.Status204NoContent, (await Act(jobs, OnItsOwn, "priority", new { priority = "normal" })).Response.StatusCode);

        // Anything else, or no priority at all, is 422 naming it, with nothing written.
        var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;
        foreach (var body in new object?[] { new { priority = "urgent" }, new { priority = (string?)null }, new { } })
        {
            var problem = await Acting.Acting.Problem(await Act(jobs, OnItsOwn, "priority", body), StatusCodes.Status422UnprocessableEntity);
            Assert.Contains("priority", (string)problem["detail"]!, StringComparison.Ordinal);
        }

        Assert.Equal(before, jobs.Fake.Writes(Jobs.Jobs.User).Count);
    }

    [Fact]
    public async Task DoneClosesTheOwnersStep()
    {
        await using var jobs = await Jobs.Jobs.Start(World(), signIn: true);
        var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;

        Assert.Equal(StatusCodes.Status204NoContent, (await Act(jobs, Step, "done")).Response.StatusCode);

        var write = Assert.Single(WritesSince(jobs, before));
        Assert.Equal(("issue_closed", Step, Jobs.Jobs.Owner, (string?)null), (write.Kind, write.Number, write.By, write.Purpose));
        Assert.False(IssueAt(jobs, Step).Open);
        // Read again: the step is closed in what is stored, so it is in Done.
        Assert.False(await StoredOpen(jobs, Step));
    }

    [Fact]
    public async Task AnActionNotOfferedIsRefused()
    {
        await using var jobs = await Jobs.Jobs.Start(World(), signIn: true);
        await Merging.Merged.Sql(jobs, $"UPDATE cards SET state = 'building' WHERE number = {OnItsOwn}");
        var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;

        // A card that has started, a card of a feature, and the owner's step, none of which offers
        // start; and done on a card that is no step.
        foreach (var (number, action) in new[] { (OnItsOwn, "start"), (51, "start"), (51, "priority"), (Step, "start"), (OnItsOwn, "done") })
        {
            var problem = await Acting.Acting.Problem(await Act(jobs, number, action, action == "priority" ? new { priority = "high" } : null), StatusCodes.Status409Conflict);
            Assert.Equal($"This is not offered for #{number}", (string)problem["title"]!);
        }

        Assert.Equal(before, jobs.Fake.Writes(Jobs.Jobs.User).Count);
    }

    [Fact]
    public async Task TheLinkRefusalsAreTheMergesOnes()
    {
        await using var jobs = await Jobs.Jobs.Start(World(), signIn: true);
        var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;

        // GitHub not answering the link's renewal, which an access token Dev flow holds as expired
        // needs: 503, as merging.
        await Merging.Merged.Sql(jobs, "UPDATE github_accounts SET access_expires_at = '2000-01-01T00:00:00Z'");
        jobs.Fake.SetUnavailable(Jobs.Jobs.User, unavailable: true);
        var unavailable = await Acting.Acting.Problem(await Act(jobs, OnItsOwn, "hold"), StatusCodes.Status503ServiceUnavailable);
        Assert.Equal("GitHub did not answer", (string)unavailable["title"]!);
        jobs.Fake.SetUnavailable(Jobs.Jobs.User, unavailable: false);

        await Merging.Merged.Sql(jobs, "UPDATE github_accounts SET state = 'needs_relink'");
        var expired = await Acting.Acting.Problem(await Act(jobs, OnItsOwn, "hold"), StatusCodes.Status409Conflict);
        Assert.Equal("Your GitHub link has expired", (string)expired["title"]!);

        await Merging.Merged.Sql(jobs, "DELETE FROM github_accounts");
        var unlinked = await Acting.Acting.Problem(await Act(jobs, OnItsOwn, "hold"), StatusCodes.Status409Conflict);
        Assert.Equal("GitHub is not linked", (string)unlinked["title"]!);

        Assert.Equal(before, jobs.Fake.Writes(Jobs.Jobs.User).Count);
        Assert.DoesNotContain("devflow-hold", IssueAt(jobs, OnItsOwn).Labels);
    }

    [Fact]
    public async Task GitHubRefusingOrNotAnsweringTheWriteIsSaid()
    {
        await using var jobs = await Jobs.Jobs.Start(World(), signIn: true);

        // A token GitHub stops taking without Dev flow knowing: refused, with its status and words.
        jobs.Fake.ExpireAccessToken(Jobs.Jobs.User);
        await Merging.Merged.Sql(jobs, "UPDATE github_accounts SET access_expires_at = '2100-01-01T00:00:00Z'");
        var refused = await Acting.Acting.Problem(await Act(jobs, OnItsOwn, "hold"), StatusCodes.Status409Conflict);
        Assert.Equal("GitHub refused the change", (string)refused["title"]!);
        Assert.Contains(FakeCodeHost.BadCredentials, (string)refused["detail"]!, StringComparison.Ordinal);
        Assert.DoesNotContain(jobs.Fake.Writes(Jobs.Jobs.User), write => write.Kind is "label_added" or "label_removed" or "issue_closed");

        // GitHub not answering the write itself: 503, after the project is read again, since it may
        // have been written.
        jobs.Fake.SetUnavailable(Jobs.Jobs.User, unavailable: true);
        var unavailable = await Acting.Acting.Problem(await Act(jobs, OnItsOwn, "hold"), StatusCodes.Status503ServiceUnavailable);
        Assert.Equal("GitHub did not answer", (string)unavailable["title"]!);
        Assert.Contains("read again", (string)unavailable["detail"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnActionIsTheUsersOwn()
    {
        await using var jobs = await Jobs.Jobs.Start(World(), signIn: true);
        var bobs = await jobs.Routes.Project(Reading.Routes.Bob, repository: 9002, name: "bobs");
        await Reading.Reading.Link(jobs.Routes.Door, Reading.Routes.Bob, "bob");
        jobs.Fake.Replace(Reading.Routes.Bob, Jobs.Jobs.World([Issue(OnItsOwn, labels: ["devflow"])], Jobs.Jobs.ProjectFile(), repository: 9002, name: "bobs"));
        await jobs.Routes.Read(bobs, Reading.Routes.Bob);
        var before = jobs.Fake.Writes(Jobs.Jobs.User).Count;

        // Bob's project, a project that does not exist, and an issue my project does not have.
        foreach (var (project, number) in new[] { (bobs, OnItsOwn), (Guid.CreateVersion7(), OnItsOwn), (jobs.Project, 999) })
        {
            var problem = await Acting.Acting.Problem(await Act(jobs, number, "hold", project: project), StatusCodes.Status404NotFound);
            Assert.Equal("No such issue", (string)problem["title"]!);
        }

        // An action that is none of the eight, merge and send_back among them, is no route here.
        foreach (var action in new[] { "merge", "send_back", "close" })
        {
            Assert.Equal(StatusCodes.Status404NotFound, (await Act(jobs, OnItsOwn, action)).Response.StatusCode);
        }

        Assert.Equal(before, jobs.Fake.Writes(Jobs.Jobs.User).Count);
        Assert.Empty(jobs.Fake.Writes(Reading.Routes.Bob));
    }

    private static async Task<int> Features(Jobs.Jobs jobs, int number)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT count(*)::int FROM features WHERE project_id = @project AND number = @number",
            new { project = jobs.Project, number },
            cancellationToken: Ct));
    }

    private static async Task<bool> StoredOpen(Jobs.Jobs jobs, int number)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<bool>(new CommandDefinition(
            "SELECT open FROM project_issues WHERE project_id = @project AND number = @number",
            new { project = jobs.Project, number },
            cancellationToken: Ct));
    }
}