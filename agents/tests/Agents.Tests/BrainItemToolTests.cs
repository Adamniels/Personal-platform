using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using Agents.Tools;

using PlatformAuth;

using static Agents.Tests.ReviewToolCall;

namespace Agents.Tests;

/// <summary>
/// <c>brain_change_item</c>, at everything, against the brain answered from memory: what each
/// action sends the brain, and the text it answers. That the brain takes an everything token on
/// the item routes, refuses a change one, and marks what comes through it with the key's id is
/// the brain's own test, <c>tests/test_items_through_agents.py</c> in Brain/.
/// </summary>
public sealed class BrainItemToolTests
{
    private static readonly Guid KeyId = Guid.Parse("0190a8f0-0000-7000-8000-00000000a6e8");
    private static readonly Guid ItemId = Guid.Parse("0190a8f0-0000-7000-8000-0000000001e1");
    private static readonly Guid NewerId = Guid.Parse("0190a8f0-0000-7000-8000-0000000001e2");
    private static readonly string[] Writing = ["writing"];

    /// <summary>An item as the brain answers a change, marked as made through the key.</summary>
    private static JsonObject Marked(Guid id, string kind, string content, string status = "active")
    {
        var item = FakeBrain.Item(id, kind, content, status);
        item["agent_key_id"] = KeyId.ToString();
        item["evidence"] = new JsonArray();
        item["relations"] = new JsonArray();
        return item;
    }

