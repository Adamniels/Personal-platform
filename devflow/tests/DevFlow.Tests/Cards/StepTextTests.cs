using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

// The tests are named as the card that asked for them names them, #712, rather than in Dev flow's
// own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Cards;

/// <summary>
/// The text of one of the owner's own steps: kept on its card at each read, for a step alone, and
/// answered by <c>GET /devflow/api/projects/{id}/steps/{number}</c> only while everyone who wrote
/// it is a trusted account of the project. Against real Postgres and the fake code host. See "Your
/// step" in devflow/README.md.
/// </summary>
public sealed class StepTextTests
{
    private const string Friend = "octo-friend";
    private const string Steps = "devflow,owner-task";

    private static readonly DateTimeOffset At = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => Jobs.Jobs.Ct;

    private static string[] Labels(string labels) => labels.Split(',');

    private static FakeIssue Step(int number, string body, string? author = null, IReadOnlyList<IssueEdit>? edits = null, string labels = Steps) =>
        Jobs.Jobs.Card(number, $"Step {number}", body, Labels(labels)) with { Author = author ?? Jobs.Jobs.Owner, Edits = edits ?? [] };

    private static async Task Stage(Jobs.Jobs jobs, params FakeIssue[] issues)
    {
        jobs.Fake.Replace(Jobs.Jobs.User, Jobs.Jobs.World(issues, Jobs.Jobs.ProjectFile()));
        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User));
    }

    private static async Task<JsonObject> Route(Jobs.Jobs jobs, int number)
    {
        var (status, body) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/steps/{number}");
        Assert.Equal(StatusCodes.Status200OK, status);
        return body!.AsObject();
    }

    private static async Task<(string? Text, string? Writers)> Column(Jobs.Jobs jobs, int number)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        var row = await admin.QuerySingleAsync<Kept>(new CommandDefinition(
            "SELECT step_text AS Text, step_writers AS Writers FROM cards WHERE project_id = @project AND number = @number",
            new { project = jobs.Project, number },
            cancellationToken: Ct));
        return (row.Text, row.Writers is null ? null : string.Join(", ", row.Writers));
    }

    private static async Task Trust(Jobs.Jobs jobs, params string[] logins)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        await admin.ExecuteAsync(new CommandDefinition(
            "UPDATE project_settings SET trusted_logins = @logins WHERE project_id = @project",
            new { project = jobs.Project, logins },
            cancellationToken: Ct));
    }

    [Fact]
    public async Task A_steps_text_is_stored_and_follows_an_edit()
    {
        const string first = "## Rotate the keys\n\n1. Open the vault\n2. Run `rotate --all`";
        await using var jobs = await Jobs.Jobs.Start([Step(12, first)]);

        Assert.Equal((first, Jobs.Jobs.Owner), await Column(jobs, 12));
        var step = await Route(jobs, 12);
        Assert.Equal(first, (string?)step["text"]);
        Assert.Null(step["not_trusted"]);
        Assert.Equal(("Step 12", "Personal-platform", "Adamniels", false), ((string)step["title"]!, (string)step["project_name"]!, (string)step["owner"]!, (bool)step["done"]!));
        Assert.Null(step["waits"]);

        // Edited on GitHub, the next read keeps what it says now.
        const string edited = "## Rotate the keys\n\n- [ ] Open the vault\n- [ ] Run `rotate --all --now`";
        await Stage(jobs, Step(12, edited, edits: [new IssueEdit("UCE_1", Jobs.Jobs.Owner, At, EditKind.Body)]));
        Assert.Equal((edited, Jobs.Jobs.Owner), await Column(jobs, 12));
        Assert.Equal(edited, (string?)(await Route(jobs, 12))["text"]);

        // The label taken off, it is no step, and its text goes.
        await Stage(jobs, Step(12, edited, labels: "devflow"));
        Assert.Equal((null, null), await Column(jobs, 12));
        var (status, _) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/steps/12");
        Assert.Equal(StatusCodes.Status404NotFound, status);
    }

    [Fact]
    public async Task A_steps_text_by_someone_not_trusted_is_not_shown()
    {
        // 12 written by the owner and edited by a friend, 13 written by the friend, both trusted
        // when they are read.
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1)]);
        await Trust(jobs, Friend);
        await Stage(jobs,
            Step(12, "Run `make deploy`.", edits: [new IssueEdit("UCE_1", Jobs.Jobs.Owner, At, EditKind.Body), new IssueEdit("UCE_2", Friend, At.AddMinutes(5), EditKind.Body)]),
            Step(13, "Run `make release`.", author: Friend));
        Assert.Equal("Run `make deploy`.", (string?)(await Route(jobs, 12))["text"]);
        Assert.Equal($"{Jobs.Jobs.Owner}, {Friend}", (await Column(jobs, 12)).Writers);

        // The friend no longer trusted, neither text is answered, and each says who wrote it.
        await Trust(jobs);
        foreach (var number in new[] { 12, 13 })
        {
            var step = await Route(jobs, number);
            Assert.Null(step["text"]);
            Assert.Equal(Friend, (string?)step["not_trusted"]);
        }

        // Trusted again, it is.
        await Trust(jobs, "Octo-Friend");
        Assert.Equal("Run `make release`.", (string?)(await Route(jobs, 13))["text"]);
    }

    [Fact]
    public async Task Only_a_steps_text_is_stored()
    {
        var longer = new string('a', 19_999) + "😀" + "more after the cut";
        await using var jobs = await Jobs.Jobs.Start(
        [
            Jobs.Jobs.Card(1, body: "Build the thing of card 1."),
            Step(12, longer),
            // A step that is an issue only, no card: its text is not kept, and its page links to it.
            Step(14, "Only on GitHub.", labels: "owner-task"),
        ]);

        Assert.Equal((null, null), await Column(jobs, 1));
        var (text, _) = await Column(jobs, 12);
        Assert.Equal(longer[..19_999], text);
        var (status, _) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/steps/1");
        Assert.Equal(StatusCodes.Status404NotFound, status);

        var issue = await Route(jobs, 14);
        Assert.Null(issue["text"]);
        Assert.Null(issue["not_trusted"]);
        Assert.Equal("https://github.com/Adamniels/Personal-platform/issues/14", (string)issue["web_url"]!);

        // A step taken up as a card again, its run under way, keeps no text.
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                "UPDATE cards SET state = 'building' WHERE project_id = @project AND number = 12", new { project = jobs.Project }, cancellationToken: Ct));
        }

        Assert.Equal(DevFlow.Reading.ReadResult.Read, await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User));
        Assert.Equal((null, null), await Column(jobs, 12));
    }

    /// <summary>A card's kept text, set by property: Dapper reads <c>text[]</c> as an array no
    /// constructor parameter matches.</summary>
    private sealed class Kept
    {
        public string? Text { get; init; }

        public string[]? Writers { get; init; }
    }
}