using System.Globalization;

using DevFlow.Cards;

namespace DevFlow.Boards;

/// <summary>
/// When one of the owner's steps can be done, the one rule the board and the list of what needs
/// him read, so the two never disagree. A step can be done now when nothing blocks it, every card
/// before it in its feature's order is done, and, when no card comes after it, its feature is
/// merged. Any other open step comes later, with what it waits for in words. See "What waits" and
/// "The board" in devflow/README.md.
/// </summary>
public static class OwnerSteps
{
    /// <summary>What a step waits for while its feature is not merged and no card comes after
    /// it.</summary>
    public const string WhenMerged = "Can start when the feature is merged";

    /// <summary>
    /// What each of the owner's steps among <paramref name="entries"/> waits for, by its number:
    /// null when it can be done now, otherwise the words. In this order, the first that holds:
    /// <list type="bullet">
    /// <item>What blocks it, "Waits for &lt;title&gt;", each blocker by its title when it is an issue
    /// of the project, and as it is named otherwise.</item>
    /// <item>For a card of a feature, the nearest card before it in the feature's order that is not
    /// done, an ignored one left out, "Waits for &lt;title&gt;".</item>
    /// <item>For a card of a feature with no card after it, or an issue under a feature that is no
    /// card of it, while the feature is not merged, <see cref="WhenMerged"/>.</item>
    /// </list>
    /// A step on its own, or under an issue Dev flow holds no feature for, waits only for what
    /// blocks it.
    /// </summary>
    /// <param name="features">The project's features Dev flow holds.</param>
    /// <param name="entries">The project's cards and its stored issues, as the board reads them.</param>
    public static IReadOnlyDictionary<int, string?> Of(IReadOnlyList<BoardFeature> features, IReadOnlyList<BoardEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(entries);
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            titles.TryAdd(string.Create(CultureInfo.InvariantCulture, $"#{entry.Number}"), entry.Title);
        }

        var byNumber = features.ToDictionary(feature => feature.Number);
        var waits = new Dictionary<int, string?>();
        foreach (var step in entries.Where(entry => entry.IsOwnerStep))
        {
            waits[step.Number] = Waits(step, byNumber, entries, titles);
        }

        return waits;
    }

    private static string? Waits(BoardEntry step, Dictionary<int, BoardFeature> features, IReadOnlyList<BoardEntry> entries, Dictionary<string, string> titles)
    {
        if (step.WaitsFor.Count > 0)
        {
            return $"Waits for {CardPicker.Listed([.. step.WaitsFor.Select(name => titles.GetValueOrDefault(name, name))])}";
        }

        if (step.Feature is { } number && step.Position is { } position)
        {
            var others = entries.Where(entry => entry.Feature == number && entry.Position is not null && entry.Number != step.Number && entry.State != "ignored").ToList();
            if (others.Where(card => card.Position < position && card.State != "done").OrderByDescending(card => card.Position).FirstOrDefault() is { } before)
            {
                return $"Waits for {before.Title}";
            }

            var merged = features.TryGetValue(number, out var feature) && feature.State == "merged";
            return others.Any(card => card.Position > position) || merged ? null : WhenMerged;
        }

        // An issue under a feature that is no card of it: its feature's order does not hold it, so
        // it is done once the feature is.
        if (step.State is null && step.Parent is { } parent && features.TryGetValue(parent, out var under))
        {
            return under.State is "merged" or "closed" ? null : WhenMerged;
        }

        return null;
    }
}
