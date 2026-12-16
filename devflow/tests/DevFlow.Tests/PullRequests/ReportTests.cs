using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Briefs;
using DevFlow.Protocol;
using DevFlow.PullRequests;

namespace DevFlow.Tests.PullRequests;

/// <summary>
/// What the report's <c>looked</c> becomes for the people and the agent who read it, as Settled in
/// the slice "The developer checks its own pages": a page the developer did not look at itself is
/// marked "The agent did not look at this page" in the pull request body, and the reviewer's brief
/// says to weigh it; it does not stop the card by itself. The card's page marks it the same way,
/// in devflow/web/src/card.test.tsx. See "Screenshots" in devflow/README.md.
/// </summary>
public sealed class ReportTests
{
    /// <summary><c>pictures</c>, the names of the pictures the project's tests took that show what
    /// the card changed: a run's report must write it, as every field, while a report stored before
    /// it still reads, with none; nothing stored is rewritten. Its names are data, held to a
    /// picture's name by the schema the agent answers in. See "Screenshots" in devflow/README.md.</summary>
    [Fact]
    public void AReportStoredBeforePicturesStillReads()
    {
        var json = Jobs.Jobs.GoodReport();
        json["pictures"] = new JsonArray("board-whole-feature", "board");
        Assert.True(Report.TryRead(JsonSerializer.SerializeToElement(json), out var read, out var error), error);
        Assert.Equal(["board-whole-feature", "board"], read.Pictures);
        Assert.True(Report.TryReadStored(JsonSerializer.SerializeToElement(json), out var stored));
        Assert.Equal(["board-whole-feature", "board"], stored.Pictures);

        json.Remove("pictures");
        var before = JsonSerializer.SerializeToElement(json);
        Assert.False(Report.TryRead(before, out _, out error));
        Assert.Contains("pictures", error, StringComparison.Ordinal);
        Assert.True(Report.TryReadStored(before, out stored));
        Assert.Empty(stored.Pictures);
        Assert.Equal("Added the empty state to the habits list.", stored.Summary);

        json["pictures"] = new JsonArray("board", null);
        Assert.False(Report.TryRead(JsonSerializer.SerializeToElement(json), out _, out error));
        Assert.StartsWith("pictures", error, StringComparison.Ordinal);

        // The schema holds each name to a picture's, without its size, and the pictures to a list.
        var schema = Report.Schema()["properties"]!["pictures"]!;
        Assert.Equal("array", (string)schema["type"]!);
        Assert.Equal(PageShots.PagePattern, (string)schema["items"]!["pattern"]!);
        Assert.Equal(PageShots.MostNameLength, (int)schema["items"]!["maxLength"]!);
        Assert.Contains("pictures", Report.Schema()["required"]!.AsArray().Select(name => (string)name!));
    }

    [Fact]
    public void AStoredReportWithAPlaceholderStillReads()
    {
        // The pattern on a page's path is the schema's alone, as Settled in the slice "A report's
        // pages are paths a fresh start can open": reading stays as lenient as before, so a report
        // stored with a placeholder still reads, and the worker's own check names the path.
        var json = Jobs.Jobs.GoodReport();
        json["pages"] = new JsonArray(
            new JsonObject { ["path"] = "/horses/<Pysen's id>/plan", ["why"] = "The plan shows there", ["looked"] = true });
        var report = JsonSerializer.SerializeToElement(json);

        Assert.True(Report.TryRead(report, out var read, out var error), error);
        Assert.Equal("/horses/<Pysen's id>/plan", Assert.Single(read.Pages).Path);
        Assert.True(Report.TryReadStored(report, out var stored));
        Assert.Equal("/horses/<Pysen's id>/plan", Assert.Single(stored.Pages).Path);
    }

