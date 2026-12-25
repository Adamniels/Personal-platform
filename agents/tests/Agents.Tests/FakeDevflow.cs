using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Agents.Tests;

/// <summary>
/// Dev flow, answered from memory, for the Dev flow tools: it keeps each request, and answers a GET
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

    /// <summary>What a GET of each path and query answers, with 200.</summary>
    public ConcurrentDictionary<string, JsonNode> Routes { get; } = new(StringComparer.Ordinal);

    /// <summary>Every request, in the order it came.</summary>
    public IReadOnlyList<FakeReview.Sent> Requests => [.. _sent];

    /// <summary>A path under the one project.</summary>
    public static string Project(string rest) => $"/devflow/api/projects/{ProjectId}{rest}";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery;
        _sent.Enqueue(new FakeReview.Sent(request.Method.Method, path, request.Headers.Authorization?.Parameter, request.Headers.Contains("Origin"), null));
        if (request.Method == HttpMethod.Get && Routes.TryGetValue(path, out var body))
        {
            return Task.FromResult(FakeReview.Json(HttpStatusCode.OK, body.DeepClone()));
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent(
                new JsonObject { ["status"] = 404, ["title"] = "No such card", ["detail"] = "You have no card with that number in that project." }.ToJsonString(),
                Encoding.UTF8,
                "application/problem+json"),
        });
    }
}