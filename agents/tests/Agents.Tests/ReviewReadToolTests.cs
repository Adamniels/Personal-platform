using System.Net;
using System.Text.Json.Nodes;

using PlatformAuth;

using static Agents.Tests.ReviewToolCall;

namespace Agents.Tests;

/// <summary>
/// The Review tools at read, against Review answered from memory: what each asks Review, and the
/// text it answers. Whether Review takes the token at each route is Review's own test,
/// <c>AgentLevelTests</c> in review/tests/.
/// </summary>
public sealed class ReviewReadToolTests
{
    [Fact]
    public async Task Review_queue_answers_as_text_with_links()
    {
        var review = new FakeReview();
        var due = FakeReview.Card(CardA, "What is MVCC?", "Multiversion concurrency control.", version: 2, due: "2027-01-15T09:00:00Z");
        due["previews"] = new JsonObject
        {
            ["again"] = "2027-01-15T10:01:00Z",
            ["hard"] = "2027-01-15T10:06:00Z",
            ["good"] = "2027-01-15T10:10:00Z",
            ["easy"] = "2027-01-18T10:00:00Z",
        };
        review.Answer = sent => sent.Method == "GET" && sent.PathAndQuery == "/review/api/queue"
            ? FakeReview.Json(HttpStatusCode.OK, new JsonObject
            {
                ["cards"] = new JsonArray(due),
                ["total"] = 1,
                ["as_of"] = "2027-01-15T10:00:00Z",
                ["next_due"] = "2027-01-16T08:00:00Z",
            })
            : null;
        await using var agents = await Harness.Start(review: review);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Read));

        var text = await Text(client, "review_queue", []);

        // Called with the agent's token, as the MCP service calls every service.
        var sent = Assert.Single(review.Requests);
        Assert.Contains(sent.Token, agents.Core.Issued);
        Assert.False(sent.HasOrigin);
        // Text for a model, never Review's JSON.
        Assert.DoesNotContain("\"front\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", text, StringComparison.Ordinal);
        Assert.Contains("1 card is due", text, StringComparison.Ordinal);
        Assert.Contains("What is MVCC?", text, StringComparison.Ordinal);
        Assert.Contains("Multiversion concurrency control.", text, StringComparison.Ordinal);
        Assert.Contains(CardA.ToString(), text, StringComparison.Ordinal);
        Assert.Contains("version 2", text, StringComparison.Ordinal);
        Assert.Contains("Databases", text, StringComparison.Ordinal);
        Assert.Contains("postgres", text, StringComparison.Ordinal);
        // When each grade would bring it back, from Review's own previews.
        Assert.Contains("Good in 10 minutes", text, StringComparison.Ordinal);
        Assert.Contains("Easy in 3 days", text, StringComparison.Ordinal);
        // Links to the card and its deck in Review.
        Assert.Contains("https://platform.test/review/cards", text, StringComparison.Ordinal);
        Assert.Contains($"https://platform.test/review/study?deck={FakeReview.DeckId}", text, StringComparison.Ordinal);
        // How to quiz the owner, and that the grade is his.
        Assert.Contains("review_grade", text, StringComparison.Ordinal);
        Assert.Contains("never pick", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Review_find_reads_cards_and_decks()
    {
        var review = new FakeReview();
        review.Answer = sent => sent.PathAndQuery switch
        {
            "/review/api/decks" => FakeReview.Json(HttpStatusCode.OK, new JsonArray(new JsonObject
            {
                ["id"] = FakeReview.DeckId.ToString(),
                ["name"] = "Databases",
                ["card_count"] = 2,
                ["created_at"] = "2027-01-01T08:00:00Z",
            })),
            var path when path == $"/review/api/cards?deck={FakeReview.DeckId}&topic=postgres" => FakeReview.Json(HttpStatusCode.OK, new JsonArray(
                FakeReview.Card(CardA, "What is MVCC?", "Multiversion concurrency control."),
                FakeReview.Card(CardB, "What is a WAL?", "A write-ahead log."))),
            var path when path == $"/review/api/cards/{CardB}" => FakeReview.Json(HttpStatusCode.OK, FakeReview.Card(CardB, "What is a WAL?", "A write-ahead log.")),
            _ => null,
        };
        await using var agents = await Harness.Start(review: review);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Read));

        var decks = await Text(client, "review_find", new() { ["what"] = "decks" });
        Assert.Contains("Databases", decks, StringComparison.Ordinal);
        Assert.Contains("2 cards", decks, StringComparison.Ordinal);
        Assert.Contains($"https://platform.test/review/study?deck={FakeReview.DeckId}", decks, StringComparison.Ordinal);

        // A deck by its name, narrowed by a topic and by text in the front or back.
        var found = await Text(client, "review_find", new() { ["deck"] = "Databases", ["topic"] = "postgres", ["text"] = "write-ahead" });
        Assert.Contains("What is a WAL?", found, StringComparison.Ordinal);
        Assert.DoesNotContain("What is MVCC?", found, StringComparison.Ordinal);

        var one = await Text(client, "review_find", new() { ["card"] = CardB.ToString() });
        Assert.Contains("A write-ahead log.", one, StringComparison.Ordinal);
        Assert.Contains("https://platform.test/review/cards", one, StringComparison.Ordinal);

        var missing = await client.CallToolAsync("review_find", new Dictionary<string, object?> { ["card"] = CardA.ToString() }, cancellationToken: Ct);
        Assert.True(missing.IsError);
    }

}