    [Fact]
    public async Task AnEntrysLinkIsUnderActivity()
    {
        // An entry's page is under Activity, /brain/activity/<id>, and the way to find anything is
        // Activity's search: no answer links to Everything, which is no longer a page.
        var found = FakeBrain.Item(ItemId, "rule", "Keep answers short.");
        found.Remove("topics");
        found.Remove("entities");
        found["subjects"] = new JsonObject { ["topics"] = new JsonArray(), ["entities"] = new JsonArray() };
        found["last_supported_at"] = "2026-12-20T10:00:00Z";
        found["stale"] = false;
        found["evidence"] = new JsonArray();
        found["excerpt"] = "Keep <mark>answers</mark> short.";
        var brain = new FakeBrain();
        brain.Answer = sent => (sent.Method, sent.PathAndQuery) switch
        {
            ("GET", "/brain/api/search?q=answers&limit=20") => FakeBrain.Json(HttpStatusCode.OK, new JsonArray(found)),
            ("GET", "/brain/api/search?q=zeppelin&limit=20") => FakeBrain.Json(HttpStatusCode.OK, new JsonArray()),
            ("GET", "/brain/api/entities") => FakeBrain.Json(HttpStatusCode.OK, new JsonArray()),
            ("POST", "/brain/api/items") => FakeBrain.Json(HttpStatusCode.Created, Marked(NewerId, "rule", "Answer in English.")),
            _ => null,
        };
        await using var agents = await Harness.Start(brain: brain);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything, keyId: KeyId));

        var searched = await ReviewToolCall.Text(client, "brain_search", new() { ["text"] = "answers" });
        var none = await ReviewToolCall.Text(client, "brain_search", new() { ["text"] = "zeppelin" });
        var named = await ReviewToolCall.Text(client, "brain_search", new() { ["what"] = "entities" });
        var added = await ReviewToolCall.Text(client, "brain_change_item", new() { ["action"] = "add", ["kind"] = "rule", ["text"] = "Answer in English." });

        Assert.Contains($"https://platform.test/brain/activity/{ItemId}", searched, StringComparison.Ordinal);
        Assert.Contains($"https://platform.test/brain/activity/{NewerId}", added, StringComparison.Ordinal);
        foreach (var answer in new[] { searched, none, named })
        {
            Assert.Contains("https://platform.test/brain/activity", answer, StringComparison.Ordinal);
        }

        foreach (var answer in new[] { searched, none, named, added })
        {
            Assert.DoesNotContain("/brain/everything", answer, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Brain_change_item_carries_requires_user_interaction()
    {
        await using var agents = await Harness.Start(brain: new FakeBrain());

        await using var everything = await agents.Connect(agents.Core.NewKey(Level.Everything));
        var listed = (await everything.ListToolsAsync(cancellationToken: Ct)).ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        var meta = listed["brain_change_item"].ProtocolTool.Meta;
        Assert.NotNull(meta);
        Assert.True(meta.TryGetPropertyValue(ToolLevels.RequiresUserInteraction, out var mark));
        Assert.Equal(JsonValueKind.True, mark!.GetValueKind());
        // The only brain tool that asks every time.
        foreach (var name in new[] { "brain_search", "brain_item", "brain_now", "brain_history", "brain_name", "brain_record_event" })
        {
            Assert.False(listed[name].ProtocolTool.Meta?.ContainsKey(ToolLevels.RequiresUserInteraction) ?? false, name);
        }

        // A change key neither sees it nor calls it.
        await using var change = await agents.Connect(agents.Core.NewKey(Level.Change));
        var forChange = (await change.ListToolsAsync(cancellationToken: Ct)).Select(tool => tool.Name).ToList();
        Assert.DoesNotContain("brain_change_item", forChange);
        Assert.Contains("brain_record_event", forChange);
    }

    [Fact]
    public async Task Brain_change_item_takes_the_whole_text_as_a_parameter()
    {
        // Spaces, a line break and quotation marks: the text is sent as given, never trimmed,
        // rewritten or composed, so the question Claude Code asks shows what is stored.
        const string Stored = "  Keep answers short.\nAsk before \"big\" changes.  ";
        const string Edited = "Keep answers short, and say why.";
        var brain = new FakeBrain();
        brain.Answer = sent => (sent.Method, sent.PathAndQuery) switch
        {
            ("POST", "/brain/api/items") => FakeBrain.Json(HttpStatusCode.Created, Marked(ItemId, "rule", Stored)),
            ("GET", var p) when p == $"/brain/api/items/{ItemId}" => FakeBrain.Json(HttpStatusCode.OK, Marked(ItemId, "rule", Stored)),
            ("POST", var p) when p == $"/brain/api/items/{ItemId}/edit" => FakeBrain.Json(HttpStatusCode.Created, Marked(NewerId, "rule", Edited)),
            _ => null,
        };
        await using var agents = await Harness.Start(brain: brain);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything, keyId: KeyId));

        // The schema names the text a parameter of its own, so the call carries it whole.
        var tool = (await client.ListToolsAsync(cancellationToken: Ct)).Single(t => t.Name == "brain_change_item");
        var properties = tool.JsonSchema.GetProperty("properties");
        Assert.True(properties.TryGetProperty("text", out var text));
        Assert.Contains("exactly", text.GetProperty("description").GetString(), StringComparison.Ordinal);

        var added = await ReviewToolCall.Text(client, "brain_change_item", new() { ["action"] = "add", ["kind"] = "rule", ["text"] = Stored });
        var sent = brain.Requests[^1];
        Assert.Contains(sent.Token, agents.Core.Issued);
        Assert.False(sent.HasOrigin);
        Assert.Equal(new JsonObject { ["kind"] = "rule", ["content"] = Stored }.ToJsonString(), sent.Body!.ToJsonString());
        Assert.Contains("through an agent", added, StringComparison.Ordinal);
        Assert.Contains(KeyId.ToString(), added, StringComparison.Ordinal);
        Assert.Contains($"https://platform.test/brain/activity/{ItemId}", added, StringComparison.Ordinal);

        // An edit reads the item's kind and sends the new text as given.
        var edited = await ReviewToolCall.Text(client, "brain_change_item", new() { ["action"] = "edit", ["item"] = ItemId.ToString(), ["text"] = Edited });
        Assert.Equal(new JsonObject { ["kind"] = "rule", ["content"] = Edited }.ToJsonString(), brain.Requests[^1].Body!.ToJsonString());
        Assert.Contains(NewerId.ToString(), edited, StringComparison.Ordinal);

        // Without the text, nothing is stored.
        var count = brain.Requests.Count;
        var missing = await Error(client, "brain_change_item", new() { ["action"] = "add", ["kind"] = "rule" });
        Assert.Contains("text", missing, StringComparison.Ordinal);
        Assert.Equal(count, brain.Requests.Count);
    }

    [Fact]
    public async Task Brain_change_item_confirms_retires_restores_and_replaces()
    {
        var brain = new FakeBrain();
        brain.Answer = sent => (sent.Method, sent.PathAndQuery) switch
        {
            ("POST", var p) when p == $"/brain/api/items/{ItemId}/confirm" => FakeBrain.Json(HttpStatusCode.OK, Marked(ItemId, "state", "Busy.")),
            ("POST", var p) when p == $"/brain/api/items/{ItemId}/retire" => FakeBrain.Json(HttpStatusCode.OK, Marked(ItemId, "state", "Busy.", "inactive")),
            ("POST", var p) when p == $"/brain/api/items/{ItemId}/restore" => FakeBrain.Detail(HttpStatusCode.Conflict, "the item is active, there is nothing to restore"),
            ("POST", var p) when p == $"/brain/api/items/{ItemId}/replace" => FakeBrain.Json(HttpStatusCode.OK, Marked(ItemId, "decision", "Use SQLite.", "inactive")),
            _ => null,
        };
        await using var agents = await Harness.Start(brain: brain);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything, keyId: KeyId));
        var item = ItemId.ToString();

        Assert.Contains("still holds", await ReviewToolCall.Text(client, "brain_change_item", new() { ["action"] = "confirm", ["item"] = item }), StringComparison.Ordinal);
        Assert.Null(brain.Requests[^1].Body);
        Assert.Contains("Retired", await ReviewToolCall.Text(client, "brain_change_item", new() { ["action"] = "retire", ["item"] = item }), StringComparison.Ordinal);
        Assert.Contains("nothing to restore", await Error(client, "brain_change_item", new() { ["action"] = "restore", ["item"] = item }), StringComparison.Ordinal);
        var replaced = await ReviewToolCall.Text(client, "brain_change_item", new() { ["action"] = "replace", ["item"] = item, ["by"] = NewerId.ToString() });
        Assert.Equal(NewerId.ToString(), (string?)brain.Requests[^1].Body!["replaced_by"]);
        Assert.Contains(NewerId.ToString(), replaced, StringComparison.Ordinal);

        Assert.Equal(
            [$"POST /brain/api/items/{ItemId}/confirm", $"POST /brain/api/items/{ItemId}/retire", $"POST /brain/api/items/{ItemId}/restore", $"POST /brain/api/items/{ItemId}/replace"],
            brain.Requests.Select(sent => $"{sent.Method} {sent.PathAndQuery}"));

        // An unknown action, or one without its item, reaches nothing.
        Assert.Contains("action is one of", await Error(client, "brain_change_item", new() { ["action"] = "delete", ["item"] = item }), StringComparison.Ordinal);
        Assert.Contains("item", await Error(client, "brain_change_item", new() { ["action"] = "retire" }), StringComparison.Ordinal);
        Assert.Equal(4, brain.Requests.Count);
    }

    [Fact]
    public async Task Brain_change_item_adds_each_kind_with_what_it_needs()
    {
        var brain = new FakeBrain();
        brain.Answer = sent => sent.PathAndQuery == "/brain/api/items"
            ? FakeBrain.Json(HttpStatusCode.Created, Marked(ItemId, (string)sent.Body!["kind"]!, (string)sent.Body!["content"]!))
            : null;
        await using var agents = await Harness.Start(brain: brain);
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything, keyId: KeyId));

        await ReviewToolCall.Text(client, "brain_change_item", new()
        {
            ["action"] = "add",
            ["kind"] = "profile",
            ["category"] = "preferences",
            ["text"] = "Prose over bullet points.",
            ["topics"] = Writing,
        });
        Assert.Equal(
            new JsonObject { ["kind"] = "profile", ["content"] = "Prose over bullet points.", ["category"] = "preferences", ["topics"] = new JsonArray("writing") }.ToJsonString(),
            brain.Requests[^1].Body!.ToJsonString());

        await ReviewToolCall.Text(client, "brain_change_item", new()
        {
            ["action"] = "add",
            ["kind"] = "decision",
            ["text"] = "Use Postgres.",
            ["reasoning"] = "One database for every feature.",
        });
        var decision = brain.Requests[^1].Body!.AsObject();
        Assert.Equal("One database for every feature.", (string?)decision["details"]!["reasoning"]);

        await ReviewToolCall.Text(client, "brain_change_item", new()
        {
            ["action"] = "add",
            ["kind"] = "history",
            ["text"] = "Moved to Postgres 18.",
            ["when"] = "2026-11-01",
            ["precision"] = "day",
        });
        var history = brain.Requests[^1].Body!.AsObject();
        Assert.Equal("2026-11-01T00:00:00Z", (string?)history["occurred_at"]);
        Assert.Equal("day", (string?)history["occurred_precision"]);

        // A history entry says when; a profile entry its category: asked for, not guessed.
        Assert.Contains("when", await Error(client, "brain_change_item", new() { ["action"] = "add", ["kind"] = "history", ["text"] = "Moved." }), StringComparison.Ordinal);
        Assert.Contains("category", await Error(client, "brain_change_item", new() { ["action"] = "add", ["kind"] = "profile", ["text"] = "Kind." }), StringComparison.Ordinal);
        Assert.Equal(3, brain.Requests.Count);
    }
}