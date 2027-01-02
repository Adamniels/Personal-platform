using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// What the owner chooses to be told about: <c>GET /notifications/api/groups</c>, each source's
/// groups with whether each is on for him, and <c>PUT /notifications/api/groups/{source}/{key}</c>,
/// his choice. See "What you are told about" in notifications/README.md.
/// </summary>
public sealed class ChoiceTests : IAsyncLifetime
{
    private const string Groups = "/notifications/api/groups";

    private Api? _api;

    private Api Api => _api!;

    public async ValueTask InitializeAsync() => _api = await Api.Start();

    public async ValueTask DisposeAsync() => await Api.DisposeAsync();

    private static JsonObject On(bool on) => new() { ["on"] = on };

    private Task<Answer> Choose(string source, string key, bool on) => Api.Call("PUT", $"{Groups}/{source}/{key}", On(on));

    /// <summary>What the page shows: each part's name, and in it each group's source, key and
    /// whether it is on.</summary>
    private async Task<List<(string Part, string Source, string Key, bool On)>> Shown()
    {
        var answer = await Api.Get(Groups);
        Assert.True(answer.Status == StatusCodes.Status200OK, answer.Text);
        return [.. answer.Body!["sources"]!.AsArray().SelectMany(part => part!["groups"]!.AsArray().Select(group => (
            (string)part["name"]!, (string)group!["source"]!, (string)group["key"]!, (bool)group["on"]!)))];
    }

    [Fact]
    public async Task A_group_follows_its_default_until_I_choose()
    {
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true), ("decisions", false));
        await Api.SayGroups(Harness.BackupKey, "Platform", ("backups", true));
        await Api.SayGroups(Harness.ReleaseKey, "Platform", ("releases", true));

        // Each part by its display name, in alphabetical order, the groups in the source's own
        // order, with its name and description; two sources of one name in one part.
        var answer = await Api.Get(Groups);
        Assert.Equal(["Dev flow", "Platform"], answer.Body!["sources"]!.AsArray().Select(part => (string)part!["name"]!));
        Assert.True(JsonNode.DeepEquals(
            new JsonObject
            {
                ["source"] = "devflow",
                ["key"] = "stopped",
                ["name"] = "The stopped group",
                ["description"] = "What stopped tells.",
                ["on"] = true,
            },
            answer.Body["sources"]![0]!["groups"]![0]));
        Assert.Equal(
            [
                ("Dev flow", "devflow", "stopped", true), ("Dev flow", "devflow", "decisions", false),
                ("Platform", "backup", "backups", true), ("Platform", "release", "releases", true),
            ],
            await Shown());

        // The source changes a default: a group he has not chosen follows it.
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", false), ("decisions", true));
        Assert.Equal([false, true], (await Shown()).Take(2).Select(group => group.On));

        // He chooses, and the answer is the group as now shown.
        var chosen = await Choose("devflow", "decisions", false);
        Assert.Equal(StatusCodes.Status200OK, chosen.Status);
        Assert.Equal(("decisions", false), ((string)chosen.Body!["key"]!, (bool)chosen.Body["on"]!));
        Assert.Equal(StatusCodes.Status200OK, (await Choose("devflow", "stopped", true)).Status);
        Assert.Equal([true, false], (await Shown()).Take(2).Select(group => group.On));

        // Once chosen, a change of default no longer moves it, even back to what he chose.
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true), ("decisions", false));
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", false), ("decisions", true));
        Assert.Equal([true, false], (await Shown()).Take(2).Select(group => group.On));

        // And what is sent is judged by the choice: decisions is off, stopped on.
        using var browser = new Browser();
        await Api.TurnOn(browser);
        await Api.Notify(Harness.DevflowKey, "a-decision", body => body["group"] = "decisions");
        await Api.Notify(Harness.DevflowKey, "a-stop");
        await Api.Tick();
        Assert.Equal(
            [("a-decision", "off"), ("a-stop", "sent")],
            (await Api.Rows()).Select(row => (row.SourceId, row.State)));
        Assert.Equal(["Card a-stop stopped"], Api.Pushed.Select(pushed => pushed.Message.Title));
    }

    [Fact]
    public async Task My_choice_is_mine_alone()
    {
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true));
        // Bob turned it off, as his page would have.
        await Api.AsUser(Api.Bob, """
            INSERT INTO group_choices (user_id, source, group_key, "on", chosen_at)
            VALUES (@bob, 'devflow', 'stopped', false, now())
            """, new { bob = Api.Bob });

        Assert.Equal([("Dev flow", "devflow", "stopped", true)], await Shown());

        // Mine changes only mine.
        Assert.Equal(StatusCodes.Status200OK, (await Choose("devflow", "stopped", false)).Status);
        Assert.Equal(StatusCodes.Status200OK, (await Choose("devflow", "stopped", true)).Status);
        Assert.Equal(
            new[] { (Api.Bob, false), (Api.Me, true) }.Order(),
            (await Api.AsAdmin<(Guid, bool)>("SELECT user_id, \"on\" FROM group_choices")).Order());

        // And what is sent: each is judged by his own.
        await Api.Notify(Harness.DevflowKey, "mine");
        await Api.Notify(Harness.DevflowKey, "bobs", body => body["to"] = Api.Bob.ToString());
        await Api.Tick();
        Assert.Equal(
            [("bobs", "off"), ("mine", "sent")],
            (await Api.Rows()).Select(row => (row.SourceId, row.State)));
    }

    [Fact]
    public async Task A_group_its_source_no_longer_has_is_not_shown_and_the_choice_is_kept()
    {
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true), ("ready", true));
        Assert.Equal(StatusCodes.Status200OK, (await Choose("devflow", "ready", false)).Status);

        // The source leaves it out: it is not shown, and cannot be chosen.
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true));
        Assert.Equal([("Dev flow", "devflow", "stopped", true)], await Shown());
        Assert.Equal(StatusCodes.Status404NotFound, (await Choose("devflow", "ready", true)).Status);
        // The choice is kept.
        Assert.Equal(
            [("ready", false)],
            await Api.AsAdmin<(string, bool)>("SELECT group_key, \"on\" FROM group_choices"));

        // Offered again, it comes back as he left it, though its default is on.
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true), ("ready", true));
        Assert.Equal(
            [("Dev flow", "devflow", "stopped", true), ("Dev flow", "devflow", "ready", false)],
            await Shown());

        // A source that never said its groups shows nothing, and one that says them later
        // appears by itself.
        Assert.DoesNotContain(await Shown(), group => group.Part == "Platform");
        await Api.SayGroups(Harness.BackupKey, "Platform", ("backups", true));
        Assert.Contains(("Platform", "backup", "backups", true), await Shown());
    }

    [Fact]
    public async Task A_choice_without_on_or_for_no_group_is_refused()
    {
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true));

        var missing = await Api.Call("PUT", $"{Groups}/devflow/stopped", new JsonObject());
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, missing.Status);
        Assert.Equal(["on"], missing.Fields);
        Assert.Equal(StatusCodes.Status404NotFound, (await Choose("devflow", "nothing", true)).Status);
        Assert.Equal(StatusCodes.Status404NotFound, (await Choose("nobody", "stopped", true)).Status);
        Assert.Empty(await Api.AsAdmin<string>("SELECT group_key FROM group_choices"));
    }
}