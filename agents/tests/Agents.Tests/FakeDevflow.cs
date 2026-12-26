using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Agents.Tests;

/// <summary>
/// Dev flow, answered from memory, for the Dev flow tools: it keeps each request with its body, answers what <see cref="Answer"/> says, and answers a GET
/// of a path in <see cref="Routes"/> with its JSON, the owner's one project at
/// <c>/devflow/api/projects</c> unless a test says otherwise, and everything else with a 404 problem
/// document, as Dev flow answers one.
/// </summary>
internal sealed class FakeDevflow : HttpMessageHandler
{
    public static readonly Guid ProjectId = Guid.Parse("0190a8f0-0000-7000-8000-0000000000f1");

    private readonly ConcurrentQueue<FakeReview.Sent> _sent = new();

    public FakeDevflow() =>
        Routes["/devflow/api/projects"] = new JsonObject
        {
            ["projects"] = new JsonArray(new JsonObject { ["id"] = ProjectId.ToString(), ["owner"] = "Adamniels", ["name"] = "Personal-platform" }),
        };

    /// <summary>The answer to a request, checked before <see cref="Routes"/>, or null for what
    /// they say.</summary>
    public Func<FakeReview.Sent, HttpResponseMessage?> Answer { get; set; } = _ => null;

    /// <summary>How long Dev flow takes to answer a request, as a route that waits by design does:
    /// none unless a test says.</summary>
    public Func<FakeReview.Sent, TimeSpan> Delay { get; set; } = _ => TimeSpan.Zero;

    /// <summary>What a GET of each path and query answers, with 200.</summary>
    public ConcurrentDictionary<string, JsonNode> Routes { get; } = new(StringComparer.Ordinal);

    /// <summary>Every request, in the order it came.</summary>
    public IReadOnlyList<FakeReview.Sent> Requests => [.. _sent];

    /// <summary>A path under the one project.</summary>
    public static string Project(string rest) => $"/devflow/api/projects/{ProjectId}{rest}";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery;
        var json = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        var sent = new FakeReview.Sent(request.Method.Method, path, request.Headers.Authorization?.Parameter, request.Headers.Contains("Origin"), json);
        _sent.Enqueue(sent);
        if (Delay(sent) is var delay && delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, cancellationToken);
        }

        if (Answer(sent) is { } answer)
        {
            return answer;
        }

        if (request.Method == HttpMethod.Get && Routes.TryGetValue(path, out var body))
        {
            return FakeReview.Json(HttpStatusCode.OK, body.DeepClone());
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent(
                new JsonObject { ["status"] = 404, ["title"] = "No such card", ["detail"] = "You have no card with that number in that project." }.ToJsonString(),
                Encoding.UTF8,
                "application/problem+json"),
        };
    }
}