using System.Globalization;
using System.Text;

using DevFlow.Reading;

namespace DevFlow.Telling;

/// <summary>One thing in the list of what waits as the owner is told it: its key in Needs you, the
/// group it is told in, and what the notification says and where a press leads.</summary>
/// <param name="Key">The key Needs you names it by, as <c>devflow/web/src/waiting.tsx</c> makes
/// it, such as <c>card/&lt;project&gt;/&lt;number&gt;</c>.</param>
/// <param name="Group">The key of its group, one of <see cref="Groups"/>.</param>
/// <param name="Title">What happened and to what, cut to the contract's length.</param>
/// <param name="Body">The project's name and, where the list has one, the reason, cut to the
/// contract's length.</param>
/// <param name="Path">Its own page, <c>/devflow?item=&lt;key&gt;</c>, or where the link is
/// renewed.</param>
public sealed record WaitingItem(string Key, string Group, string Title, string Body, string Path);

/// <summary>
/// The list of what waits, <see cref="WaitingList"/>, as the things the owner is told about: every
/// kind in it has its group, its text and its address here, but what he stopped himself, a card, a
/// feature or a run, and the steps that are for later, which are told nothing. See "Telling the
/// owner" in devflow/README.md.
/// </summary>
public static class WaitingItems
{
    /// <summary>The longest title the notification service takes, in characters.</summary>
    public const int TitleLength = 120;

    /// <summary>The longest body it takes.</summary>
    public const int BodyLength = 300;

    /// <summary>The key of the GitHub link to renew, which has no page of its own in Needs you.</summary>
    public const string RelinkKey = "relink";

    /// <summary>Where the link is renewed.</summary>
    public const string RelinkPath = "/devflow/projects";

    /// <summary>Every item of <paramref name="list"/> that is told, each key and group once, in the
    /// list's order.</summary>
    public static IReadOnlyList<WaitingItem> Of(WaitingList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var items = new List<WaitingItem>();
        foreach (var own in list.OwnItems)
        {
            switch (own)
            {
                case ProjectStoppedItem stop:
                    items.Add(Item($"stopped/{stop.ProjectId}", Groups.Stopped, $"Project stopped: {stop.ProjectName}",
                        stop.ProjectName, $"Something landed on {stop.Branch} that Dev flow did not put there"));
                    break;
                case BudgetReachedItem budget:
                    items.Add(Item($"budget/{budget.ProjectId}", Groups.Stopped, $"Daily budget reached: {budget.ProjectName}",
                        budget.ProjectName, "It starts nothing new until midnight, or until you raise its budget"));
                    break;
                default:
                    break;
            }
        }

        items.AddRange(list.Cards.Select(card => Item(
            $"card/{card.ProjectId}/{Number(card.Number)}",
            Groups.Ready,
            $"{(card.CanMerge ? "Ready to merge" : "Pull request waits")}: {card.Title}",
            card.ProjectName,
            card.Reason)));
        items.AddRange(list.StoppedCards.Where(card => !card.StoppedByOwner).Select(card => Item(
            $"card/{card.ProjectId}/{Number(card.Number)}", Groups.Stopped, $"Card stopped: {card.Title}", card.ProjectName, card.Reason)));
        // Every feature held is one the owner stopped himself: none is told.
        items.AddRange(list.RefusedCards.Select(card => Item(
            $"refused/{card.ProjectId}/{Number(card.Number)}",
            Groups.Answer,
            $"Too thin to build: {card.Title}",
            card.ProjectName,
            card.Missing.Count == 0 ? null : string.Join(' ', card.Missing))));
        items.AddRange(list.FailingProjects.Select(project => Item(
            $"failing/{project.ProjectId}", Groups.Stopped, $"Cannot run its cards: {project.ProjectName}", project.ProjectName, project.Reason)));
        items.AddRange(list.Decisions.Select(decision => Item(
            $"decision/{decision.Id}",
            Groups.Decision,
            $"Decision to look at: {decision.Question ?? decision.Chosen}",
            decision.ProjectName,
            $"#{Number(decision.CardNumber)} {decision.CardTitle}")));
        items.AddRange(list.Features.Select(feature => Item(
            $"feature/{feature.ProjectId}/{Number(feature.Number)}",
            Groups.Ready,
            $"{(feature.State == "ready" ? "Feature ready to merge" : "Feature waits for you")}: {feature.Title}",
            feature.ProjectName,
            feature.Reason)));
        items.AddRange(list.QuestionCards.Select(card => Item(
            $"questions/{card.ProjectId}/{Number(card.Number)}",
            Groups.Answer,
            $"Questions before starting: {card.Title}",
            card.ProjectName,
            card.Questions.Count == 1 ? "1 question before it starts" : $"{Number(card.Questions.Count)} questions before it starts")));
        items.AddRange(list.SetupProjects.Select(project => Item(
            $"setup-check/{project.ProjectId}",
            Groups.Stopped,
            $"Setup check failed: {project.ProjectName}",
            project.ProjectName,
            $"The check of its setup ended with exit code {Number(project.ExitCode)}")));
        items.AddRange(list.SetupRuns.Select(project => project.State == "stopped"
            ? Item($"setup-run/{project.ProjectId}", Groups.Stopped, $"Setup stopped: {project.ProjectName}", project.ProjectName, project.Reason)
            : Item($"setup-run/{project.ProjectId}", Groups.Ready, $"Setup waits for you: {project.ProjectName}", project.ProjectName, project.Reason)));
        items.AddRange(list.FeatureDecisions.Select(decision => Item(
            $"decision/{decision.ProjectId}/{Number(decision.CardNumber)}/{decision.RunId}/{Number(decision.Position)}",
            Groups.Decision,
            $"Decision to answer: {decision.Question ?? decision.Chosen}",
            decision.ProjectName,
            decision.FeatureTitle)));
        items.AddRange(list.Steps.Select(step => Item(
            $"step/{step.ProjectId}/{Number(step.Number)}", Groups.Step, $"Your step: {step.Title}", step.ProjectName, reason: null)));
        // What is for later, Later, is never told: it is in no count either.
        if (list.NeedsRelink)
        {
            items.Add(new WaitingItem(
                RelinkKey,
                Groups.Answer,
                "Renew your GitHub link",
                "Your GitHub link has expired. You can read, but not merge or comment.",
                RelinkPath));
        }

        return [.. items.DistinctBy(item => (item.Key, item.Group))];
    }

