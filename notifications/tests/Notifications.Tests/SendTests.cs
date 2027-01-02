using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// A source sends a notification, <c>POST /notifications/api/source/notifications</c>, now or at
/// a time, replaces the one waiting in a slot, and takes one back,
/// <c>DELETE /notifications/api/source/waiting/{slot}</c>. See "How a feature sends a
/// notification" in notifications/README.md.
/// </summary>
public sealed partial class SendTests : IAsyncLifetime
{
    private Api? _api;

    private Api Api => _api!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = await Api.Start();
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true), ("decisions", false));
        await Api.SayGroups(Harness.BackupKey, "Platform", ("backups", true));
    }

    public async ValueTask DisposeAsync() => await Api.DisposeAsync();

    private Task<Answer> Notify(string id, Action<JsonObject>? change = null) => Api.Notify(Harness.DevflowKey, id, change);

    private Task<Answer> Withdraw(string slot, string? to = null, string key = Harness.DevflowKey) =>
        Api.AsSource(key, "DELETE", $"/notifications/api/source/waiting/{Uri.EscapeDataString(slot)}?to={to ?? Api.Me.ToString()}");

    private static string At(DateTimeOffset time) => time.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private DateTimeOffset Now => Api.Service.Clock.GetUtcNow();

    [Fact]
    public async Task The_same_id_twice_is_one_notification()
    {
        using var browser = new Browser();
        await Api.TurnOn(browser);
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("card-1")).Status);
        // Sent again after a request that seemed to fail, even with other words: nothing changes.
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("card-1", body => body["title"] = "Something else")).Status);
        await Api.Tick();
        // And again once it was sent.
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("card-1")).Status);
        await Api.Tick();

        var row = Assert.Single(await Api.Rows());
        Assert.Equal(("devflow", "card-1", "Card card-1 stopped", "sent"), (row.Source, row.SourceId, row.Title, row.State));
        var pushed = Assert.Single(Api.Pushed);
        // A press opens the page that marks it read and goes on to its path, see "The list" in
        // notifications/README.md.
        Assert.Equal(
            ("Card card-1 stopped", "Its check failed twice.", $"/notifications/open/{pushed.Message.Id}?path=%2Fdevflow%2Fcards%2F1"),
            (pushed.Message.Title, pushed.Message.Body, pushed.Message.Path));
        Assert.Equal(browser.Endpoint, pushed.Target.Endpoint);
    }

    [Fact]
    public async Task A_notification_waits_for_its_time()
    {
        using var browser = new Browser();
        await Api.TurnOn(browser);
        var start = Now;
        await Notify("later", body => body["send_at"] = At(start.AddMinutes(10)));

        // Not before.
        await Api.Tick();
        Api.Service.Clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromMilliseconds(1));
        await Api.Tick();
        Assert.Empty(Api.Pushed);
        Assert.Equal("waiting", (await Api.Rows()).Single().State);

        // Once at it.
        Api.Service.Clock.Advance(TimeSpan.FromMilliseconds(1));
        await Api.Tick();
        await Api.Tick();
        Assert.Equal(["Card later stopped"], Api.Pushed.Select(push => push.Message.Title));

        // At once when the time has passed: given a time gone by, and after the service was down
        // past one's time.
        await Notify("past", body => body["send_at"] = At(Now.AddHours(-3)));
        await Notify("missed", body => body["send_at"] = At(Now.AddMinutes(1)));
        Api.Service.Clock.Advance(TimeSpan.FromHours(8));
        await Api.Tick();
        Assert.Equal(["Card later stopped", "Card missed stopped", "Card past stopped"], Api.Pushed.Select(push => push.Message.Title).Order(StringComparer.Ordinal));
        Assert.All(await Api.Rows(), row => Assert.Equal("sent", row.State));
    }

    [Fact]
    public async Task A_new_one_in_a_slot_replaces_the_one_waiting()
    {
        using var browser = new Browser();
        await Api.TurnOn(browser);
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("due-1", body => { body["slot"] = "due"; body["send_at"] = At(Now.AddHours(10)); })).Status);
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("due-2", body => { body["slot"] = "due"; body["send_at"] = At(Now.AddHours(12)); })).Status);
        // Another slot, and none, are apart.
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("other", body => { body["slot"] = "other"; body["send_at"] = At(Now.AddHours(10)); })).Status);
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("none", body => body["send_at"] = At(Now.AddHours(10)))).Status);

        Assert.Equal(
            [("due-1", "replaced"), ("due-2", "waiting"), ("none", "waiting"), ("other", "waiting")],
            (await Api.Rows()).Select(row => (row.SourceId, row.State)));

        // The one replaced coming again is the same id, and changes nothing.
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("due-1", body => body["slot"] = "due")).Status);
        Assert.Equal("waiting", (await Api.Rows()).Single(row => row.SourceId == "due-2").State);

        // Only the one that replaced it is sent, at its own time.
        Api.Service.Clock.Advance(TimeSpan.FromHours(11));
        await Api.Tick();
        Assert.DoesNotContain(Api.Pushed, push => push.Message.Title == "Card due-2 stopped");
        Api.Service.Clock.Advance(TimeSpan.FromHours(1));
        await Api.Tick();
        Assert.Equal(["Card due-2 stopped", "Card none stopped", "Card other stopped"], Api.Pushed.Select(push => push.Message.Title).Order(StringComparer.Ordinal));

        // One already sent in the slot is left as it was: a new one in it waits beside it.
        Assert.Equal(StatusCodes.Status202Accepted, (await Notify("due-3", body => { body["slot"] = "due"; body["send_at"] = At(Now.AddHours(1)); })).Status);
        Assert.Equal(
            [("due-1", "replaced"), ("due-2", "sent"), ("due-3", "waiting"), ("none", "sent"), ("other", "sent")],
            (await Api.Rows()).Select(row => (row.SourceId, row.State)));
    }

    [Fact]
    public async Task One_taken_back_is_never_sent()
    {
        using var browser = new Browser();
        await Api.TurnOn(browser);
        await Notify("due", body => { body["slot"] = "due"; body["send_at"] = At(Now.AddHours(1)); });
        await Notify("sent", body => body["slot"] = "sent");
        await Api.Tick();
        Assert.Equal(["Card sent stopped"], Api.Pushed.Select(push => push.Message.Title));

        Assert.Equal(StatusCodes.Status204NoContent, (await Withdraw("due")).Status);
        // Whether or not anything waited, and one already sent is left as it was.
        Assert.Equal(StatusCodes.Status204NoContent, (await Withdraw("due")).Status);
        Assert.Equal(StatusCodes.Status204NoContent, (await Withdraw("sent")).Status);
        Assert.Equal(StatusCodes.Status204NoContent, (await Withdraw("never-used")).Status);
        Assert.Equal([("due", "withdrawn"), ("sent", "sent")], (await Api.Rows()).Select(row => (row.SourceId, row.State)));

        // The id stays known, so sending it again does not bring it back.
        await Notify("due", body => { body["slot"] = "due"; body["send_at"] = At(Now.AddHours(1)); });
        Api.Service.Clock.Advance(TimeSpan.FromHours(2));
        await Api.Tick();
        Assert.Equal(["Card sent stopped"], Api.Pushed.Select(push => push.Message.Title));
        Assert.Equal("withdrawn", (await Api.Rows())[0].State);
    }

    [Fact]
    public async Task A_group_that_is_off_is_neither_sent_nor_listed()
    {
        using var browser = new Browser();
        await Api.TurnOn(browser);
        async Task Choose(string group, bool on) => await Api.AsUser(Api.Me, """
            INSERT INTO group_choices (user_id, source, group_key, "on", chosen_at) VALUES (@me, 'devflow', @group, @on, now())
            ON CONFLICT (user_id, source, group_key) DO UPDATE SET "on" = EXCLUDED."on"
            """, new { me = Api.Me, group, on });
        var later = At(Now.AddHours(1));

        // Off by default, and on by default.
        await Notify("decision-now", body => body["group"] = "decisions");
        await Notify("stopped-now");
        // Judged when it is due and not when it was accepted: the owner turns one off and the
        // other on while they wait.
        await Notify("stopped-later", body => body["send_at"] = later);
        await Notify("decision-later", body => { body["group"] = "decisions"; body["send_at"] = later; });
        // And a group the source no longer offers is off, whatever was chosen.
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true), ("decisions", false), ("gone", true));
        await Notify("gone-later", body => { body["group"] = "gone"; body["send_at"] = later; });
        await Api.Tick();
        await Choose("stopped", on: false);
        await Choose("decisions", on: true);
        await Choose("gone", on: true);
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true), ("decisions", false));
        Api.Service.Clock.Advance(TimeSpan.FromHours(1));
        await Api.Tick();

        Assert.Equal(["Card decision-later stopped", "Card stopped-now stopped"], Api.Pushed.Select(push => push.Message.Title).Order(StringComparer.Ordinal));
        // Off is neither a delivery nor in the list, which holds only what was sent.
        Assert.Equal(
            [("decision-later", "sent"), ("decision-now", "off"), ("gone-later", "off"), ("stopped-later", "off"), ("stopped-now", "sent")],
            (await Api.Rows()).Select(row => (row.SourceId, row.State)));
        Assert.Equal(2, (await Api.AsAdmin<long>("SELECT count(*) FROM deliveries")).Single());
    }

    [Fact]
    public async Task A_user_with_no_device_still_has_it_in_the_list()
    {
        using var browser = new Browser();
        await Api.BobsDevice(browser);
        await Notify("no-device");
        await Api.Tick();

        Assert.Equal("sent", (await Api.Rows()).Single().State);
        Assert.Empty(Api.Pushed);
        Assert.Empty(await Api.AsAdmin<Guid>("SELECT device_id FROM deliveries"));
    }

    [Fact]
    public async Task Everyone_is_each_account_that_has_used_notifications()
    {
        var carol = Guid.Parse("0190a8f0-0000-7000-8000-0000000ca201");
        // The owner opened a page of the service, and Bob was sent a notification; Carol has done
        // neither.
        Assert.Equal(StatusCodes.Status200OK, (await Api.Get("/notifications")).Status);
        await Notify("for-bob", body => body["to"] = Api.Bob.ToString());
        Assert.Equal([Api.Me, Api.Bob], (await Api.AsAdmin<Guid>("SELECT user_id FROM recipients ORDER BY user_id")).Order());

        Assert.Equal(StatusCodes.Status202Accepted, (await Api.Notify(Harness.BackupKey, "backup-failed", body =>
        {
            body["to"] = "everyone";
            body["group"] = "backups";
            body["slot"] = "nightly";
            body["send_at"] = At(Now.AddHours(1));
        })).Status);
        Assert.Equal(
            [Api.Me, Api.Bob],
            (await Api.Rows()).Where(row => row.Source == "backup").Select(row => row.UserId).Order());
        Assert.DoesNotContain(await Api.Rows(), row => row.UserId == carol);

        // Taken back for everyone, too.
        Assert.Equal(StatusCodes.Status204NoContent, (await Withdraw("nightly", "everyone", Harness.BackupKey)).Status);
        Assert.All((await Api.Rows()).Where(row => row.Source == "backup"), row => Assert.Equal("withdrawn", row.State));

        // Only the platform's own sources send to everyone.
        var devflow = await Notify("for-all", body => body["to"] = "everyone");
        Assert.Equal(StatusCodes.Status403Forbidden, devflow.Status);
        Assert.Equal(StatusCodes.Status403Forbidden, (await Withdraw("nightly", "everyone")).Status);
        await Api.SayGroups(Harness.ReleaseKey, "Platform", ("releases", true));
        Assert.Equal(StatusCodes.Status202Accepted, (await Api.Notify(Harness.ReleaseKey, "released", body => { body["to"] = "everyone"; body["group"] = "releases"; })).Status);
        Assert.Equal(2, (await Api.Rows()).Count(row => row.Source == "release"));
        Assert.DoesNotContain(await Api.Rows(), row => row.SourceId == "for-all");
    }

    [Fact]
    public async Task An_account_is_a_recipient_once_it_opens_a_page_or_turns_on_a_device()
    {
        async Task<List<Guid>> Recipients() => await Api.AsAdmin<Guid>("SELECT user_id FROM recipients");

        // Reading its devices is not yet using notifications.
        Assert.Equal(StatusCodes.Status200OK, (await Api.Get("/notifications/api/devices")).Status);
        Assert.Empty(await Recipients());

        Assert.Equal(StatusCodes.Status200OK, (await Api.Get("/notifications/settings")).Status);
        Assert.Equal(StatusCodes.Status200OK, (await Api.Get("/notifications")).Status);
        Assert.Equal([Api.Me], await Recipients());

        await using var other = await Api.Start();
        using var browser = new Browser();
        await other.TurnOn(browser);
        Assert.Equal([Api.Me], await other.AsAdmin<Guid>("SELECT user_id FROM recipients"));
    }

    [Fact]
    public async Task What_is_malformed_is_refused_naming_the_field()
    {
        async Task Refused(string field, Action<JsonObject> change)
        {
            var answer = await Notify("refused", change);
            Assert.True(answer.Status == StatusCodes.Status422UnprocessableEntity, $"{field}: {answer.Status} {answer.Text}");
            Assert.Equal([field], answer.Fields);
        }

        await Refused("group", body => body["group"] = "unknown");
        await Refused("group", body => body["group"] = "Stopped!");
        // Backup's group is not Dev flow's.
        await Refused("group", body => body["group"] = "backups");
        await Refused("title", body => body["title"] = new string('t', 121));
        await Refused("title", body => body["title"] = "");
        await Refused("title", body => body.Remove("title"));
        await Refused("body", body => body["body"] = new string('b', 301));
        await Refused("body", body => body["body"] = "");
        await Refused("id", body => body["id"] = "");
        await Refused("id", body => body["id"] = new string('i', 201));
        await Refused("slot", body => body["slot"] = new string('s', 201));
        await Refused("slot", body => body["slot"] = "");
        await Refused("to", body => body["to"] = "bob");
        await Refused("to", body => body.Remove("to"));
        await Refused("to", body => body["to"] = Guid.Empty.ToString());
        foreach (var path in new[] { "https://evil.test/", "//evil.test/x", "/\\evil.test", "devflow", "", "/a b", "/a\tb", "/a\nb", "javascript:alert(1)" })
        {
            await Refused("path", body => body["path"] = path);
        }

        await Refused("send_at", body => body["send_at"] = At(Now.AddDays(366)));
        await Refused("send_at", body => body["send_at"] = "tomorrow");
        await Refused("send_at", body => body["send_at"] = "2027-01-02T08:00:00");

        // At the limits, it is taken: the characters counted, not the bytes.
        var limits = await Notify("limits", body =>
        {
            body["title"] = new string('å', 120);
            body["body"] = string.Concat(Enumerable.Repeat("🔔", 300));
            body["path"] = "/devflow/cards/1?tab=checks#run";
            body["send_at"] = At(Now.AddDays(365));
            body["slot"] = new string('s', 200);
        });
        Assert.True(limits.Status == StatusCodes.Status202Accepted, limits.Text);
        var longId = await Notify(new string('i', 200), body => body["title"] = "A long id");
        Assert.True(longId.Status == StatusCodes.Status202Accepted, longId.Text);

        // All at once are all named, and nothing refused was kept.
        var all = await Notify("all", body =>
        {
            body["group"] = "unknown";
            body["title"] = "";
            body["path"] = "//evil.test";
        });
        Assert.Equal(["group", "path", "title"], all.Fields.Order(StringComparer.Ordinal));
        Assert.Equal([new string('i', 200), "limits"],
            (await Api.Rows()).Select(row => row.SourceId));

        // And taking back refuses the same.
        Assert.Equal(["slot"], (await Withdraw(new string('s', 201))).Fields);
        Assert.Equal(["to"], (await Withdraw("due", to: "bob")).Fields);
    }
}