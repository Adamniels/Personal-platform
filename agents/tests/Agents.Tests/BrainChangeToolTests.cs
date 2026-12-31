using System.Net;
using System.Text.Json.Nodes;

using PlatformAuth;

using static Agents.Tests.ReviewToolCall;

namespace Agents.Tests;

/// <summary>
/// The brain tools at change, against the brain answered from memory: what each sends the brain,
/// and the text it answers. That the brain takes a change token on these routes, refuses a read
/// one, and writes the event's source from the token is the brain's own test,
/// <c>tests/test_agent_levels.py</c> in Brain/.
/// </summary>
public sealed class BrainChangeToolTests
{
    private static readonly Guid Kafka = Guid.Parse("0190a8f0-0000-7000-8000-00000000ca1a");
    private static readonly Guid Streams = Guid.Parse("0190a8f0-0000-7000-8000-0000000057ea");
    private static readonly Guid Relation = Guid.Parse("0190a8f0-0000-7000-8000-0000000000e1");

    [Fact]
    public async Task Brain_record_event_says_it_came_through_an_agent()
    {
        var keyId = Guid.Parse("0190a8f0-0000-7000-8000-00000000a6e7");
        var eventId = Guid.NewGuid();
        var brain = new FakeBrain();
        brain.Answer = sent => sent.Method == "POST" && sent.PathAndQuery == "/brain/api/events"
            ? FakeBrain.Json(HttpStatusCode.Created, BrainReadToolTests.Event(eventId, "worked", $"agent:{keyId}", "2026-12-20T10:00:00Z"))
            : null;
        await using var agents = await Harness.Start(brain: brain);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change, keyId: keyId));

        var text = await Text(client, "brain_record_event", new()
        {
            ["verb"] = "worked",
            ["evidence"] = "Worked through Kafka's consumer groups in a chat.",
            ["topic"] = "kafka",
            ["when"] = "2026-12-20",
            ["precision"] = "day",
        });

        var sent = Assert.Single(brain.Requests);
        Assert.Contains(sent.Token, agents.Core.Issued);
        Assert.False(sent.HasOrigin);
        var body = sent.Body!.AsObject();
        Assert.Equal("worked", (string?)body["verb"]);
        Assert.Equal("kafka", (string?)body["topic"]);
        Assert.Equal("Worked through Kafka's consumer groups in a chat.", (string?)body["evidence"]);
        Assert.Equal("2026-12-20T00:00:00Z", (string?)body["occurred_at"]);
        Assert.Equal("day", (string?)body["occurred_precision"]);
        Assert.Equal("agents", (string?)body["origin"]);
        Assert.True(Guid.TryParse((string?)body["idempotency_key"], out _));
        // The tool sends no source of its own: the brain writes it from the token.
        Assert.False(body.ContainsKey("source"));
        Assert.False(body.ContainsKey("item"));

        // The answer says it came through this agent's key, as the brain recorded it.
        Assert.Contains(eventId.ToString(), text, StringComparison.Ordinal);
        Assert.Contains("through an agent", text, StringComparison.Ordinal);
        Assert.Contains(keyId.ToString(), text, StringComparison.Ordinal);
        Assert.Contains($"agent:{keyId}", text, StringComparison.Ordinal);
        Assert.Contains("https://platform.test/brain/activity", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Brain_record_event_says_why_the_brain_refused()
    {
        var brain = new FakeBrain();
        brain.Answer = sent => sent.PathAndQuery == "/brain/api/events"
            ? FakeBrain.Detail(HttpStatusCode.UnprocessableEntity, "the verb asserted is the owner's, never an agent's to record")
            : null;
        await using var agents = await Harness.Start(brain: brain);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var error = await Error(client, "brain_record_event", new() { ["verb"] = "asserted", ["evidence"] = "He likes Go." });
        Assert.Contains("the verb asserted is the owner's", error, StringComparison.Ordinal);

        var both = await Error(client, "brain_record_event", new() { ["verb"] = "worked", ["evidence"] = "x", ["topic"] = "a", ["entity"] = "b" });
        Assert.Contains("topic or a named thing", both, StringComparison.Ordinal);
        Assert.Single(brain.Requests);
    }

    [Fact]
    public async Task Brain_name_makes_topics_and_named_things_and_links_them()
    {
        var brain = new FakeBrain();
        brain.Answer = sent => (sent.Method, sent.PathAndQuery) switch
        {
            ("POST", "/brain/api/topics") => FakeBrain.Json(HttpStatusCode.Created, FakeBrain.Topic(Kafka, "kafka", "Kafka")),
            ("POST", "/brain/api/entities") => FakeBrain.Json(HttpStatusCode.Created, new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString(),
                ["name"] = "Ledger",
                ["label"] = "project",
                ["created_at"] = "2026-12-20T10:00:00Z",
            }),
            ("GET", "/brain/api/topics") => FakeBrain.Json(HttpStatusCode.OK, new JsonArray(
                FakeBrain.Topic(Kafka, "kafka", "Kafka"),
                FakeBrain.Topic(Streams, "streams", "Streams"))),
            ("GET", "/brain/api/topic-relations") => FakeBrain.Json(HttpStatusCode.OK, new JsonArray(new JsonObject
            {
                ["id"] = Relation.ToString(),
                ["from_topic"] = Streams.ToString(),
                ["to_topic"] = Kafka.ToString(),
                ["kind"] = "broader_than",
                ["created_at"] = "2026-12-20T10:00:00Z",
                ["ended_at"] = null,
            })),
            var (m, p) when m == "POST" && p == $"/brain/api/topics/{Kafka}/broader" => FakeBrain.Json(HttpStatusCode.Created, new JsonObject
            {
                ["id"] = Relation.ToString(),
                ["from_topic"] = Streams.ToString(),
                ["to_topic"] = Kafka.ToString(),
                ["kind"] = "broader_than",
                ["created_at"] = "2026-12-20T10:00:00Z",
                ["ended_at"] = null,
            }),
            var (m, p) when m == "POST" && p == $"/brain/api/topic-relations/{Relation}/end" => FakeBrain.Json(HttpStatusCode.OK, new JsonObject
            {
                ["id"] = Relation.ToString(),
                ["from_topic"] = Streams.ToString(),
                ["to_topic"] = Kafka.ToString(),
                ["kind"] = "broader_than",
                ["created_at"] = "2026-12-20T10:00:00Z",
                ["ended_at"] = "2026-12-20T11:00:00Z",
            }),
            var (m, p) when m == "POST" && p == $"/brain/api/topics/{Kafka}/same-as" => FakeBrain.Detail(HttpStatusCode.UnprocessableEntity, "the target is provisional"),
            _ => null,
        };
        await using var agents = await Harness.Start(brain: brain);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        var made = await Text(client, "brain_name", new() { ["action"] = "topic", ["name"] = "Kafka" });
        Assert.Equal(new JsonObject { ["name"] = "Kafka" }.ToJsonString(), brain.Requests[^1].Body!.ToJsonString());
        Assert.Contains("kafka (Kafka)", made, StringComparison.Ordinal);
        Assert.Contains(Kafka.ToString(), made, StringComparison.Ordinal);
        Assert.Contains("https://platform.test/brain/knowledge/kafka", made, StringComparison.Ordinal);

        var thing = await Text(client, "brain_name", new() { ["action"] = "entity", ["name"] = "Ledger", ["label"] = "project" });
        Assert.Equal("project", (string?)brain.Requests[^1].Body!["label"]);
        Assert.Contains("\"Ledger\"", thing, StringComparison.Ordinal);

        // Topics named by slug, read from the brain's list, and linked.
        var linked = await Text(client, "brain_name", new() { ["action"] = "broader", ["topic"] = "kafka", ["other"] = "streams" });
        Assert.Equal(Streams.ToString(), (string?)brain.Requests[^1].Body!["broader_id"]);
        Assert.Contains("kafka is now under streams", linked, StringComparison.Ordinal);

        // A link taken back: the relation between the two found, either way round, and ended.
        var unlinked = await Text(client, "brain_name", new() { ["action"] = "unlink", ["topic"] = "kafka", ["other"] = "streams" });
        Assert.Equal($"/brain/api/topic-relations/{Relation}/end", brain.Requests[^1].PathAndQuery);
        Assert.Contains("Ended the broader than relation", unlinked, StringComparison.Ordinal);

        // A refusal names the brain's reason; an unknown slug never reaches a change.
        var refused = await Error(client, "brain_name", new() { ["action"] = "same", ["topic"] = "kafka", ["other"] = "streams" });
        Assert.Contains("the target is provisional", refused, StringComparison.Ordinal);
        var unknown = await Error(client, "brain_name", new() { ["action"] = "related", ["topic"] = "kafka", ["other"] = "flink" });
        Assert.Contains("no topic \"flink\"", unknown, StringComparison.Ordinal);
        Assert.DoesNotContain(brain.Requests, r => r.PathAndQuery.EndsWith("/related", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BrainNameRetiresATopic()
    {
        var brain = new FakeBrain();
        brain.Answer = sent => (sent.Method, sent.PathAndQuery) switch
        {
            ("GET", "/brain/api/topics") => FakeBrain.Json(HttpStatusCode.OK, new JsonArray(
                FakeBrain.Topic(Kafka, "kafka", "Kafka"),
                FakeBrain.Topic(Streams, "streams", "Streams"))),
            var (m, p) when m == "POST" && p == $"/brain/api/topics/{Kafka}/retire" => new HttpResponseMessage(HttpStatusCode.NoContent),
            var (m, p) when m == "POST" && p == $"/brain/api/topics/{Streams}/retire" =>
                FakeBrain.Detail(HttpStatusCode.Conflict, "streams is not retired: 2 entries are about it"),
            _ => null,
        };
        await using var agents = await Harness.Start(brain: brain);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Change));

        // By slug, found in the brain's list, and retired by its id, with no body.
        var retired = await Text(client, "brain_name", new() { ["action"] = "retire", ["topic"] = "kafka" });
        var sent = brain.Requests[^1];
        Assert.Equal(("POST", $"/brain/api/topics/{Kafka}/retire"), (sent.Method, sent.PathAndQuery));
        Assert.Null(sent.Body);
        Assert.Contains("Retired the topic kafka", retired, StringComparison.Ordinal);
        Assert.Contains("comes back", retired, StringComparison.Ordinal);
        Assert.Contains("https://platform.test/brain/knowledge", retired, StringComparison.Ordinal);

        // Refused, it says the brain's reason, what is about the topic.
        var refused = await Error(client, "brain_name", new() { ["action"] = "retire", ["topic"] = "streams" });
        Assert.Contains("(409)", refused, StringComparison.Ordinal);
        Assert.Contains("2 entries are about it", refused, StringComparison.Ordinal);
    }
}