    [Fact]
    public void APageNotLookedAtIsShown()
    {
        var json = Jobs.Jobs.GoodReport();
        json["pages"] = new JsonArray(
            new JsonObject { ["path"] = "/habits", ["why"] = "The empty state shows there", ["looked"] = true },
            new JsonObject { ["path"] = "/settings", ["why"] = "The toggle moved", ["looked"] = false });
        Assert.True(Report.TryRead(JsonSerializer.SerializeToElement(json), out var report, out var error), error);

        var body = PullRequestText.Body(new PullRequestSource(4, Guid.NewGuid(), report, "npm test", "0123456789abcdef", 0));

        // Under Verification, each page with why, the one not looked at marked.
        var verification = body[body.IndexOf("## Verification", StringComparison.Ordinal)..body.IndexOf("## Follow ups", StringComparison.Ordinal)];
        Assert.Contains(
            """
            The pages the change affects:

            - `/habits`: The empty state shows there.
            - `/settings`: The toggle moved. **The agent did not look at this page.**

            """,
            verification,
            StringComparison.Ordinal);

        // A report naming no pages says nothing of them.
        json["pages"] = new JsonArray();
        Assert.True(Report.TryRead(JsonSerializer.SerializeToElement(json), out var none, out _));
        Assert.DoesNotContain("The pages the change affects", PullRequestText.Body(new PullRequestSource(4, Guid.NewGuid(), none, "npm test", "0123456789abcdef", 0)), StringComparison.Ordinal);

        // The reviewer weighs a page the developer did not look at, and it blocks nothing by itself.
        var brief = Brief.Reviewer(new BriefCard(4, "A card", "Its body."), new ReviewFacts("0123456789abcdef", "devflow/4-a-card", "main"));
        Assert.Contains("`looked` false", brief, StringComparison.Ordinal);
        Assert.Contains("weigh it", brief, StringComparison.Ordinal);
        Assert.Contains("does not block the commit by itself", brief, StringComparison.Ordinal);
    }

    /// <summary>
    /// A reply names the label of what it answers, as Settled in the slice "Replies name the finding
    /// they answer": it is <c>{to, answer}</c>, <c>to</c> a label's form, and <c>finding</c> is gone
    /// from the form for new reports. A stored report keeps its old replies, read by
    /// <see cref="Report.TryReadStored"/>, see <c>CardStoryTests.OldRepliesStillShow</c>.
    /// </summary>
    [Fact]
    public void AReplyNamesALabel()
    {
        var json = Jobs.Jobs.GoodReport();
        json["replies"] = new JsonArray(
            new JsonObject { ["to"] = "B1", ["answer"] = "Fixed: it is read on every change." },
            new JsonObject { ["to"] = "N12", ["answer"] = "Left: the name is the codebase's." },
            new JsonObject { ["to"] = "C1", ["answer"] = "Renamed it EmptyList." });
        Assert.True(Report.TryRead(JsonSerializer.SerializeToElement(json), out var report, out var error), error);
        Assert.Equal(
            [("B1", "Fixed: it is read on every change."), ("N12", "Left: the name is the codebase's."), ("C1", "Renamed it EmptyList.")],
            report.Replies.Select(reply => (reply.To, reply.Answer)));

        // A `to` that is not a label's form does not match the form.
        foreach (var to in new[] { "", "B0", "B01", "b1", "X1", "B", "1", " B1", "B1 ", "The empty state is read once" })
        {
            json["replies"] = new JsonArray(new JsonObject { ["to"] = to, ["answer"] = "Fixed." });
            Assert.False(Report.TryRead(JsonSerializer.SerializeToElement(json), out _, out var wrong), to);
            Assert.StartsWith("replies:", wrong, StringComparison.Ordinal);
        }

        // Nor does a reply that names its finding in words, as replies did before, with or without a `to`.
        json["replies"] = new JsonArray(new JsonObject { ["finding"] = "The empty state is read once", ["answer"] = "Fixed." });
        Assert.False(Report.TryRead(JsonSerializer.SerializeToElement(json), out _, out _));
        json["replies"] = new JsonArray(new JsonObject { ["to"] = "B1", ["finding"] = "The empty state is read once", ["answer"] = "Fixed." });
        Assert.False(Report.TryRead(JsonSerializer.SerializeToElement(json), out _, out _));

        // The schema the agent is given asks for `to` and `answer`, and nothing else.
        var reply = Report.Schema()["properties"]!["replies"]!["items"]!;
        Assert.Equal(["answer", "to"], reply["properties"]!.AsObject().Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal(["answer", "to"], reply["required"]!.AsArray().Select(name => (string)name!).Order(StringComparer.Ordinal));
    }
}