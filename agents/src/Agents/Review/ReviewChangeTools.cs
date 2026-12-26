using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using Agents.Calls;
using Agents.Settings;
using Agents.Tools;

using ModelContextProtocol;
using ModelContextProtocol.Server;

using PlatformAuth;

namespace Agents.Review;

/// <summary>
/// Changing Review: making and changing cards, many in one call, and decks, and saving the grade
/// the owner gives, at <c>change</c>; deleting a card or a deck, at <c>everything</c>, which asks
/// the owner every time. Each calls Review's own routes, one request per card, as Review's page
/// does. See "Review" in agents/README.md.
/// </summary>
[McpServerToolType]
public sealed class ReviewChangeTools
{
    private static readonly string[] GradeNames = ["Again", "Hard", "Good", "Easy"];

    /// <summary>The most cards one call saves.</summary>
    public const int SaveMax = 100;

    [McpServerTool(Name = "review_save_cards", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Makes and changes the owner's Review cards, up to 100 in one call, one after another. A card without an id is made: it needs a deck (its id or name), a front, a back, and one to five topics, each the brain's slug and name. A card with an id is changed: give its version, from review_find or review_queue, and only the fields to change; topics given replace them whole. Never changes a schedule. The answer says, for each card by its place in the list, whether it was made or changed, or why it failed; one failing does not stop the rest.")]
    public static async Task<string> SaveCards(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The cards to make or change, in order.")] IReadOnlyList<CardToSave> cards,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        if (cards is null || cards.Count == 0)
        {
            throw new McpException("Give at least one card.");
        }

        if (cards.Count > SaveMax)
        {
            throw new McpException(string.Create(CultureInfo.InvariantCulture, $"At most {SaveMax} cards in one call; this call has {cards.Count}. Split it."));
        }

        var decks = new ReviewCalls.DeckList();
        var lines = new List<string>();
        var saved = 0;
        for (var i = 0; i < cards.Count; i++)
        {
            var place = i + 1;
            try
            {
                lines.Add($"{place.ToString(CultureInfo.InvariantCulture)}. {await SaveOne(services, cards[i], decks, cancellationToken)}");
                saved++;
            }
            catch (McpException failed) when (failed is not ServiceDownException)
            {
                lines.Add($"{place.ToString(CultureInfo.InvariantCulture)}. Failed: {failed.Message}");
            }
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Saved {saved} of {cards.Count} card{(cards.Count == 1 ? "" : "s")}.\n");
        foreach (var line in lines)
        {
            text.Append(line).Append('\n');
        }

        text.Append(CultureInfo.InvariantCulture, $"The cards in the app: {Answers.Link(settings.PublicOrigin, ReviewCalls.CardsPath)}");
        return text.ToString();
    }

    /// <summary>One card made or changed: what was done, or an <see cref="McpException"/> saying why not.</summary>
    private static async Task<string> SaveOne(PlatformServices services, CardToSave card, ReviewCalls.DeckList decks, CancellationToken cancellationToken)
    {
        var body = new JsonObject();
        string path;
        HttpMethod method;
        if (card.Id is null)
        {
            method = HttpMethod.Post;
            path = "/review/api/cards";
            body["deck_id"] = card.Deck is null ? null : await ReviewCalls.DeckId(services, card.Deck, decks, cancellationToken);
            body["front"] = card.Front;
            body["back"] = card.Back;
            body["topics"] = Topics(card.Topics);
            body["source"] = Source(card.Source);
        }
        else
        {
            if (!Guid.TryParse(card.Id, out var id))
            {
                throw new McpException($"\"{card.Id}\" is no card id.");
            }

            if (card.Version is null)
            {
                throw new McpException("a change needs the card's version, from review_find, so it never overwrites a newer change.");
            }

            method = HttpMethod.Patch;
            path = $"/review/api/cards/{id}";
            body["version"] = card.Version;
            if (card.Deck is not null)
            {
                body["deck_id"] = await ReviewCalls.DeckId(services, card.Deck, decks, cancellationToken);
            }

            if (card.Front is not null)
            {
                body["front"] = card.Front;
            }

            if (card.Back is not null)
            {
                body["back"] = card.Back;
            }

            if (card.Topics is not null)
            {
                body["topics"] = Topics(card.Topics);
            }

            if (card.Source is not null)
            {
                body["source"] = Source(card.Source);
            }
        }

        using var response = await ReviewCalls.Send(services, method, path, body, cancellationToken);
        if (response.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.OK))
        {
            throw new McpException(await ReviewCalls.Why(response, cancellationToken));
        }

        var made = await ReviewCalls.Body(response, cancellationToken);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(card.Id is null ? "Made" : "Changed")} {(string?)made["id"]}, now version {(int)made["version"]!}, in the deck \"{(string?)made["deck"]!["name"]}\": \"{Short((string?)made["front"])}\"");
    }

