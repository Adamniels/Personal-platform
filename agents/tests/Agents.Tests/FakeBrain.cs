using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Agents.Tests;

/// <summary>
/// The brain, answered from memory, for the brain tools: it keeps each request, its method, path
/// and query, token and body, and answers what <see cref="Answer"/> says for it, a 404 in the
/// brain's own shape unless a test says otherwise.
/// </summary>
internal sealed class FakeBrain : HttpMessageHandler
{
    private readonly ConcurrentQueue<FakeReview.Sent> _sent = new();

    /// <summary>The answer to a request, or null for a 404.</summary>
    public Func<FakeReview.Sent, HttpResponseMessage?> Answer { get; set; } = _ => null;

    /// <summary>Every request, in the order it came.</summary>
    public IReadOnlyList<FakeReview.Sent> Requests => [.. _sent];

    public static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) => FakeReview.Json(status, body);

    /// <summary>A refusal as the brain answers one, <c>{"detail": ...}</c>.</summary>
    public static HttpResponseMessage Detail(HttpStatusCode status, string detail) =>
        Json(status, new JsonObject { ["detail"] = detail });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        var sent = new FakeReview.Sent(
            request.Method.Method,
            request.RequestUri!.PathAndQuery,
            request.Headers.Authorization?.Parameter,
            request.Headers.Contains("Origin"),
            body);
        _sent.Enqueue(sent);
        return Answer(sent) ?? Detail(HttpStatusCode.NotFound, "Not Found");
    }

    /// <summary>A topic as the brain lists one.</summary>
    public static JsonObject Topic(Guid id, string slug, string name, string state = "canonical", Guid? aliasOf = null) => new()
    {
        ["id"] = id.ToString(),
        ["slug"] = slug,
        ["name"] = name,
        ["state"] = state,
        ["alias_of"] = aliasOf?.ToString(),
        ["resolves_to"] = (aliasOf ?? id).ToString(),
        ["created_at"] = "2026-12-01T09:00:00Z",
    };

    /// <summary>An item as the brain's lists give one.</summary>
    public static JsonObject Item(Guid id, string kind, string content, string status = "active") => new()
    {
        ["id"] = id.ToString(),
        ["lineage_id"] = id.ToString(),
        ["kind"] = kind,
        ["store"] = kind switch { "profile" => "profile", "rule" => "procedural", "history" => "reported_history", _ => "semantic" },
        ["nature"] = kind == "history" ? "record" : "claim",
        ["provenance"] = "asserted",
        ["content"] = content,
        ["value"] = null,
        ["category"] = kind == "profile" ? "values" : null,
        ["details"] = new JsonObject(),
        ["occurred_at"] = null,
        ["occurred_precision"] = null,
        ["status"] = status,
        ["inactive_reason"] = status == "active" ? null : "superseded",
        ["created_at"] = "2026-12-01T09:00:00Z",
        ["created_by_event"] = Guid.NewGuid().ToString(),
        ["topics"] = new JsonArray(new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["slug"] = "postgres", ["name"] = "Postgres" }),
        ["entities"] = new JsonArray(),
    };
}