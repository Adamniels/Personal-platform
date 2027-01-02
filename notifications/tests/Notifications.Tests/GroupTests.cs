using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

// Named as the card that asked for them names them, rather than in PascalCase, so its acceptance
// finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// A source says its groups, <c>PUT /notifications/api/source/groups</c>, as it starts and again
/// whenever it likes. See "How a feature sends a notification" in notifications/README.md.
/// </summary>
public sealed class GroupTests : IAsyncLifetime
{
    private Api? _api;

    private Api Api => _api!;

    public async ValueTask InitializeAsync() => _api = await Api.Start();

    public async ValueTask DisposeAsync() => await Api.DisposeAsync();

    private sealed record Group(string Source, string Key, string SourceName, string Name, string Description, bool OnByDefault, int Position);

    private Task<List<Group>> Groups() => Api.AsAdmin<Group>(
        "SELECT source AS Source, key AS Key, source_name AS SourceName, name AS Name, description AS Description, on_by_default AS OnByDefault, position AS Position FROM groups ORDER BY source, position");

    private static JsonObject Entry(string key, string name, string description, bool on) => new()
    {
        ["key"] = key,
        ["name"] = name,
        ["description"] = description,
        ["on_by_default"] = on,
    };

    private Task<Answer> Say(JsonNode body, string key = Harness.DevflowKey) =>
        Api.AsSource(key, "PUT", "/notifications/api/source/groups", body);

    [Fact]
    public async Task A_source_says_its_groups_and_saying_them_again_changes_them()
    {
        var first = new JsonObject
        {
            ["name"] = "Dev flow",
            ["groups"] = new JsonArray(
                Entry("stopped", "Something stopped", "A card or a feature stopped.", true),
                Entry("ready", "Ready for you", "A feature is ready to merge.", true),
                Entry("decisions", "Decisions to look at", "A decision an agent made.", false)),
        };
        Assert.Equal(StatusCodes.Status204NoContent, (await Say(first)).Status);
        // Saying the same again changes nothing.
        Assert.Equal(StatusCodes.Status204NoContent, (await Say(first)).Status);
        Assert.Equal(
        [
            new("devflow", "stopped", "Dev flow", "Something stopped", "A card or a feature stopped.", true, 0),
            new("devflow", "ready", "Dev flow", "Ready for you", "A feature is ready to merge.", true, 1),
            new("devflow", "decisions", "Dev flow", "Decisions to look at", "A decision an agent made.", false, 2),
        ], await Groups());

        // What the owner chose, as the page of a later card writes it.
        await Api.AsUser(Api.Me, """
            INSERT INTO group_choices (user_id, source, group_key, "on", chosen_at)
            VALUES (@me, 'devflow', 'decisions', true, now()), (@me, 'devflow', 'ready', false, now())
            """, new { me = Api.Me });

        // A name and a description change, the order changes, a new group is added, and one is
        // left out.
        var second = new JsonObject
        {
            ["name"] = "Dev flow",
            ["groups"] = new JsonArray(
                Entry("decisions", "Decisions to look at", "A decision an agent made.", false),
                Entry("stopped", "Something stopped working", "A card, a feature or a project stopped.", true),
                Entry("answer", "Needs an answer", "A question waits for you.", true)),
        };
        Assert.Equal(StatusCodes.Status204NoContent, (await Say(second)).Status);
        Assert.Equal(
        [
            new("devflow", "decisions", "Dev flow", "Decisions to look at", "A decision an agent made.", false, 0),
            new("devflow", "stopped", "Dev flow", "Something stopped working", "A card, a feature or a project stopped.", true, 1),
            new("devflow", "answer", "Dev flow", "Needs an answer", "A question waits for you.", true, 2),
        ], await Groups());

        // What the owner chose is kept, the left out group's too, for when it is offered again.
        Assert.Equal(
            [("decisions", true), ("ready", false)],
            await Api.AsAdmin<(string, bool)>("SELECT group_key, \"on\" FROM group_choices ORDER BY group_key"));

        // And an empty list offers nothing.
        Assert.Equal(StatusCodes.Status204NoContent, (await Say(new JsonObject { ["name"] = "Dev flow", ["groups"] = new JsonArray() })).Status);
        Assert.Empty(await Groups());
    }

    [Fact]
    public async Task Two_sources_may_share_a_display_name()
    {
        await Api.SayGroups(Harness.BackupKey, "Platform", ("backups", true));
        await Api.SayGroups(Harness.ReleaseKey, "Platform", ("releases", true));

        Assert.Equal(
            [("backup", "backups", "Platform"), ("release", "releases", "Platform")],
            (await Groups()).Select(group => (group.Source, group.Key, group.SourceName)));
    }

    [Fact]
    public async Task A_malformed_list_is_refused_naming_the_field()
    {
        await Api.SayGroups(Harness.DevflowKey, "Dev flow", ("stopped", true));

        var refused = await Say(new JsonObject
        {
            ["name"] = "",
            ["groups"] = new JsonArray(
                Entry("Stopped", "Something stopped", "A card stopped.", true),
                Entry("ready", new string('n', 61), "", true),
                new JsonObject { ["key"] = "ready", ["name"] = "Ready", ["description"] = "Ready." },
                null),
        });

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, refused.Status);
        Assert.Equal(
            ["groups[0].key", "groups[1].description", "groups[1].name", "groups[2].key", "groups[2].on_by_default", "groups[3]", "name"],
            refused.Fields.Order(StringComparer.Ordinal));

        var tooMany = await Say(new JsonObject
        {
            ["name"] = "Dev flow",
            ["groups"] = new JsonArray([.. Enumerable.Range(0, 21).Select(i => (JsonNode)Entry($"g{i}", "A group", "What it tells.", true))]),
        });
        Assert.Equal(["groups"], tooMany.Fields);
        Assert.Equal(["groups"], (await Say(new JsonObject { ["name"] = "Dev flow" })).Fields);

        // Nothing refused changed anything.
        Assert.Equal(["stopped"], (await Groups()).Select(group => group.Key));
    }
}