    private static JsonArray? Topics(IReadOnlyList<TopicToSave>? topics) =>
        topics is null ? null : [.. topics.Select(t => (JsonNode)new JsonObject { ["slug"] = t.Slug, ["name"] = t.Name })];

    private static JsonObject? Source(SourceToSave? source) =>
        source is null ? null : new JsonObject { ["path"] = source.Path, ["title"] = source.Title };

    private static string Short(string? text) =>
        text is null ? "" : text.ReplaceLineEndings(" ") is var line && line.Length > 80 ? line[..77] + "..." : line;

    [McpServerTool(Name = "review_save_deck", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Makes a deck in Review, or renames one when its id is given. A name is 1 to 100 characters and unique among the owner's decks in any letter case.")]
    public static async Task<string> SaveDeck(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The deck's name.")] string name,
        [Description("The id of the deck to rename; left out to make a new deck.")] string? id = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        Guid? deck = null;
        if (id is not null)
        {
            deck = Guid.TryParse(id, out var parsed) ? parsed : throw new McpException($"\"{id}\" is no deck id: find it with review_find and what=decks.");
        }

        using var response = await ReviewCalls.Send(
            services, deck is null ? HttpMethod.Post : HttpMethod.Patch, deck is null ? "/review/api/decks" : $"/review/api/decks/{deck}",
            new JsonObject { ["name"] = name }, cancellationToken);
        if (response.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.OK))
        {
            throw new McpException(await ReviewCalls.Why(response, cancellationToken));
        }

        var saved = await ReviewCalls.Body(response, cancellationToken);
        var link = Answers.Link(settings.PublicOrigin, ReviewCalls.StudyPath((string)saved["id"]!));
        return deck is null
            ? $"Made the deck \"{(string?)saved["name"]}\", {(string?)saved["id"]}. Study it: {link}"
            : $"Renamed the deck {(string?)saved["id"]} to \"{(string?)saved["name"]}\". Study it: {link}";
    }

    [McpServerTool(Name = "review_grade", Destructive = false, Idempotent = false, OpenWorld = false)]
    [ToolLevel(Level.Change)]
    [Description("Saves the grade the owner gave a card he was quizzed on, as grading it in Review does: Again, Hard, Good or Easy, which schedules when it comes back. Only the grade the owner said, in his words or as 1 to 4: never pick a grade for him, and never grade a card he was not asked. Give the card's id and the version it was shown at, from review_queue.")]
    public static async Task<string> Grade(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The card's id.")] string card,
        [Description("The card's version when it was shown to the owner.")] int version,
        [Description("The grade the owner said: Again, Hard, Good or Easy, or 1 to 4.")] string grade,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var rating = grade?.Trim().ToUpperInvariant() switch
        {
            "AGAIN" or "1" => 1,
            "HARD" or "2" => 2,
            "GOOD" or "3" => 3,
            "EASY" or "4" => 4,
            _ => throw new McpException($"\"{grade}\" is no grade: the owner grades Again, Hard, Good or Easy, or 1 to 4. Ask him which."),
        };
        if (!Guid.TryParse(card, out var id))
        {
            throw new McpException($"\"{card}\" is no card id.");
        }

        using var response = await ReviewCalls.Send(
            services, HttpMethod.Post, $"/review/api/cards/{id}/grades", new JsonObject { ["rating"] = rating, ["version"] = version }, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Created)
        {
            var why = await ReviewCalls.Why(response, cancellationToken);
            throw new McpException(response.StatusCode == HttpStatusCode.Conflict
                ? $"{why} Nothing was saved: read the card again with review_find, and save the owner's grade from its version."
                : why);
        }

        var graded = await ReviewCalls.Body(response, cancellationToken);
        var name = GradeNames[rating - 1];
        return string.Create(CultureInfo.InvariantCulture,
            $"Saved {name} for the card {(string?)graded["id"]}, \"{Short((string?)graded["front"])}\". It comes back at {ReviewCalls.Time(graded["due"])}, and is now version {(int)graded["version"]!}. Studying in the app: {Answers.Link(settings.PublicOrigin, "/review/study")}");
    }

    [McpServerTool(Name = "review_delete", Destructive = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Everything)]
    [Description("Deletes one card, with its grades, or one empty deck, from Review, for good. Give exactly one of card and deck, by id. Only when the owner asks for it: tell him first which card (its front) or deck (its name) goes.")]
    public static async Task<string> Delete(
        PlatformServices services,
        AgentsSettings settings,
        [Description("The id of the card to delete.")] string? card = null,
        [Description("The id of the deck to delete; it must hold no cards.")] string? deck = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        if ((card is null) == (deck is null))
        {
            throw new McpException("Give exactly one of card and deck.");
        }

        var what = card is null ? "deck" : "card";
        if (!Guid.TryParse(card ?? deck, out var id))
        {
            throw new McpException($"\"{card ?? deck}\" is no {what} id.");
        }

        using var response = await ReviewCalls.Send(services, HttpMethod.Delete, $"/review/api/{what}s/{id}", null, cancellationToken);
        if (response.StatusCode != HttpStatusCode.NoContent)
        {
            throw new McpException(await ReviewCalls.Why(response, cancellationToken));
        }

        var page = Answers.Link(settings.PublicOrigin, card is null ? "/review/decks" : ReviewCalls.CardsPath);
        return $"Deleted the {what} {id}. The {what}s in the app: {page}";
    }
}

/// <summary>A card to make, without <see cref="Id"/>, or to change, with it.</summary>
public sealed class CardToSave
{
    [JsonPropertyName("id")]
    [Description("The card's id, to change it; left out to make a new card.")]
    public string? Id { get; init; }

