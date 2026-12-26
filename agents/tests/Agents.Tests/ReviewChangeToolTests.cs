using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using Agents.Tools;

using ModelContextProtocol.Protocol;

using PlatformAuth;

using static Agents.Tests.ReviewToolCall;

namespace Agents.Tests;

/// <summary>
/// The Review tools at change and everything, against Review answered from memory: what each asks
/// Review, and the text it answers. Whether Review takes the token at each route is Review's own
/// test, <c>AgentLevelTests</c> in review/tests/.
/// </summary>
public sealed class ReviewChangeToolTests
{
    [Fact]
    public async Task Review_save_cards_makes_many_at_once()
    {
        var review = new FakeReview();
        var made = 0;
        review.Answer = sent => (sent.Method, sent.PathAndQuery) switch
        {
            ("GET", "/review/api/decks") => FakeReview.Json(HttpStatusCode.OK, new JsonArray(new JsonObject
            {
                ["id"] = FakeReview.DeckId.ToString(),
                ["name"] = "Databases",
                ["card_count"] = 3,
                ["created_at"] = "2027-01-01T08:00:00Z",
            })),
            ("POST", "/review/api/cards") when (string?)sent.Body!["front"] == "" =>
                FakeReview.Problem(HttpStatusCode.UnprocessableEntity, "One or more validation errors occurred.", ("front", "must be 1 to 4000 characters once trimmed")),
            ("POST", "/review/api/cards") => FakeReview.Json(HttpStatusCode.Created, FakeReview.Card(
                ++made == 1 ? CardA : CardB, (string)sent.Body!["front"]!, (string)sent.Body!["back"]!)),
            ("PATCH", var path) when path == $"/review/api/cards/{CardA}" =>
                FakeReview.Problem(HttpStatusCode.Conflict, "the card has changed since version 1: read it again and make the change from there"),
            _ => null,
        };
        await using var agents = await Harness.Start(review: review);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var text = await Text(client, "review_save_cards", new()
        {
            ["cards"] = Json($$$"""
                [
                  {"deck": "databases", "front": "What is MVCC?", "back": "Multiversion concurrency control.", "topics": [{"slug": "postgres", "name": "Postgres"}]},
                  {"deck": "{{{FakeReview.DeckId}}}", "front": "", "back": "Nothing", "topics": [{"slug": "postgres", "name": "Postgres"}]},
                  {"deck": "{{{FakeReview.DeckId}}}", "front": "What is a WAL?", "back": "A write-ahead log.", "topics": [{"slug": "postgres", "name": "Postgres"}], "source": {"path": "/brain/topics/postgres", "title": "Postgres"}},
                  {"id": "{{{CardA}}}", "version": 1, "back": "MVCC."},
                  {"deck": "Gardening", "front": "When to prune?", "back": "Late winter.", "topics": [{"slug": "pruning", "name": "Pruning"}]}
                ]
                """),
        });

        // One request per card, each new card a POST with the deck's id, the change a PATCH with
        // only what it changes, and the deck's names read once.
        var posts = review.Requests.Where(sent => sent.Method == "POST").ToList();
        Assert.Equal(3, posts.Count);
        Assert.All(posts, post => Assert.Equal(FakeReview.DeckId.ToString(), (string)post.Body!["deck_id"]!));
        Assert.Equal("Multiversion concurrency control.", (string)posts[0].Body!["back"]!);
        Assert.True(JsonNode.DeepEquals(new JsonArray(new JsonObject { ["slug"] = "postgres", ["name"] = "Postgres" }), posts[0].Body!["topics"]));
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["path"] = "/brain/topics/postgres", ["title"] = "Postgres" }, posts[2].Body!["source"]));
        var patch = Assert.Single(review.Requests, sent => sent.Method == "PATCH");
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["version"] = 1, ["back"] = "MVCC." }, patch.Body));
        Assert.Single(review.Requests, sent => sent.Method == "GET");

        // Which were saved, and which failed and why, each by its place in the call.
        Assert.Contains("Saved 2 of 5 cards", text, StringComparison.Ordinal);
        Assert.Contains($"1. Made {CardA}", text, StringComparison.Ordinal);
        Assert.Contains("2. Failed", text, StringComparison.Ordinal);
        Assert.Contains("front: must be 1 to 4000 characters once trimmed", text, StringComparison.Ordinal);
        Assert.Contains($"3. Made {CardB}", text, StringComparison.Ordinal);
        Assert.Contains("4. Failed", text, StringComparison.Ordinal);
        Assert.Contains("has changed since version 1", text, StringComparison.Ordinal);
        Assert.Contains("5. Failed", text, StringComparison.Ordinal);
        Assert.Contains("no deck named \"Gardening\"", text, StringComparison.Ordinal);
        Assert.Contains("https://platform.test/review/cards", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Review_grade_saves_the_grade_given()
    {
        var review = new FakeReview();
        review.Answer = sent => sent.Method == "POST" && sent.PathAndQuery == $"/review/api/cards/{CardA}/grades"
            ? FakeReview.Json(HttpStatusCode.Created, FakeReview.Card(CardA, "What is MVCC?", "Multiversion concurrency control.", version: 3, due: "2027-01-18T10:00:00Z"))
            : null;
        await using var agents = await Harness.Start(review: review);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var text = await Text(client, "review_grade", new() { ["card"] = CardA.ToString(), ["version"] = 2, ["grade"] = "Hard" });

        var sent = Assert.Single(review.Requests);
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["rating"] = 2, ["version"] = 2 }, sent.Body));
        Assert.Contains("Saved Hard", text, StringComparison.Ordinal);
        Assert.Contains("2027-01-18", text, StringComparison.Ordinal);
        Assert.Contains("version 3", text, StringComparison.Ordinal);

        // Each of the four, by name or number.
        foreach (var (said, rating) in new[] { ("again", 1), ("2", 2), ("GOOD", 3), ("4", 4) })
        {
            await Text(client, "review_grade", new() { ["card"] = CardA.ToString(), ["version"] = 2, ["grade"] = said });
            Assert.Equal(rating, (int)review.Requests[^1].Body!["rating"]!);
        }

        // Anything else is no grade, and nothing is saved.
        var count = review.Requests.Count;
        var refused = await client.CallToolAsync("review_grade", new Dictionary<string, object?> { ["card"] = CardA.ToString(), ["version"] = 2, ["grade"] = "pass" }, cancellationToken: Ct);
        Assert.True(refused.IsError);
        Assert.Contains("Again, Hard, Good or Easy", Assert.IsType<TextContentBlock>(Assert.Single(refused.Content)).Text, StringComparison.Ordinal);
        Assert.Equal(count, review.Requests.Count);

        // Its description tells the model the grade is the owner's to give.
        var grade = (await client.ListToolsAsync(cancellationToken: Ct)).Single(tool => tool.Name == "review_grade");
        Assert.Contains("never pick", grade.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Review_delete_carries_requires_user_interaction()
    {
        var review = new FakeReview();
        review.Answer = sent => sent.Method == "DELETE" ? new HttpResponseMessage(HttpStatusCode.NoContent) : null;
        await using var agents = await Harness.Start(review: review);

        await using var everything = await agents.Connect(agents.Core.NewKey(Level.Everything));
        var listed = (await everything.ListToolsAsync(cancellationToken: Ct)).ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        var meta = listed["review_delete"].ProtocolTool.Meta;
        Assert.NotNull(meta);
        Assert.True(meta.TryGetPropertyValue(ToolLevels.RequiresUserInteraction, out var mark));
        Assert.Equal(JsonValueKind.True, mark!.GetValueKind());
        // The only Review tool that asks every time.
        foreach (var name in new[] { "review_queue", "review_find", "review_save_cards", "review_save_deck", "review_grade" })
        {
            Assert.False(listed[name].ProtocolTool.Meta?.ContainsKey(ToolLevels.RequiresUserInteraction) ?? false, name);
        }

        // A change key does not see it.
        await using var change = await agents.Connect(agents.Core.NewKey(Level.Change));
        var forChange = (await change.ListToolsAsync(cancellationToken: Ct)).Select(tool => tool.Name).ToList();
        Assert.DoesNotContain("review_delete", forChange);
        Assert.Contains("review_save_cards", forChange);

        // It deletes the card or the deck named.
        Assert.Contains("Deleted the card", await Text(everything, "review_delete", new() { ["card"] = CardA.ToString() }), StringComparison.Ordinal);
        Assert.Contains("Deleted the deck", await Text(everything, "review_delete", new() { ["deck"] = FakeReview.DeckId.ToString() }), StringComparison.Ordinal);
        Assert.Equal(
            [$"DELETE /review/api/cards/{CardA}", $"DELETE /review/api/decks/{FakeReview.DeckId}"],
            review.Requests.Select(sent => $"{sent.Method} {sent.PathAndQuery}"));
    }

    [Fact]
    public async Task Review_save_deck_makes_and_renames()
    {
        var review = new FakeReview();
        review.Answer = sent => (sent.Method, sent.PathAndQuery) switch
        {
            ("POST", "/review/api/decks") => FakeReview.Json(HttpStatusCode.Created, new JsonObject
            {
                ["id"] = FakeReview.DeckId.ToString(),
                ["name"] = (string)sent.Body!["name"]!,
                ["card_count"] = 0,
                ["created_at"] = "2027-01-01T08:00:00Z",
            }),
            ("PATCH", _) => FakeReview.Problem(HttpStatusCode.Conflict, "a deck named \"Postgres\" exists, in some letter case"),
            _ => null,
        };
        await using var agents = await Harness.Start(review: review);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var made = await Text(client, "review_save_deck", new() { ["name"] = "Databases" });
        Assert.Contains($"Made the deck \"Databases\", {FakeReview.DeckId}", made, StringComparison.Ordinal);

        var clash = await client.CallToolAsync("review_save_deck", new Dictionary<string, object?> { ["id"] = FakeReview.DeckId.ToString(), ["name"] = "Postgres" }, cancellationToken: Ct);
        Assert.True(clash.IsError);
        Assert.Contains("exists", Assert.IsType<TextContentBlock>(Assert.Single(clash.Content)).Text, StringComparison.Ordinal);
    }
}