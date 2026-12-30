using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using static DevFlow.Tests.Features.FeaturePage;

namespace DevFlow.Tests.Features;

/// <summary>
/// <c>POST /devflow/api/projects/{id}/features/{number}/decisions/{run}/{position}/fine</c>:
/// answering a decision a card of a feature marked for the owner "Fine as it is", kept in
/// <c>decision_answers</c> and never written to the code host. See "A feature's page" in
/// devflow/README.md.
/// </summary>
public sealed class DecisionAnswerTests
{
    private static Task<HttpContext> Fine(Jobs.Jobs jobs, Guid project, Guid run, int position, int feature = Parent) =>
        jobs.Routes.App.SendJson("POST", FinePath(project, run, position, feature), Contract.Token, "{}");

    private static async Task<JsonNode> Json(HttpContext response) => JsonNode.Parse(await Harness.Body(response))!;

    /// <summary>The one decision the first card's latest report marked for the owner, as the page
    /// shows it.</summary>
    private static async Task<JsonNode> Decision(Jobs.Jobs jobs)
    {
        var (_, story) = await Built.Get(jobs, PathOf(jobs.Project));
        return Assert.Single(story!["cards"]![0]!["decisions"]!.AsArray())!;
    }

    [Fact]
    public async Task FineAsItIsIsKept()
    {
        await using var jobs = await Feature();
        await Landed(jobs);
        var decision = await Decision(jobs);
        var run = Guid.Parse((string)decision["run_id"]!);
        var position = (int)decision["position"]!;
        var answeredAt = jobs.Routes.Time.GetUtcNow();

        var answered = await Fine(jobs, jobs.Project, run, position);

        Assert.Equal(StatusCodes.Status200OK, answered.Response.StatusCode);
        var answer = await Json(answered);
        Assert.Equal("fine", (string)answer["answer"]!);
        Assert.Equal(answeredAt, DateTimeOffset.Parse((string)answer["answered_at"]!, CultureInfo.InvariantCulture));
        var kept = Assert.Single(await Answers(jobs));
        Assert.Equal((jobs.Project, User, First, run, position, "fine"), (kept.ProjectId, kept.UserId, kept.CardNumber, kept.RunId, kept.Position, kept.Answer));

        // The page shows it answered.
        var shown = (await Decision(jobs))["answer"]!;
        Assert.Equal("fine", (string)shown["answer"]!);
        Assert.Equal(answeredAt, DateTimeOffset.Parse((string)shown["answered_at"]!, CultureInfo.InvariantCulture));

        // Answering again changes nothing: the answer is kept as first given.
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(10));
        var again = await Fine(jobs, jobs.Project, run, position);
        Assert.Equal(StatusCodes.Status200OK, again.Response.StatusCode);
        Assert.Equal(answeredAt, DateTimeOffset.Parse((string)(await Json(again))["answered_at"]!, CultureInfo.InvariantCulture));
        Assert.Equal(answeredAt, new DateTimeOffset(DateTime.SpecifyKind(Assert.Single(await Answers(jobs)).AnsweredAt, DateTimeKind.Utc)));

