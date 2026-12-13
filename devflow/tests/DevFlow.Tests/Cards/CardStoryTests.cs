using System.Globalization;

using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Cards;

/// <summary>
/// What a card's story carries for its page beyond its runs, reviews and rounds: a failed run's
/// error output, the tail of what its worker sent, and the repository it is a card of. See "A
/// card's page" in devflow/README.md.
/// </summary>
public sealed class CardStoryTests
{
    [Fact]
    public async Task AFailedRunCarriesItsStderrTail()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(4, "Add the empty state")]);
        // A failure outside the card, whose worker sent 120 lines of stderr, then, once the
        // project's wait after it is over, a build that succeeded with its one line.
        var failure = Built.PreparedFailure(inCard: false, "Claude Code exited with 1");
        failure["stderr"] = string.Join('\n', Enumerable.Range(1, 120).Select(line => string.Create(CultureInfo.InvariantCulture, $"line {line}")));
        await Built.Run(jobs, failure);
        jobs.Routes.Time.Advance(DevFlow.Stops.ProjectWaits.First);
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Built.Run(jobs, Built.Prepared(Built.Report()));

        var (status, card) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/4");

        Assert.Equal(StatusCodes.Status200OK, status);
        var runs = card!["runs"]!.AsArray();
        Assert.Equal(["succeeded", "failed_outside_card"], runs.Select(run => (string)run!["result"]!));
        // The last 50 lines, in order, of the 200 the run stores.
        var tail = ((string)runs[1]!["stderr_tail"]!).Split('\n');
        Assert.Equal(50, tail.Length);
        Assert.Equal("line 71", tail[0]);
        Assert.Equal("line 120", tail[^1]);
        // A run that succeeded carries none, whatever its worker sent.
        Assert.True(runs[0]!.AsObject().ContainsKey("stderr_tail"));
        Assert.Null(runs[0]!["stderr_tail"]);
    }

    [Fact]
    public async Task AFailedCheckCarriesWhatFailed()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(4)]);
        var failed = Built.Prepared(Jobs.Jobs.GoodReport(), checkExit: 1);
        failed["check"]!["failures"] = "Lines 1 to 3 of 9:\nFAIL one\n";
        await Built.Run(jobs, failed);
        jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        // A check that passed carries none, whatever its worker sent.
        var passed = Built.Prepared(Built.Report());
        passed["check"]!["failures"] = "FAIL looks like one\n";
        await Built.Run(jobs, passed);

        var (_, card) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/4");

        var runs = card!["runs"]!.AsArray();
        Assert.Equal(["succeeded", "check_failed"], runs.Select(run => (string)run!["result"]!));
        Assert.Equal("Lines 1 to 3 of 9:\nFAIL one\n", (string)runs[1]!["check"]!["failures"]!);
        Assert.True(runs[0]!["check"]!.AsObject().ContainsKey("failures"));
        Assert.Null(runs[0]!["check"]!["failures"]);
    }

    [Fact]
    public async Task AFailedRunWithNoStderrCarriesItEmpty()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(4)]);
        await Built.Run(jobs, Built.PreparedFailure(inCard: true, "Claude Code exited with 1"));

        var (_, card) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/4");

        Assert.Equal("", (string)card!["runs"]![0]!["stderr_tail"]!);
    }

    [Fact]
    public async Task TokensByTheOneDefinition()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(4)]);
        // A failure that sent no usage, then, once the project's wait after it is over, a build
        // with Claude's usage: 41 in, 18,204 cache writes, 512,870 cache reads and 6,113 out.
        await Built.Run(jobs, Built.PreparedFailure(inCard: false, "Claude Code exited with 1"));
        jobs.Routes.Time.Advance(DevFlow.Stops.ProjectWaits.First);
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Built.Run(jobs, Built.Prepared(Built.Report()));

        var (_, card) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/4");

        var runs = card!["runs"]!.AsArray();
        // Input plus cache writes plus output; the cache reads beside them, never in them.
        Assert.Equal(41 + 18_204 + 6_113, (long)runs[0]!["tokens"]!);
        Assert.Equal(512_870, (long)runs[0]!["cache_reads"]!);
        // A run Claude gave no figures for has none, not 0.
        Assert.Null(runs[1]!["tokens"]);
        Assert.Null(runs[1]!["cache_reads"]);
        // The figures apart are not shown.
        Assert.False(runs[0]!.AsObject().ContainsKey("input_tokens"));
        Assert.False(runs[0]!.AsObject().ContainsKey("output_tokens"));
    }

    [Fact]
    public async Task TheStoryNamesItsRepository()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(4)]);

        var (_, card) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/4");

        Assert.Equal("Adamniels/Personal-platform", (string)card!["repository"]!);
    }

    /// <summary>
    /// A round's replies as the page shows them: each with the label it names and what that label
    /// is, the finding's <c>what</c> or the comment's words, labelled by the one function the brief
    /// and the check use. A report stored before replies named labels, <c>{finding, answer}</c>, is
    /// still read and shown by its own words, with no label; nothing stored is rewritten. As
    /// Settled in the slice "Replies name the finding they answer".
    /// </summary>
    [Fact]
    public async Task OldRepliesStillShow()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(4)]);
        var nit = Built.Finding(blocking: false, file: "web/src/list.css", line: 3, what: "A colour by hand", why: "The tokens hold it");
        await Fixing.Fixed.BuiltAndReviewed(jobs, Built.Verdict("changes", nit, Built.Finding()));
        var ran = await Fixing.Fixed.Fix(jobs, Built.Prepared(Fixing.Fixed.Report(("B1", "Fixed: read on every change."), ("N1", "Left: no token yet."))));
        await Built.Review(jobs, Built.Verdict("approve"));
        var path = $"/devflow/api/projects/{jobs.Project}/cards/4";

        // Each reply beside its label and what the label names.
        var (_, card) = await Built.Get(jobs, path);
        var round = Assert.Single(card!["rounds"]!.AsArray())!;
        Assert.Equal(
            [("B1", "The empty state is read once", "Fixed: read on every change."), ("N1", "A colour by hand", "Left: no token yet.")],
            Replies(round["replies"]!));

        // The same fix's report as one stored before replies named labels.
        const string Old = """[{"finding": "The empty state is read once", "answer": "Fixed, the old way."}]""";
        var run = (Guid)ran["job_id"]!;
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Jobs.Jobs.Ct))
        {
            await Dapper.SqlMapper.ExecuteAsync(admin, "UPDATE runs SET report = jsonb_set(report, '{replies}', @old::jsonb) WHERE id = @run", new { run, old = Old });
        }

        (_, card) = await Built.Get(jobs, path);
        round = Assert.Single(card!["rounds"]!.AsArray())!;
        var reply = Assert.Single(round["replies"]!.AsArray())!;
        Assert.Null(reply["to"]);
        Assert.Equal(("The empty state is read once", "Fixed, the old way."), ((string)reply["about"]!, (string)reply["answer"]!));
        // The page's report reads it too, the fix's being the card's latest.
        Assert.Equal("Fixed, the old way.", (string)card["report"]!["replies"]![0]!["answer"]!);

        // Nothing stored was rewritten.
        await using (var admin = await jobs.Routes.Database.OpenAdmin(Jobs.Jobs.Ct))
        {
            var stored = await Dapper.SqlMapper.QuerySingleAsync<string>(admin, "SELECT report->'replies'->0->>'finding' FROM runs WHERE id = @run", new { run });
            Assert.Equal("The empty state is read once", stored);
        }
    }

    /// <summary>Each reply as <c>(to, about, answer)</c>.</summary>
    private static List<(string?, string?, string)> Replies(System.Text.Json.Nodes.JsonNode replies) =>
        [.. replies.AsArray().Select(reply => ((string?)reply!["to"], (string?)reply["about"], (string)reply["answer"]!))];
}