    /// <summary>An item on its own page, its body the project's name and the reason where there is
    /// one.</summary>
    private static WaitingItem Item(string key, string group, string title, string project, string? reason) => new(
        key,
        group,
        Cut(title, TitleLength),
        Cut(Plain(reason) is { Length: > 0 } why ? $"{project} · {why}" : project, BodyLength),
        $"/devflow?item={key}");

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// <paramref name="text"/> on one line: every run of whitespace and control characters, line
    /// breaks among them, one space, and the ends trimmed. The text came from GitHub or an agent and
    /// is sent as plain text, never read as markup.
    /// </summary>
    internal static string Plain(string? text)
    {
        if (text is null)
        {
            return "";
        }

        var plain = new StringBuilder(text.Length);
        var space = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
            {
                space = plain.Length > 0;
                continue;
            }

            if (space)
            {
                plain.Append(' ');
                space = false;
            }

            plain.Append(rune.ToString());
        }

        return plain.ToString();
    }

    /// <summary>
    /// <paramref name="text"/>, plain, at most <paramref name="limit"/> characters, counted as the
    /// service counts them, so an emoji is one and never cut in half: cut at the last space that
    /// leaves the first half, or in a word when none does, with <c>…</c> as its last.
    /// </summary>
    internal static string Cut(string text, int limit)
    {
        var plain = Plain(text);
        var runes = plain.EnumerateRunes().ToArray();
        if (runes.Length <= limit)
        {
            return plain;
        }

        var kept = runes[..(limit - 1)];
        var space = Array.FindLastIndex(kept, rune => rune.Value == ' ');
        if (space >= kept.Length / 2)
        {
            kept = kept[..space];
        }

        return string.Concat(kept.Select(rune => rune.ToString())).TrimEnd() + "…";
    }
}