        // A decision of another user's feature is 404, and nothing is kept for it.
        var bobs = await BobsFeature(jobs);
        Assert.Equal(StatusCodes.Status404NotFound, (await Fine(jobs, bobs, run, position)).Response.StatusCode);
        Assert.Single(await Answers(jobs));
    }

    [Fact]
    public async Task OnlyADecisionThePageShowsIsAnswered()
    {
        await using var jobs = await Feature();
        await Landed(jobs);
        var decision = await Decision(jobs);
        var run = Guid.Parse((string)decision["run_id"]!);

        // The report's decision that is not marked for the owner, one past its last, a run that is
        // not there, another feature's number and a project that is not there: each 404.
        foreach (var (project, at, position, feature) in new[]
        {
            (jobs.Project, run, 0, Parent), (jobs.Project, run, 2, Parent), (jobs.Project, Guid.CreateVersion7(), 1, Parent),
            (jobs.Project, run, 1, 99), (jobs.Project, run, 1, First), (Guid.CreateVersion7(), run, 1, Parent),
        })
        {
            Assert.Equal(StatusCodes.Status404NotFound, (await Fine(jobs, project, at, position, feature)).Response.StatusCode);
        }

        // A run whose report is no longer the card's latest is 409: the page showed an older one.
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                CREATE TEMP TABLE newer AS SELECT * FROM runs WHERE id = @run;
                UPDATE newer SET id = gen_random_uuid(), started_at = started_at + interval '1 hour', finished_at = finished_at + interval '1 hour';
                INSERT INTO runs SELECT * FROM newer;
                """,
                new { run },
                cancellationToken: Ct));
        }

        Assert.Equal(StatusCodes.Status409Conflict, (await Fine(jobs, jobs.Project, run, 1)).Response.StatusCode);
        Assert.Empty(await Answers(jobs));

        // Without a token, 401.
        var anonymous = await jobs.Routes.App.SendJson("POST", FinePath(jobs.Project, run, 1), null, "{}");
        Assert.Equal(StatusCodes.Status401Unauthorized, anonymous.Response.StatusCode);
    }

    [Fact]
    public async Task AnAnswerIsNeverWrittenToTheCodeHost()
    {
        await using var jobs = await Feature();
        await Landed(jobs);
        var decision = await Decision(jobs);
        var world = jobs.Fake.World(User);
        var writes = jobs.Fake.Writes(User).Count;
        var calls = jobs.Routes.Host.Calls.Count;

        var answered = await Fine(jobs, jobs.Project, Guid.Parse((string)decision["run_id"]!), (int)decision["position"]!);

        Assert.Equal(StatusCodes.Status200OK, answered.Response.StatusCode);
        Assert.Same(world, jobs.Fake.World(User));
        Assert.Equal(writes, jobs.Fake.Writes(User).Count);
        Assert.Equal(calls, jobs.Routes.Host.Calls.Count);
    }

    /// <summary>The owner's send back of a decision from the feature's page, a minute after what
    /// came before.</summary>
    private static Task<HttpContext> SendBack(Jobs.Jobs jobs, Guid run, int position)
    {
        Fixing.Fixed.Later(jobs);
        return jobs.Routes.App.AndRead(jobs.Routes.App.SendJson(
            "POST", $"/devflow/api/projects/{jobs.Project}/features/{Parent}/decisions/{run}/{position}/send-back", Contract.Token, JsonSerializer.Serialize(new { comment = "Count them all." })), jobs.Project);
    }

    /// <summary>The landed cards' issues told, as their minute does it, so a landed card can be sent
    /// back.</summary>
    private static Task Tell(Jobs.Jobs jobs) =>
        jobs.Routes.App.Services.GetRequiredService<DevFlow.Merging.LandedCards>().TellPending(jobs.Project, User, Ct);

    /// <summary>Each decision of the first card as the page shows it: its run, its place, what was
    /// chosen and its answer.</summary>
    private static async Task<List<(Guid Run, int Position, string Chosen, string? Answer)>> Shown(Jobs.Jobs jobs)
    {
        var (_, story) = await Built.Get(jobs, PathOf(jobs.Project));
        return [.. story!["cards"]![0]!["decisions"]!.AsArray().Select(each =>
            (Guid.Parse((string)each!["run_id"]!), (int)each["position"]!, (string)each["chosen"]!, (string?)each["answer"]?["answer"]))];
    }

    /// <summary>A decision of an older report that no newer report repeats is the one the page
    /// shows: it is answered fine, and one is sent back; one a newer report repeats is still 409 at
    /// its old run, answered and sent back alike.</summary>
    [Fact]
    public async Task ADecisionOfAnOlderReportIsAnswered()
    {
        await using var jobs = await Ending.Feature(signIn: true);
        await Landed(jobs);
        await Tell(jobs);
        var build = (await jobs.Runs()).Single(run => run.CardNumber == First && run.Kind == "build");
        var fix = await FixDeciding(jobs, 1, Decided("Count only the open habits"), Decided("Keep the count in the header"));
        await FixDeciding(jobs, 2, Decided("  COUNT only the open habits"));

        // The build's, which no fix repeats: answered fine at its own run.
        var answered = await Fine(jobs, jobs.Project, build.Id, 1);
        Assert.Equal(StatusCodes.Status200OK, answered.Response.StatusCode);
        Assert.Equal("fine", (string)(await Json(answered))["answer"]!);

        // The first fix's choice the second made again: 409 at the first fix's run.
        Assert.Equal(StatusCodes.Status409Conflict, (await Fine(jobs, jobs.Project, fix, 0)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict, (await SendBack(jobs, fix, 0)).Response.StatusCode);

        // The first fix's other, which the second does not repeat: sent back at its run.
        Assert.Equal(StatusCodes.Status204NoContent, (await SendBack(jobs, fix, 1)).Response.StatusCode);
        Assert.Equal(
            [(build.Id, 1, "fine"), (fix, 1, "sent_back")],
            (await Answers(jobs)).Select(answer => (answer.RunId, answer.Position, answer.Answer)));
        var shown = await Shown(jobs);
        Assert.Equal(
            [("Show it on every list", "fine"), ("COUNT only the open habits", null), ("Keep the count in the header", "sent_back")],
            shown.Select(each => (each.Chosen, each.Answer)));
    }

    /// <summary>"Fine as it is" holds when a fix makes the same choice again, and answering it again
    /// at the fix's run keeps it as first given; a send back holds only up to its run, so the same
    /// choice made again after it is open again.</summary>
    [Fact]
    public async Task AFineAnswerHoldsWhenAFixRepeatsTheChoice()
    {
        await using var jobs = await Ending.Feature(signIn: true);
        await Landed(jobs);
        await Tell(jobs);
        var build = (await jobs.Runs()).Single(run => run.CardNumber == First && run.Kind == "build");
        var answeredAt = jobs.Routes.Time.GetUtcNow();
        Assert.Equal(StatusCodes.Status200OK, (await Fine(jobs, jobs.Project, build.Id, 1)).Response.StatusCode);

        var fix = await FixDeciding(jobs, 1, Decided("Show it on every list "), Decided("Count only the open habits"));

        Assert.Equal([(fix, 0, "fine"), (fix, 1, (string?)null)], (await Shown(jobs)).Select(each => (each.Run, each.Position, each.Answer)));
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(10));
        var again = await Fine(jobs, jobs.Project, fix, 0);
        Assert.Equal(StatusCodes.Status200OK, again.Response.StatusCode);
        Assert.Equal(answeredAt, DateTimeOffset.Parse((string)(await Json(again))["answered_at"]!, CultureInfo.InvariantCulture));
        Assert.Single(await Answers(jobs));

        // Sent back, then made again by the next fix: open again, at that fix's run.
        Assert.Equal(StatusCodes.Status204NoContent, (await SendBack(jobs, fix, 1)).Response.StatusCode);
        Assert.Equal("sent_back", (await Shown(jobs))[1].Answer);
        var next = await FixDeciding(jobs, 2, Decided("count only the open habits"));

        Assert.Equal(
            [(fix, 0, "fine"), (next, 0, (string?)null)],
            (await Shown(jobs)).Select(each => (each.Run, each.Position, each.Answer)));
        Assert.Equal(StatusCodes.Status200OK, (await Fine(jobs, jobs.Project, next, 0)).Response.StatusCode);
    }
}