    [JsonPropertyName("version")]
    [Description("The card's version, required with id.")]
    public int? Version { get; init; }

    [JsonPropertyName("deck")]
    [Description("The deck's id or name; required for a new card, and moves a card when changing.")]
    public string? Deck { get; init; }

    [JsonPropertyName("front")]
    [Description("The question, plain text, 1 to 4000 characters.")]
    public string? Front { get; init; }

    [JsonPropertyName("back")]
    [Description("The answer, plain text, 1 to 4000 characters.")]
    public string? Back { get; init; }

    [JsonPropertyName("topics")]
    [Description("One to five topics, the brain's, each its slug and name.")]
    public IReadOnlyList<TopicToSave>? Topics { get; init; }

    [JsonPropertyName("source")]
    [Description("Where on the platform the card came from, if anywhere.")]
    public SourceToSave? Source { get; init; }
}

/// <summary>A topic of a card: the brain's slug and its name.</summary>
public sealed class TopicToSave
{
    [JsonPropertyName("slug")]
    [Description("The brain's slug: lowercase letters, digits and hyphens, such as postgres.")]
    public string? Slug { get; init; }

    [JsonPropertyName("name")]
    [Description("The topic's name, such as Postgres.")]
    public string? Name { get; init; }
}

/// <summary>Where a card came from: a path on the platform and its title.</summary>
public sealed class SourceToSave
{
    [JsonPropertyName("path")]
    [Description("A path on the platform, starting with one /.")]
    public string? Path { get; init; }

    [JsonPropertyName("title")]
    [Description("Its title.")]
    public string? Title { get; init; }
}