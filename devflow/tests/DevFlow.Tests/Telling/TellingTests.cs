using System.Text.Json.Nodes;

using DevFlow.Reading;
using DevFlow.Settings;
using DevFlow.Telling;

using Microsoft.Extensions.DependencyInjection;

using static DevFlow.Tests.Telling.Telling;

namespace DevFlow.Tests.Telling;

/// <summary>
/// Telling the owner what came to wait for him, <see cref="Teller"/>, against a real Postgres, the
/// list of what waits as each test sets it, and a stand in for the notification service, on a clock
/// the test moves. See "Telling the owner" in devflow/README.md.
/// </summary>
public sealed partial class TellingTests
{
    private static readonly TimeSpan Look30 = Teller.Interval;

    [Fact]
    public async Task Something_new_that_waits_is_told_once()
    {
        await using var telling = await Start();
        // The first look, with nothing waiting.
        await telling.Look();
        var card = Waiting.StoppedCard();
        telling.Set(Alice, Waiting.Stopped(card));

        // Seen, and not told before it has waited a minute.
        await telling.Look(Look30);
        await telling.Look(Look30);
        await telling.Look(Teller.Settle - Look30 - TimeSpan.FromSeconds(1));
        Assert.Empty(telling.Sends);

        // Told once it has.
        await telling.Look(TimeSpan.FromSeconds(1));
        var sent = Assert.Single(telling.Service.For(Alice));
        Assert.Equal("Card stopped: Export a hike as a GPX file", (string)sent["title"]!);
        Assert.Equal("stopped", (string)sent["group"]!);
        Assert.Equal($"/devflow?item=card/{Waiting.Project}/7", (string)sent["path"]!);

        // And never again, however often the list is read.
        var reads = telling.Reads;
        for (var look = 0; look < 6; look++)
        {
            await telling.Look(Look30);
        }

        Assert.True(telling.Reads >= reads + 6);
        Assert.Single(telling.Sends);
        var told = Assert.Single(await telling.Told(Alice));
        Assert.True(told.IsTold);
        Assert.Equal((string)sent["id"]!, told.Id);
    }

    [Fact]
    public async Task Something_solved_within_the_minute_is_never_told()
    {
        await using var telling = await Start();
        await telling.Look();
        telling.Set(Alice, Waiting.Stopped(Waiting.StoppedCard()));
        await telling.Look(Look30);

        // Solved before its minute is up, and forgotten.
        telling.Set(Alice, Waiting.Empty);
        await telling.Look(Look30);
        Assert.Empty(await telling.Told(Alice));
        for (var look = 0; look < 4; look++)
        {
            await telling.Look(Look30);
        }

        Assert.Empty(telling.Sends);
    }

    [Fact]
    public async Task Something_that_stopped_again_is_told_again()
    {
        await using var telling = await Start();
        await telling.Look();
        var card = Waiting.StoppedCard();
        telling.Set(Alice, Waiting.Stopped(card));
        await telling.Look(Look30);
        await telling.Look(Teller.Settle);
        Assert.Single(telling.Sends);

        // Gone from the list, it is forgotten.
        telling.Set(Alice, Waiting.Empty);
        await telling.Look(Look30);
        Assert.Empty(await telling.Told(Alice));

        // Back, it is a new one: told again, a minute later, with an id of its own.
        telling.Set(Alice, Waiting.Stopped(card));
        await telling.Look(Look30);
        Assert.Single(telling.Sends);
        await telling.Look(Teller.Settle);
        var both = telling.Service.For(Alice);
        Assert.Equal(2, both.Count);
        Assert.NotEqual((string)both[0]["id"]!, (string)both[1]["id"]!);
        Assert.All(both, sent => Assert.Equal("Card stopped: Export a hike as a GPX file", (string)sent["title"]!));
    }

    [Fact]
    public async Task A_card_that_goes_from_waiting_to_stopped_is_told_again()
    {
        await using var telling = await Start();
        await telling.Look();
        var merge = Waiting.Card(canMerge: true);
        telling.Set(Alice, Waiting.Empty with { Cards = [merge] });
        await telling.Look(Look30);
        await telling.Look(Teller.Settle);
        Assert.Equal(["Ready to merge: Export a hike as a GPX file"], telling.Service.TitlesFor(Alice));

        // The same key, card/<project>/<number>, in another group: a new thing to tell.
        telling.Set(Alice, Waiting.Stopped(Waiting.StoppedCard()));
        await telling.Look(Look30);
        await telling.Look(Teller.Settle);
        Assert.Equal(["Card stopped: Export a hike as a GPX file", "Ready to merge: Export a hike as a GPX file"], telling.Service.TitlesFor(Alice));
        Assert.All(telling.Service.For(Alice), sent => Assert.Equal($"/devflow?item=card/{Waiting.Project}/7", (string)sent["path"]!));
    }

