using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// The owner's list of what he was told, <c>GET /notifications/api/notifications</c>, marking it
/// read, <c>POST /notifications/api/notifications/read</c> and
/// <c>POST /notifications/api/notifications/{id}/read</c>, and the number of unread,
/// <c>GET /notifications/api/unread</c>. See "The list" in notifications/README.md.
/// </summary>
public sealed class ListTests : IAsyncLifetime
{
    private Api? _api;

    private Api Api => _api!;

    public async ValueTask InitializeAsync()
    {
        _api = await Api.Start();
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true), ("decisions", false));
    }

    public async ValueTask DisposeAsync() => await Api.DisposeAsync();

    private DateTimeOffset Now => Api.Service.Clock.GetUtcNow();

    private static string At(DateTimeOffset time) => time.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>One sent by Dev flow now, and the loop's look that sends it, a moment after the
    /// one before, so each is newer than the last.</summary>
    private async Task Sent(string id, Action<JsonObject>? change = null)
    {
        Api.Service.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(StatusCodes.Status202Accepted, (await Api.Notify(Harness.DevflowKey, id, change)).Status);
        await Api.Tick();
    }

    private async Task<JsonArray> Listed(string query = "")
    {
        var answer = await Api.Get($"/notifications/api/notifications{query}");
        Assert.True(answer.Status == StatusCodes.Status200OK, answer.Text);
        return answer.Body!["notifications"]!.AsArray();
    }

    private static string[] Titles(JsonArray listed) => [.. listed.Select(row => (string)row!["title"]!)];

    private async Task<int> Unread()
    {
        var answer = await Api.Get("/notifications/api/unread");
        Assert.True(answer.Status == StatusCodes.Status200OK, answer.Text);
        return (int)answer.Body!["unread"]!;
    }

    [Fact]
    public async Task The_newest_comes_first_and_only_mine()
    {
        await Sent("first");
        await Sent("for-bob", body => body["to"] = Api.Bob.ToString());
        await Sent("second", body => { body["body"] = "Its review asked for changes."; body["path"] = "/devflow/cards/2"; });

        var answer = await Api.Get("/notifications/api/notifications");
        Assert.Equal(StatusCodes.Status200OK, answer.Status);
        var listed = answer.Body!["notifications"]!.AsArray();
        Assert.Equal(["Card second stopped", "Card first stopped"], Titles(listed));
        Assert.False((bool)answer.Body!["more"]!);

        // A row says what it is, who sent it and in which group, when, and that it is new.
        var newest = listed[0]!.AsObject();
        Assert.Equal(
            ["body", "group_name", "id", "path", "read_at", "sent_at", "source_name", "title"],
            newest.Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal("Its review asked for changes.", (string)newest["body"]!);
        Assert.Equal("/devflow/cards/2", (string)newest["path"]!);
        Assert.Equal("Dev flow", (string)newest["source_name"]!);
        Assert.Equal("The stopped group", (string)newest["group_name"]!);
        Assert.Equal(Now, Api.Time(newest["sent_at"]));
        Assert.Null(newest["read_at"]);
        Assert.Equal(2, await Unread());

        // Bob's is his alone, and a row of his, written past the API, is never listed.
        var bobs = Assert.Single(await Api.AsAdmin<Guid>("SELECT id FROM notifications WHERE user_id = @bob", new { bob = Api.Bob }));
        Assert.DoesNotContain(listed, row => Guid.Parse((string)row!["id"]!) == bobs);

        // Fifty at a time, newest first, and the rest before the last one shown.
        for (var n = 3; n <= 52; n++)
        {
            Api.Service.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(StatusCodes.Status202Accepted, (await Api.Notify(Harness.DevflowKey, $"more-{n}")).Status);
        }

        await Api.Tick();
        var page = await Api.Get("/notifications/api/notifications");
        var first = page.Body!["notifications"]!.AsArray();
        Assert.Equal(50, first.Count);
        Assert.True((bool)page.Body!["more"]!);
        Assert.Equal("Card more-52 stopped", (string)first[0]!["title"]!);
        Assert.Equal("Card more-3 stopped", (string)first[49]!["title"]!);

        var next = await Api.Get($"/notifications/api/notifications?before={(string)first[49]!["id"]!}");
        Assert.Equal(StatusCodes.Status200OK, next.Status);
        Assert.Equal(["Card second stopped", "Card first stopped"], Titles(next.Body!["notifications"]!.AsArray()));
        Assert.False((bool)next.Body!["more"]!);

        // A page before one that is not in the list, Bob's or none, is refused, naming before.
        foreach (var before in new[] { bobs.ToString(), Guid.CreateVersion7().ToString(), "nope" })
        {
            var refused = await Api.Get($"/notifications/api/notifications?before={before}");
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Status);
            Assert.Equal(["before"], refused.Fields);
        }
    }

    [Fact]
    public async Task What_waits_for_its_time_is_not_listed()
    {
        await Sent("later", body => { body["send_at"] = At(Now.AddMinutes(10)); body["slot"] = "later"; });
        await Sent("replaced", body => { body["send_at"] = At(Now.AddMinutes(10)); body["slot"] = "replaced"; });
        await Sent("replacing", body => { body["send_at"] = At(Now.AddMinutes(10)); body["slot"] = "replaced"; });
        await Sent("taken-back", body => { body["send_at"] = At(Now.AddMinutes(10)); body["slot"] = "taken-back"; });
        Assert.Equal(
            StatusCodes.Status204NoContent,
            (await Api.AsSource(Harness.DevflowKey, "DELETE", $"/notifications/api/source/waiting/taken-back?to={Api.Me}")).Status);
        // In a group that is off when it is due: neither sent nor listed.
        await Sent("off", body => body["group"] = "decisions");

        Assert.Empty(await Listed());
        Assert.Equal(0, await Unread());

        // Once its time has come it is sent, and listed.
        Api.Service.Clock.Advance(TimeSpan.FromMinutes(10));
        await Api.Tick();
        Assert.Equal(["Card replacing stopped", "Card later stopped"], Titles(await Listed()).Order(StringComparer.Ordinal).Reverse());
        Assert.Equal(2, await Unread());
    }

    [Fact]
    public async Task Opening_one_marks_it_read_and_a_get_never_does()
    {
        await Sent("first");
        await Sent("second");
        await Sent("waiting", body => body["send_at"] = At(Now.AddHours(1)));
        await Sent("for-bob", body => body["to"] = Api.Bob.ToString());

        // Reading the list, the number of unread, and the page that opens one change nothing.
        var listed = await Listed();
        var second = Guid.Parse((string)listed[0]!["id"]!);
        var first = Guid.Parse((string)listed[1]!["id"]!);
        Assert.Equal(StatusCodes.Status200OK, (await Api.Get($"/notifications/open/{first}")).Status);
        await Listed();
        Assert.Equal(2, await Unread());
        Assert.All(await Listed(), row => Assert.Null(row!["read_at"]));

        // Opening one marks it, and answers it, with the path to go on to.
        Api.Service.Clock.Advance(TimeSpan.FromSeconds(5));
        var opened = await Api.Post($"/notifications/api/notifications/{first}/read");
        Assert.Equal(StatusCodes.Status200OK, opened.Status);
        Assert.Equal(first, opened.Id);
        Assert.Equal("/devflow/cards/1", (string)opened.Body!["path"]!);
        Assert.Equal(Now, Api.Time(opened.Body!["read_at"]));
        Assert.Equal(1, await Unread());

        // Opened again, it stays read from the first time.
        var readAt = Now;
        Api.Service.Clock.Advance(TimeSpan.FromSeconds(5));
        var again = await Api.Post($"/notifications/api/notifications/{first}/read");
        Assert.Equal(StatusCodes.Status200OK, again.Status);
        Assert.Equal(readAt, Api.Time(again.Body!["read_at"]));

        var rows = await Listed();
        Assert.Null(rows.Single(row => Guid.Parse((string)row!["id"]!) == second)!["read_at"]);
        Assert.Equal(readAt, Api.Time(rows.Single(row => Guid.Parse((string)row!["id"]!) == first)!["read_at"]));

        // One that waits, Bob's, and one there is not, are one answer: not found, and nothing is
        // marked.
        var waiting = Assert.Single(await Api.AsAdmin<Guid>("SELECT id FROM notifications WHERE state = 'waiting'"));
        var bobs = Assert.Single(await Api.AsAdmin<Guid>("SELECT id FROM notifications WHERE user_id = @bob", new { bob = Api.Bob }));
        foreach (var id in new[] { waiting, bobs, Guid.CreateVersion7() })
        {
            Assert.Equal(StatusCodes.Status404NotFound, (await Api.Post($"/notifications/api/notifications/{id}/read")).Status);
        }

        // Unread still: the second, the one that waits and Bob's.
        Assert.Equal(3, (await Api.AsAdmin<int>("SELECT count(*)::int FROM notifications WHERE read_at IS NULL")).Single());

        // A change, so it needs the platform's own Origin, as every one does.
        var withoutOrigin = await Api.Service.Send("POST", $"/notifications/api/notifications/{second}/read", Contract.Token);
        Assert.Equal(StatusCodes.Status403Forbidden, withoutOrigin.Response.StatusCode);
        Assert.Equal(1, await Unread());
    }

    [Fact]
    public async Task Marking_all_read_leaves_one_that_came_after_the_page_was_read()
    {
        await Sent("first");
        await Sent("second");
        await Sent("for-bob", body => body["to"] = Api.Bob.ToString());

        // The page read the list; then one more came, before it marked what it showed.
        var shown = await Listed();
        var newestShown = (string)shown[0]!["id"]!;
        await Sent("after");

        Assert.Equal(3, await Unread());
        var marked = await Api.Post("/notifications/api/notifications/read", new JsonObject { ["up_to"] = newestShown });
        Assert.True(marked.Status == StatusCodes.Status204NoContent, marked.Text);

        Assert.Equal(1, await Unread());
        var rows = await Listed();
        Assert.Equal(["Card after stopped", "Card second stopped", "Card first stopped"], Titles(rows));
        Assert.Null(rows[0]!["read_at"]);
        Assert.Equal(Now, Api.Time(rows[1]!["read_at"]));
        Assert.Equal(Now, Api.Time(rows[2]!["read_at"]));
        // Bob's is not the owner's to mark.
        Assert.Equal(
            [null],
            await Api.AsAdmin<DateTime?>("SELECT read_at FROM notifications WHERE user_id = @bob", new { bob = Api.Bob }));

        // Marked again, those read keep their time.
        var readAt = Now;
        Api.Service.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(StatusCodes.Status204NoContent, (await Api.Post("/notifications/api/notifications/read", new JsonObject { ["up_to"] = newestShown })).Status);
        Assert.Equal(readAt, Api.Time((await Listed())[1]!["read_at"]));

        // up_to is one of the owner's in the list; none, or another's, marks nothing.
        var bobs = Assert.Single(await Api.AsAdmin<Guid>("SELECT id FROM notifications WHERE user_id = @bob", new { bob = Api.Bob }));
        Assert.Equal(StatusCodes.Status404NotFound, (await Api.Post("/notifications/api/notifications/read", new JsonObject { ["up_to"] = bobs.ToString() })).Status);
        foreach (var body in new JsonObject[] { new(), new() { ["up_to"] = "nope" } })
        {
            var refused = await Api.Post("/notifications/api/notifications/read", body);
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Status);
            Assert.Equal(["up_to"], refused.Fields);
        }

        Assert.Equal(1, await Unread());
    }

    [Fact]
    public async Task Asking_for_the_number_of_unread_makes_the_account_a_recipient()
    {
        Assert.Empty(await Api.AsAdmin<Guid>("SELECT user_id FROM recipients"));

        Assert.Equal(0, await Unread());

        Assert.Equal([Api.Me], await Api.AsAdmin<Guid>("SELECT user_id FROM recipients"));
    }
    [Fact]
    public async Task A_press_on_a_device_opens_the_page_that_marks_it_read()
    {
        using var browser = new Browser();
        await Api.TurnOn(browser);
        await Sent("card", body => body["path"] = "/devflow?item=card/p/12");

        var pushed = Assert.Single(Api.Pushed).Message;
        var id = Guid.Parse((string)(await Listed())[0]!["id"]!);
        Assert.Equal(id, pushed.Id);
        Assert.Equal($"/notifications/open/{id}?path=%2Fdevflow%3Fitem%3Dcard%2Fp%2F12", pushed.Path);

        // A path so long that the address would be longer than a path may be is left out: the
        // page then goes on to the path the service answers.
        Assert.Equal($"/notifications/open/{id}", Notifications.Listing.ListEndpoints.OpenAddress(id, "/" + new string('a', 1990)));
    }
}