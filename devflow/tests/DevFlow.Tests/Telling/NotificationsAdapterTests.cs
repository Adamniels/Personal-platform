using System.Net;
using System.Text.Json.Nodes;

using DevFlow.Telling;

using Microsoft.Extensions.Time.Testing;

namespace DevFlow.Tests.Telling;

/// <summary>
/// The one adapter to the notification service, over a stand in for its HTTP: what goes on the
/// wire, against <c>contracts/notifications/openapi.json</c>, and what each answer becomes. See
/// "Telling the owner" in devflow/README.md.
/// </summary>
public sealed class NotificationsAdapterTests
{
    public const string Key = "ntf_0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly Guid User = Guid.Parse("0190a8f0-0000-7000-8000-00000000a11c");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Notification Stopped = new(
        "card/0190a8f0-0000-7000-8000-0000000000f1/7#stopped@2027-01-02T10:00:00.000000Z",
        "stopped",
        User,
        "Card stopped: Export a hike",
        "trailnotes · It failed twice in the card",
        "/devflow?item=card/0190a8f0-0000-7000-8000-0000000000f1/7");

    private static (NotificationsAdapter Adapter, ServiceStandIn Service, FakeTimeProvider Clock) Adapter()
    {
        var service = new ServiceStandIn();
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero));
        return (new NotificationsAdapter(new HttpClient(service), new Uri("http://127.0.0.1:8086"), Key, clock), service, clock);
    }

    [Fact]
    public async Task A_notification_is_what_the_contract_says()
    {
        var (adapter, service, _) = Adapter();

        Assert.Equal(ServiceAnswer.Accepted, await adapter.Send(Stopped, Ct));

        var sent = Assert.Single(service.Requests);
        Assert.Equal(HttpMethod.Post, sent.Request.Method);
        Assert.Equal(new Uri("http://127.0.0.1:8086/notifications/api/source/notifications"), sent.Request.RequestUri);
        Assert.Equal($"Bearer {Key}", Assert.Single(sent.Request.Headers.GetValues("Authorization")));
        // Only the one header carries the key, and a source sends no Origin.
        var carrying = sent.Request.Headers.Concat(sent.Request.Content!.Headers)
            .Where(header => header.Value.Any(value => value.Contains(Key, StringComparison.Ordinal)))
            .Select(header => header.Key);
        Assert.Equal(["Authorization"], carrying);
        Assert.False(sent.Request.Headers.Contains("Origin"));
        Assert.Equal("application/json", sent.Request.Content.Headers.ContentType!.MediaType);

        // Sent now, and in no slot: neither is written.
        var expected = new JsonObject
        {
            ["id"] = Stopped.Id,
            ["group"] = "stopped",
            ["to"] = User.ToString(),
            ["title"] = "Card stopped: Export a hike",
            ["body"] = "trailnotes · It failed twice in the card",
            ["path"] = "/devflow?item=card/0190a8f0-0000-7000-8000-0000000000f1/7",
        };
        var body = JsonNode.Parse(sent.Body);
        Assert.True(JsonNode.DeepEquals(expected, body), $"sent {sent.Body}");
    }

    [Fact]
    public async Task The_groups_are_what_the_contract_says()
    {
        var (adapter, service, _) = Adapter();

        Assert.Equal(ServiceAnswer.Accepted, await adapter.SayGroups(Groups.SourceName, Groups.All, Ct));

        var sent = Assert.Single(service.Requests);
        Assert.Equal(HttpMethod.Put, sent.Request.Method);
        Assert.Equal(new Uri("http://127.0.0.1:8086/notifications/api/source/groups"), sent.Request.RequestUri);
        Assert.Equal($"Bearer {Key}", Assert.Single(sent.Request.Headers.GetValues("Authorization")));
        var expected = new JsonObject
        {
            ["name"] = "Dev flow",
            ["groups"] = new JsonArray([.. Groups.All.Select(group => (JsonNode)new JsonObject
            {
                ["key"] = group.Key,
                ["name"] = group.Name,
                ["description"] = group.Description,
                ["on_by_default"] = group.OnByDefault,
            })]),
        };
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(sent.Body)), $"sent {sent.Body}");
    }

    [Fact]
    public async Task A_call_waits_five_seconds_and_no_more()
    {
        var (adapter, service, clock) = Adapter();
        service.Behaves = ServiceStandIn.Mode.Silent;

        var arrived = service.Arrived;
        var call = adapter.Send(Stopped, Ct);
        await arrived.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        clock.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromMilliseconds(1));
        await Task.Delay(100, Ct);
        Assert.False(call.IsCompleted);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(AnswerKind.Unavailable, (await call).Kind);
    }

    [Theory]
    [InlineData(202, AnswerKind.Accepted)]
    [InlineData(204, AnswerKind.Accepted)]
    [InlineData(422, AnswerKind.Refused)]
    [InlineData(403, AnswerKind.Refused)]
    [InlineData(404, AnswerKind.Refused)]
    [InlineData(401, AnswerKind.Unavailable)]
    [InlineData(429, AnswerKind.Unavailable)]
    [InlineData(500, AnswerKind.Unavailable)]
    [InlineData(503, AnswerKind.Unavailable)]
    [InlineData(302, AnswerKind.Unavailable)]
    public void Each_answer_is_accepted_refused_or_unavailable(int status, AnswerKind expected) =>
        Assert.Equal(expected, NotificationsAdapter.Answer(status).Kind);

    [Fact]
    public async Task No_connection_is_unavailable()
    {
        var (adapter, service, _) = Adapter();
        service.Behaves = ServiceStandIn.Mode.Down;

        Assert.Equal(AnswerKind.Unavailable, (await adapter.Send(Stopped, Ct)).Kind);
        Assert.Equal(AnswerKind.Unavailable, (await adapter.SayGroups(Groups.SourceName, Groups.All, Ct)).Kind);
    }

    [Fact]
    public async Task A_failing_service_is_unavailable()
    {
        var (adapter, service, _) = Adapter();
        service.Behaves = ServiceStandIn.Mode.Failing;

        var answer = await adapter.Send(Stopped, Ct);

        Assert.Equal(new ServiceAnswer(AnswerKind.Unavailable, $"status {(int)HttpStatusCode.ServiceUnavailable}"), answer);
    }
}