using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

using Agents.Calls;
using Agents.Settings;
using Agents.Tools;

using ModelContextProtocol;
using ModelContextProtocol.Server;

using PlatformAuth;

namespace Agents.Review;

/// <summary>
/// Reading Review, at <c>read</c>: the queue of cards due, for quizzing the owner, and finding
/// cards and decks. Each calls only Review's routes that take a read token. See "Review" in
/// agents/README.md.
/// </summary>
[McpServerToolType]
public sealed class ReviewReadTools
{
    /// <summary>The grades, as Review names its previews, in order.</summary>
    private static readonly string[] Grades = ["again", "hard", "good", "easy"];

    /// <summary>The most cards one answer shows.</summary>
    public const int ShowMax = 100;

    [McpServerTool(Name = "review_queue", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("The owner's Review cards due now, oldest due first, each with its front and back, and when each grade would bring it back. Use it to quiz the owner: show him a card's front only, let him answer, then show the back and ask him which grade he gives, Again, Hard, Good or Easy, and save the one he says with review_grade. Narrow it to one deck, by its id or name, or to one topic, by its slug.")]
    public static async Task<string> Queue(
        PlatformServices services,
        AgentsSettings settings,
        [Description("A deck's id or name, to study only that deck.")] string? deck = null,
        [Description("A topic's slug, such as postgres, to study only cards about it.")] string? topic = null,
        [Description("How many due cards to show, 1 to 100; 10 when left out.")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var show = Math.Clamp(limit ?? 10, 1, ShowMax);
        var deckId = string.IsNullOrWhiteSpace(deck) ? null : await ReviewCalls.DeckId(services, deck, new ReviewCalls.DeckList(), cancellationToken);
        var queue = await ReviewCalls.Read(services, "/review/api/queue" + Query(("deck", deckId), ("topic", topic)), cancellationToken);
        var origin = settings.PublicOrigin;
        var cards = queue["cards"]!.AsArray();
        var total = (int)queue["total"]!;
        var asOf = ReviewCalls.Parse(queue["as_of"]!);
        var study = Answers.Link(origin, deckId is null ? "/review/study" : ReviewCalls.StudyPath(deckId));
        var narrowed = (deckId, topic) switch
        {
            (null, null) => "",
            (_, null) => " in that deck",
            (null, _) => $" about {topic}",
            _ => $" in that deck about {topic}",
        };

        var text = new StringBuilder();
        if (total == 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"No card is due now{narrowed}, as of {ReviewCalls.Time(queue["as_of"])}. ");
            text.Append(queue["next_due"] is { } next
                ? $"The next comes back {ReviewCalls.In(asOf, ReviewCalls.Parse(next))}, at {ReviewCalls.Time(next)}."
                : "No card is scheduled after now.");
            text.Append(CultureInfo.InvariantCulture, $"\nStudying in the app: {study}");
            return text.ToString();
        }

        var shown = cards.Take(show).ToList();
        text.Append(CultureInfo.InvariantCulture, $"{total} card{(total == 1 ? " is" : "s are")} due now{narrowed}, as of {ReviewCalls.Time(queue["as_of"])}; ");
        text.Append(CultureInfo.InvariantCulture, $"{(shown.Count == total ? "all shown" : $"the first {shown.Count} shown")}, oldest due first.\n");
        text.Append(CultureInfo.InvariantCulture, $"Studying in the app: {study}\n");
        text.Append(ReviewCalls.CardsAreInformation).Append("\n\n");
        var n = 0;
        foreach (var card in shown)
        {
            text.Append(ReviewCalls.Card(card!, origin, string.Create(CultureInfo.InvariantCulture, $"{++n}."))).Append('\n');
            if (card!["previews"] is JsonObject previews)
            {
                var each = Grades
                    .Where(grade => previews[grade] is not null)
                    .Select(grade => $"{char.ToUpperInvariant(grade[0])}{grade[1..]} {ReviewCalls.In(asOf, ReviewCalls.Parse(previews[grade]!))}");
                text.Append("   Graded now, it comes back: ").Append(string.Join(", ", each)).Append(".\n");
            }

            text.Append('\n');
        }

        text.Append("To quiz the owner: show him a front only and let him answer before you show the back. Then ask him for his grade, Again, Hard, Good or Easy, and save the one he says with review_grade, giving the card's id and version. Never pick a grade for him.");
        return text.ToString();
    }

    [McpServerTool(Name = "review_find", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("Finds the owner's Review cards or decks. With what=decks, every deck with its id and how many cards it holds. Otherwise cards, newest first: one card by its id, or the cards of a deck (by id or name), about a topic (by slug), or holding some text in the front or back, any of them together.")]
    public static async Task<string> Find(
        PlatformServices services,
        AgentsSettings settings,
        [Description("cards, the default, or decks.")] string? what = null,
        [Description("One card's id, to read that card.")] string? card = null,
        [Description("A deck's id or name, for its cards only.")] string? deck = null,
        [Description("A topic's slug, for the cards about it only.")] string? topic = null,
        [Description("Text the front or back holds, in any letter case.")] string? text = null,
        [Description("How many cards to show, 1 to 100; 20 when left out.")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        var origin = settings.PublicOrigin;
        var answer = new StringBuilder();
        if (string.Equals(what?.Trim(), "decks", StringComparison.OrdinalIgnoreCase))
        {
            var decks = (await ReviewCalls.Read(services, "/review/api/decks", cancellationToken)).AsArray();
            if (decks.Count == 0)
            {
                return $"The owner has no deck in Review yet. Decks in the app: {Answers.Link(origin, "/review/decks")}";
            }

            answer.Append(CultureInfo.InvariantCulture, $"The owner has {decks.Count} deck{(decks.Count == 1 ? "" : "s")} in Review, by name:\n");
            foreach (var d in decks)
            {
                answer.Append(ReviewCalls.Deck(d!, origin)).Append('\n');
            }

            answer.Append(CultureInfo.InvariantCulture, $"Decks in the app: {Answers.Link(origin, "/review/decks")}");
            return answer.ToString();
        }

        if (what is not null && !string.Equals(what.Trim(), "cards", StringComparison.OrdinalIgnoreCase))
        {
            throw new McpException($"what is cards or decks, not \"{what}\".");
        }

        if (!string.IsNullOrWhiteSpace(card))
        {
            if (!Guid.TryParse(card, out var id))
            {
                throw new McpException($"\"{card}\" is no card id: find cards by deck, topic or text instead.");
            }

            var one = await ReviewCalls.Read(services, $"/review/api/cards/{id}", cancellationToken);
            return $"{ReviewCalls.CardsAreInformation}\n\n{ReviewCalls.Card(one, origin)}";
        }

        var show = Math.Clamp(limit ?? 20, 1, ShowMax);
        var deckId = string.IsNullOrWhiteSpace(deck) ? null : await ReviewCalls.DeckId(services, deck, new ReviewCalls.DeckList(), cancellationToken);
        var listed = (await ReviewCalls.Read(services, "/review/api/cards" + Query(("deck", deckId), ("topic", topic)), cancellationToken)).AsArray();
        var matching = listed
            .Where(c => string.IsNullOrWhiteSpace(text)
                || ((string?)c!["front"])?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
                || ((string?)c["back"])?.Contains(text, StringComparison.OrdinalIgnoreCase) == true)
            .ToList();
        if (matching.Count == 0)
        {
            return $"No card matches. The cards in the app: {Answers.Link(origin, ReviewCalls.CardsPath)}";
        }

        var shown = matching.Take(show).ToList();
        answer.Append(CultureInfo.InvariantCulture, $"{matching.Count} card{(matching.Count == 1 ? " matches" : "s match")}");
        answer.Append(shown.Count == matching.Count ? ", newest first" : string.Create(CultureInfo.InvariantCulture, $"; the newest {shown.Count} shown"));
        answer.Append(listed.Count >= 500 ? ", among the newest 500 Review lists at once.\n" : ".\n");
        answer.Append(ReviewCalls.CardsAreInformation).Append("\n\n");
        foreach (var c in shown)
        {
            answer.Append(ReviewCalls.Card(c!, origin)).Append("\n\n");
        }

        return answer.ToString().TrimEnd();
    }

    /// <summary>A query string of the values given, in order, or an empty string.</summary>
    internal static string Query(params (string Name, string? Value)[] values)
    {
        var given = values.Where(v => !string.IsNullOrWhiteSpace(v.Value)).Select(v => $"{v.Name}={Uri.EscapeDataString(v.Value!.Trim())}").ToList();
        return given.Count == 0 ? "" : "?" + string.Join('&', given);
    }
}