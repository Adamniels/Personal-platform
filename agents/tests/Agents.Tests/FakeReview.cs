using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Agents.Tests;

/// <summary>
/// Review, answered from memory, for the Review tools: it keeps each request, its method, path and
/// query, token and body, and answers what <see cref="Answer"/> says for it, 404 unless a test says
/// otherwise.
/// </summary>
internal sealed class FakeReview : HttpMessageHandler
{
    private readonly ConcurrentQueue<Sent> _sent = new();

    /// <summary>The answer to a request, or null for a 404.</summary>
    public Func<Sent, HttpResponseMessage?> Answer { get; set; } = _ => null;

    /// <summary>Every request, in the order it came.</summary>
    public IReadOnlyList<Sent> Requests => [.. _sent];

    public static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) => new(status)
    {
        Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    /// <summary>A problem document as Review answers one: a 422 names each field broken.</summary>
    public static HttpResponseMessage Problem(HttpStatusCode status, string detail, params (string Field, string Why)[] errors)
    {
        var body = new JsonObject { ["status"] = (int)status, ["title"] = status.ToString(), ["detail"] = detail };
        if (errors.Length > 0)
        {
            var fields = new JsonObject();
            foreach (var (field, why) in errors)
            {
                fields[field] = new JsonArray(why);
            }

            body["errors"] = fields;
        }

        return new HttpResponseMessage(status)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/problem+json"),
        };
    }

    /// <summary>A card as Review answers one.</summary>
    public static JsonObject Card(Guid id, string front, string back, int version = 1, string deck = "Databases", Guid? deckId = null, string due = "2027-01-15T09:00:00Z") => new()
    {
        ["id"] = id.ToString(),
        ["deck"] = new JsonObject { ["id"] = (deckId ?? DeckId).ToString(), ["name"] = deck },
        ["front"] = front,
        ["back"] = back,
        ["topics"] = new JsonArray(new JsonObject { ["slug"] = "postgres", ["name"] = "Postgres" }),
        ["source"] = null,
        ["state"] = "new",
        ["due"] = due,
        ["last_review"] = null,
        ["version"] = version,
        ["created_at"] = "2027-01-15T08:00:00Z",
        ["updated_at"] = "2027-01-15T08:00:00Z",
    };

    /// <summary>The deck every <see cref="Card"/> is in unless a test says otherwise.</summary>
    public static readonly Guid DeckId = Guid.Parse("0190a8f0-0000-7000-8000-0000000000de");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        var sent = new Sent(
            request.Method.Method,
            request.RequestUri!.PathAndQuery,
            request.Headers.Authorization?.Parameter,
            request.Headers.Contains("Origin"),
            body);
        _sent.Enqueue(sent);
        return Answer(sent) ?? Problem(HttpStatusCode.NotFound, "the card does not exist");
    }

    /// <summary>A request as it came: its method, path and query, the bearer token, whether it
    /// carried an <c>Origin</c>, and its JSON body.</summary>
    internal sealed record Sent(string Method, string PathAndQuery, string? Token, bool HasOrigin, JsonNode? Body);
}
/// <summary>What the Review tools' tests share: two card ids, and a tool's call answered with text.</summary>
internal static class ReviewToolCall
{
    public static readonly Guid CardA = Guid.Parse("0190a8f0-0000-7000-8000-00000000000a");
    public static readonly Guid CardB = Guid.Parse("0190a8f0-0000-7000-8000-00000000000b");

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The text <paramref name="tool"/> answers, failing the test when it answers an error.</summary>
    public static async Task<string> Text(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: Ct);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.False(result.IsError == true, text);
        return text;
    }

    /// <summary>The error <paramref name="tool"/> answers, failing the test when it does not.</summary>
    public static async Task<string> Error(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: Ct);
        Assert.True(result.IsError);
        return Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
    }

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}