    [Fact]
    public async Task What_waited_before_the_first_look_is_not_told()
    {
        await using var telling = await Start();
        telling.Set(Alice, Waiting.Stopped(Waiting.StoppedCard(7), Waiting.StoppedCard(8, "Import a route")));

        // The first look records both as told, and sends nothing then or later.
        await telling.Look();
        Assert.All(await telling.Told(Alice), row => Assert.True(row.IsTold));
        for (var look = 0; look < 4; look++)
        {
            await telling.Look(Look30);
        }

        Assert.Empty(telling.Sends);

        // What comes after it is told.
        telling.Set(Alice, Waiting.Stopped(Waiting.StoppedCard(7), Waiting.StoppedCard(8, "Import a route"), Waiting.StoppedCard(9, "Share a hike")));
        await telling.Look(Look30);
        await telling.Look(Teller.Settle);
        Assert.Equal(["Card stopped: Share a hike"], telling.Service.TitlesFor(Alice));
    }

    [Fact]
    public async Task What_I_stopped_myself_is_not_told()
    {
        await using var telling = await Start();
        await telling.Look();
        // A card he stopped, a card of a feature he stopped in its build, and a feature held
        // because he stopped one of its own runs, a review, a fix or a conflict.
        telling.Set(Alice, Waiting.Empty with
        {
            StoppedCards =
            [
                Waiting.StoppedCard(7, byOwner: true),
                Waiting.StoppedCard(8, "Import a route", byOwner: true) with { FeatureNumber = 3 },
            ],
            StoppedFeatures = [Waiting.StoppedFeature("reviewing"), Waiting.StoppedFeature("fixing", 4)],
        });

        await telling.Look(Look30);
        await telling.Look(Teller.Settle);
        await telling.Look(Look30);

        Assert.Empty(telling.Sends);
        Assert.Empty(await telling.Told(Alice));
    }

    [Fact]
    public async Task One_users_items_are_told_to_that_user_alone()
    {
        await using var telling = await Start();
        await telling.Look();
        var bobs = Guid.Parse("0190a8f0-0000-7000-8000-0000000000f2");
        telling.Set(Alice, Waiting.Stopped(Waiting.StoppedCard(7)));
        telling.Set(Bob, Waiting.Stopped(Waiting.StoppedCard(12, "Split a budget", project: bobs)));

        await telling.Look(Look30);
        await telling.Look(Teller.Settle);

        Assert.Equal(["Card stopped: Export a hike as a GPX file"], telling.Service.TitlesFor(Alice));
        Assert.Equal(["Card stopped: Split a budget"], telling.Service.TitlesFor(Bob));
        Assert.Equal(2, telling.Sends.Count);
        // Each one's record is theirs, and the other's cannot be read through the door.
        Assert.Equal([$"card/{Waiting.Project}/7"], (await telling.Told(Alice)).Select(row => row.Key));
        Assert.Equal([$"card/{bobs}/12"], (await telling.Told(Bob)).Select(row => row.Key));
        Assert.All(await telling.Told(Alice), row => Assert.Equal(Alice, row.UserId));
    }

    [Fact]
    public async Task Dev_flow_says_its_groups_as_it_starts_and_once()
    {
        await using var telling = await Start();

        await telling.Look();
        await telling.Look(Look30);

        var said = Assert.Single(telling.Service.Requests, sent => sent.Request.Method == HttpMethod.Put);
        Assert.Equal("/notifications/api/source/groups", said.Request.RequestUri!.AbsolutePath);
        Assert.Equal("Dev flow", (string)telling.Service.Groups!["name"]!);
        Assert.Equal(["stopped", "ready", "answer", "step", "decision"], telling.Service.Groups["groups"]!.AsArray().Select(group => (string)group!["key"]!));
        Assert.Equal([true, true, true, true, false], telling.Service.Groups["groups"]!.AsArray().Select(group => (bool)group!["on_by_default"]!));
    }

