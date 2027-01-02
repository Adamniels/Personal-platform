using Microsoft.Extensions.DependencyInjection;

using Notifications.Push;
using Notifications.Sending;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// The loop that sends what is due to every device, with its retries, against the real Postgres.
/// See "Sending" in notifications/README.md.
/// </summary>
public sealed class DeliveryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<Api> Start(IPushSender? push = null)
    {
        var api = await Api.Start(services: push is null ? null : services => services.AddSingleton(push));
        await api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true));
        return api;
    }

    private sealed record Delivery(Guid DeviceId, string State, int Attempts, DateTime? NextAt, string? LastError);

    private static async Task<List<Delivery>> Deliveries(Api api) => await api.AsAdmin<Delivery>(
        "SELECT device_id AS DeviceId, state AS State, attempts AS Attempts, next_at AS NextAt, last_error AS LastError FROM deliveries ORDER BY device_id");

    [Fact]
    public async Task A_push_service_that_fails_is_tried_again_and_given_up_after_a_day()
    {
        var push = ScriptedPush.Answering(PushOutcome.Failed);
        await using var api = await Start(push);
        using var browser = new Browser();
        var device = (await api.TurnOn(browser)).Id;
        var start = api.Service.Clock.GetUtcNow();
        await api.Notify(Harness.DevflowKey, "failing");
        await api.Tick();
        Assert.Single(push.Sent);

        // After 1, 5, 15 and 60 minutes, then hourly, for as long as the next try is within a day.
        var expected = new List<TimeSpan> { TimeSpan.Zero };
        foreach (var wait in Sender.Retries)
        {
            expected.Add(expected[^1] + wait);
        }

        while (expected[^1] + TimeSpan.FromHours(1) <= TimeSpan.FromDays(1))
        {
            expected.Add(expected[^1] + TimeSpan.FromHours(1));
        }

        Assert.Equal(27, expected.Count);
        foreach (var at in expected.Skip(1))
        {
            // Not a moment early.
            api.Service.Clock.SetUtcNow(start + at - TimeSpan.FromSeconds(1));
            await api.Tick();
            Assert.Equal(expected.IndexOf(at), push.Sent.Count);
            api.Service.Clock.SetUtcNow(start + at);
            await api.Tick();
            Assert.Equal(expected.IndexOf(at) + 1, push.Sent.Count);
        }

        // Then given up, and the device stays on, since it may only be its push service's bad day.
        var givenUp = Assert.Single(await Deliveries(api));
        Assert.Equal((device, "failed", 27, (DateTime?)null, "Failed"), (givenUp.DeviceId, givenUp.State, givenUp.Attempts, givenUp.NextAt, givenUp.LastError));
        api.Service.Clock.Advance(TimeSpan.FromDays(2));
        await api.Tick();
        Assert.Equal(27, push.Sent.Count);
        Assert.Null((await api.AsAdmin<DateTime?>("SELECT off_at FROM devices")).Single());
        // It was sent, as far as the list goes: it is there, whatever its devices did.
        Assert.Equal("sent", (await api.Rows()).Single().State);
    }

    [Fact]
    public async Task A_push_service_that_comes_back_is_sent_to_once()
    {
        var failures = 2;
        var push = new ScriptedPush((_, _, _) => Task.FromResult(Interlocked.Decrement(ref failures) >= 0
            ? new PushResult(PushOutcome.Failed, "503")
            : new PushResult(PushOutcome.Sent, "201")));
        await using var api = await Start(push);
        using var browser = new Browser();
        await api.TurnOn(browser);
        await api.Notify(Harness.DevflowKey, "flaky");

        await api.Tick();
        api.Service.Clock.Advance(TimeSpan.FromMinutes(1));
        await api.Tick();
        api.Service.Clock.Advance(TimeSpan.FromMinutes(5));
        await api.Tick();
        api.Service.Clock.Advance(TimeSpan.FromHours(3));
        await api.Tick();

        Assert.Equal(3, push.Sent.Count);
        var sent = Assert.Single(await Deliveries(api));
        Assert.Equal(("sent", 3, (string?)null), (sent.State, sent.Attempts, sent.LastError));
        Assert.Equal(api.Service.Clock.GetUtcNow().AddHours(-3).UtcDateTime, (await api.AsAdmin<DateTime?>("SELECT last_sent_at FROM devices")).Single());
    }

    [Fact]
    public async Task One_device_failing_does_not_hold_back_another()
    {
        var phone = new Browser("https://web.push.apple.com/phone");
        var laptop = new Browser("https://fcm.googleapis.com/fcm/send/laptop");
        var tablet = new Browser("https://updates.push.services.mozilla.com/wpush/v2/tablet");
        using var _phone = phone;
        using var _laptop = laptop;
        using var _tablet = tablet;
        // The phone's push service hangs until the test lets it fail, the tablet's says the
        // subscription is gone, and the laptop's takes it.
        var release = new TaskCompletionSource();
        var push = new ScriptedPush(async (target, _, cancellationToken) =>
        {
            if (target.Endpoint == phone.Endpoint)
            {
                await release.Task.WaitAsync(cancellationToken);
                return new PushResult(PushOutcome.Failed, "timed out");
            }

            return new PushResult(target.Endpoint == tablet.Endpoint ? PushOutcome.Gone : PushOutcome.Sent, "answered");
        });
        await using var api = await Start(push);
        var phoneId = (await api.TurnOn(phone)).Id;
        var laptopId = (await api.TurnOn(laptop)).Id;
        var tabletId = (await api.TurnOn(tablet)).Id;
        await api.Notify(Harness.DevflowKey, "three-devices");

        var tick = api.Tick();
        // The laptop's is recorded while the phone's still hangs.
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while ((await Deliveries(api)).Count(d => d.State != "pending") < 2)
        {
            Assert.True(DateTime.UtcNow < deadline, "the laptop's and the tablet's were held back by the phone's");
            await Task.Delay(20, Ct);
        }

        Assert.False(tick.IsCompleted);
        release.SetResult();
        await tick;

        var states = (await Deliveries(api)).ToDictionary(d => d.DeviceId, d => d.State);
        Assert.Equal("pending", states[phoneId]);
        Assert.Equal("sent", states[laptopId]);
        Assert.Equal("gone", states[tabletId]);
        // The tablet is off, the phone still on.
        var off = (await api.AsAdmin<(Guid, DateTime?)>("SELECT id, off_at FROM devices")).ToDictionary(d => d.Item1, d => d.Item2);
        Assert.NotNull(off[tabletId]);
        Assert.Null(off[phoneId]);

        // Tried again, only the phone is sent to.
        api.Service.Clock.Advance(TimeSpan.FromMinutes(1));
        await api.Tick();
        Assert.Equal(4, push.Sent.Count);
        Assert.Equal(
            [laptop.Endpoint, tablet.Endpoint, phone.Endpoint],
            push.Sent.Take(3).Select(sent => sent.Target.Endpoint).Order(StringComparer.Ordinal));
        Assert.Equal(phone.Endpoint, push.Sent[^1].Target.Endpoint);
    }

    [Fact]
    public async Task Two_loops_at_once_send_one_notification_once()
    {
        // Each send takes a while, so the two loops overlap.
        var push = new ScriptedPush(async (_, _, cancellationToken) =>
        {
            await Task.Delay(20, cancellationToken);
            return new PushResult(PushOutcome.Sent, "201");
        });
        await using var api = await Start(push);
        var browsers = Enumerable.Range(0, 3).Select(i => new Browser($"https://web.push.apple.com/device-{i}")).ToList();
        try
        {
            foreach (var browser in browsers)
            {
                await api.TurnOn(browser);
            }

            for (var i = 0; i < 30; i++)
            {
                await api.Notify(Harness.DevflowKey, $"n-{i}");
            }

            // Two processes of the service, each with its own door to the one database.
            await using var firstDoor = await api.OpenDoor();
            await using var secondDoor = await api.OpenDoor();
            var log = new ListLogger<Sender>();
            using var first = new Sender(firstDoor, push, api.Service.Clock, log);
            using var second = new Sender(secondDoor, push, api.Service.Clock, log);
            await Task.WhenAll(
                Task.Run(() => first.RunOnce(Ct), Ct), Task.Run(() => second.RunOnce(Ct), Ct),
                Task.Run(() => first.RunOnce(Ct), Ct), Task.Run(() => second.RunOnce(Ct), Ct));
            // The service's own loop, a third, runs too; waited for, since moving the clock on past a
            // lease while it sends would be a send that took longer than a lease, which its
            // timeout never lets happen. A lease that ran out would be tried again, but nothing
            // here is left half way.
            await api.Tick();
            api.Service.Clock.Advance(Sender.Lease);
            await Task.WhenAll(first.RunOnce(Ct), second.RunOnce(Ct));

            Assert.Empty(log.Entries);
            var sent = push.Sent.Select(s => (s.Target.Endpoint, s.Message.Title)).ToList();
            Assert.Equal(90, sent.Count);
            Assert.Equal(90, sent.Distinct().Count());
            Assert.All(await Deliveries(api), d => Assert.Equal(("sent", 1), (d.State, d.Attempts)));
        }
        finally
        {
            browsers.ForEach(browser => browser.Dispose());
        }
    }

    [Fact]
    public async Task The_loop_sends_what_is_accepted_for_now_at_once_and_looks_every_5_seconds()
    {
        await using var api = await Start();
        using var browser = new Browser();
        await api.TurnOn(browser);

        // No call to the loop from here: the service's own loop runs it.
        await api.Notify(Harness.DevflowKey, "now");
        await Until(() => api.Pushed.Count == 1);

        await api.Notify(Harness.DevflowKey, "soon", body => body["send_at"] = api.Service.Clock.GetUtcNow().AddSeconds(3).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        api.Service.Clock.Advance(Sender.Interval);
        await Until(() => api.Pushed.Count == 2);
        Assert.Equal(["Card now stopped", "Card soon stopped"], api.Pushed.Select(push => push.Message.Title));
    }

    [Fact]
    public async Task Notifications_older_than_30_days_are_removed_with_their_deliveries()
    {
        await using var api = await Start();
        using var browser = new Browser();
        await api.TurnOn(browser);
        await api.Notify(Harness.DevflowKey, "old");
        await api.Notify(Harness.DevflowKey, "waiting", body => body["send_at"] = api.Service.Clock.GetUtcNow().AddDays(40).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        await api.Tick();
        api.Service.Clock.Advance(TimeSpan.FromDays(29));
        await api.Notify(Harness.DevflowKey, "recent");
        await api.Tick();
        Assert.Equal(["old", "recent", "waiting"], (await api.Rows()).Select(row => row.SourceId));

        api.Service.Clock.Advance(TimeSpan.FromDays(2));
        await api.Tick();
        Assert.Equal(["recent", "waiting"], (await api.Rows()).Select(row => row.SourceId));
        Assert.Single(await Deliveries(api));
    }

    private static async Task Until(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "the loop did not send it");
            await Task.Delay(20, Ct);
        }
    }
}