    [Fact]
    public async Task With_the_service_down_Dev_flow_goes_on_and_tells_later()
    {
        await using var telling = await Start();
        // Down as Dev flow starts: the groups are not said, and the first look still records.
        telling.Service.Behaves = ServiceStandIn.Mode.Down;
        telling.Set(Alice, Waiting.Stopped(Waiting.StoppedCard(7)));
        await telling.Look();
        Assert.Single(await telling.Told(Alice));

        // What comes to wait meanwhile is remembered and not sent, nor is anything sent before the
        // groups are said, and the failure is logged once.
        var card = Waiting.StoppedCard(9, "Share a hike");
        telling.Set(Alice, Waiting.Stopped(Waiting.StoppedCard(7), card));
        for (var look = 0; look < 4; look++)
        {
            await telling.Look(Look30);
        }

        Assert.Empty(telling.Service.Notifications);
        Assert.Empty(telling.Sends);
        Assert.Single(telling.Warnings);

        // Silent, a look waits five seconds for it, and the list is read meanwhile as fast as ever,
        // since nothing that reads it waits for the loop.
        telling.Service.Behaves = ServiceStandIn.Mode.Silent;
        var arrived = telling.Service.Arrived;
        var looking = telling.Teller.Look(Telling.Ct);
        await arrived.WaitAsync(TimeSpan.FromSeconds(10), Telling.Ct);
        var store = new WaitingStore(telling.Door, telling.Time);
        var reading = System.Diagnostics.Stopwatch.StartNew();
        await store.For(Alice, Telling.Ct).WaitAsync(TimeSpan.FromSeconds(5), Telling.Ct);
        Assert.False(looking.IsCompleted);
        Assert.True(reading.Elapsed < TimeSpan.FromSeconds(5));
        telling.Time.Advance(NotificationsAdapter.Timeout);
        await looking.WaitAsync(TimeSpan.FromSeconds(10), Telling.Ct);
        Assert.Empty(telling.Service.Notifications);

        // Up, but the answer lost on the way back: the service has it, Dev flow does not know.
        telling.Service.Behaves = ServiceStandIn.Mode.AnswerLost;
        await telling.Look(Look30);
        Assert.Single(telling.Service.Notifications);
        Assert.All(await telling.Told(Alice), row => Assert.Equal(row.Key.EndsWith("/7", StringComparison.Ordinal), row.IsTold));

        // Up: the groups are said and it is sent again with the same id, which is one notification.
        telling.Service.Behaves = ServiceStandIn.Mode.Up;
        await telling.Look(Look30);
        Assert.NotNull(telling.Service.Groups);
        var sends = telling.Sends.Select(sent => (string)JsonNode.Parse(sent.Body)!["id"]!).ToList();
        Assert.True(sends.Count >= 2);
        Assert.Single(sends.Distinct());
        Assert.Equal(["Card stopped: Share a hike"], telling.Service.TitlesFor(Alice));
        Assert.All(await telling.Told(Alice), row => Assert.True(row.IsTold));

        // Nothing more is sent or logged: each failure was logged once, until it worked again.
        var count = telling.Sends.Count;
        var logged = telling.Logs.Lines.Count;
        await telling.Look(Look30);
        await telling.Look(Look30);
        Assert.Equal(count, telling.Sends.Count);
        Assert.Equal(logged, telling.Logs.Lines.Count);
        Assert.Equal(2, telling.Warnings.Count);
        Assert.Equal(2, telling.Logs.Lines.Count(line => line.Contains("answers again", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Without_the_setting_nothing_is_sent()
    {
        var service = new RecordingService();
        await using (var harness = await Harness.Start(configure: builder => builder.Services.AddSingleton<INotifications>(service)))
        {
            Assert.Null(harness.Services.GetService<Teller>());
            harness.Time.Advance(Teller.Interval * 4);
            await Task.Delay(300, Telling.Ct);
        }

        Assert.Equal(0, service.Calls);

        // With the key the loop runs, and its first call says the groups.
        var withKey = DevFlowSettings.Load(name => name == TellingSettings.KeySetting
            ? NotificationsAdapterTests.Key
            : Harness.MinimalEnvironment.GetValueOrDefault(name));
        await using (var harness = await Harness.Start(settings: withKey, configure: builder => builder.Services.AddSingleton<INotifications>(service)))
        {
            Assert.NotNull(harness.Services.GetService<Teller>());
            await RecordingService.Until(() => service.Groups > 0);
        }
    }

    /// <summary>A stand in for the port, counting the calls.</summary>
    private sealed class RecordingService : INotifications
    {
        private int _groups;
        private int _sends;

        public int Groups => Volatile.Read(ref _groups);

        public int Calls => Volatile.Read(ref _groups) + Volatile.Read(ref _sends);

        public Task<ServiceAnswer> SayGroups(string name, IReadOnlyList<TellingGroup> groups, CancellationToken ct)
        {
            Interlocked.Increment(ref _groups);
            return Task.FromResult(ServiceAnswer.Accepted);
        }

        public Task<ServiceAnswer> Send(Notification notification, CancellationToken ct)
        {
            Interlocked.Increment(ref _sends);
            return Task.FromResult(ServiceAnswer.Accepted);
        }

        public static async Task Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!condition())
            {
                Assert.True(DateTime.UtcNow < deadline, "the groups were never said");
                await Task.Delay(20, Telling.Ct);
            }
        }
    }
}