using System.Reflection;
using System.Text.Json.Serialization;

using DevFlow.Protocol;
using DevFlow.Reading;
using DevFlow.Telling;

namespace DevFlow.Tests.Telling;

/// <summary>Each kind of thing in the list of what waits, as the list gives it, for
/// <see cref="TellingTests.Every_kind_has_its_group_its_text_and_its_address"/>.</summary>
internal static class Kinds
{
    public static readonly Guid Project = Waiting.Project;

    private static readonly Guid Run = Guid.Parse("0190a8f0-0000-7000-8000-0000000000e1");
    private static readonly Guid Decision = Guid.Parse("0190a8f0-0000-7000-8000-0000000000d1");
    private static readonly Uri Issue = new("https://github.com/Adamniels/trailnotes/issues/7");
    private static readonly Uri Pull = new("https://github.com/Adamniels/trailnotes/pull/70");
    private static readonly DateTimeOffset At = Waiting.At;

    private static FeatureItem Feature(string state, string? reason) =>
        new(Project, "trailnotes", "Adamniels", 3, "Routes", Issue, state, reason, 71, Pull, null, 0, At, null, null);

    private static SetupRunItem SetupRun(string state, string? reason) =>
        new(Project, "trailnotes", "Adamniels", state, reason, 72, Pull, null, At);

    private static WaitingItem Item(string key, string group, string title, string body) =>
        new(key, group, title, body, $"/devflow?item={key}");

    /// <summary>For each kind, named by its list in <see cref="WaitingList"/>, an own item by its
    /// <c>kind</c>, or <c>NeedsRelink</c>: each case, a list holding one such item and what is
    /// told of it, nothing for what is never told.</summary>
    public static readonly IReadOnlyDictionary<string, (WaitingList List, WaitingItem[] Told)[]> Cases = new Dictionary<string, (WaitingList, WaitingItem[])[]>
    {
        ["OwnItems/project_stopped"] =
        [
            (Waiting.Empty with { OwnItems = [new ProjectStoppedItem(Project, "trailnotes", "Adamniels", "main", "push", "octo-stranger", new string('b', 40), Issue, At, At)] },
            [Item($"stopped/{Project}", "stopped", "Project stopped: trailnotes", "trailnotes · Something landed on main that Dev flow did not put there")]),
        ],
        ["OwnItems/budget_reached"] =
        [
            (Waiting.Empty with { OwnItems = [new BudgetReachedItem(Project, "trailnotes", "Adamniels", 2_100_000, 2_000_000, At.AddHours(15), "Europe/Stockholm")] },
            [Item($"budget/{Project}", "stopped", "Daily budget reached: trailnotes", "trailnotes · It starts nothing new until midnight, or until you raise its budget")]),
        ],
        ["Cards"] =
        [
            (Waiting.Empty with { Cards = [Waiting.Card(canMerge: true, "The project waits for you on every pull request")] },
            [Item($"card/{Project}/7", "ready", "Ready to merge: Export a hike as a GPX file", "trailnotes · The project waits for you on every pull request")]),
            (Waiting.Empty with { Cards = [Waiting.Card(canMerge: false)] },
            [Item($"card/{Project}/7", "ready", "Pull request waits: Export a hike as a GPX file", "trailnotes")]),
        ],
        ["StoppedCards"] =
        [
            (Waiting.Stopped(Waiting.StoppedCard()),
            [Item($"card/{Project}/7", "stopped", "Card stopped: Export a hike as a GPX file", "trailnotes · It reached the most turns a run may take")]),
            (Waiting.Stopped(Waiting.StoppedCard(byOwner: true)), []),
        ],
        ["StoppedFeatures"] = [(Waiting.Empty with { StoppedFeatures = [Waiting.StoppedFeature("reviewing")] }, [])],
        ["RefusedCards"] =
        [
            (Waiting.Empty with { RefusedCards = [new RefusedCard(Project, "trailnotes", "Adamniels", 7, "Export a hike as a GPX file", Issue, ["It says nothing of the format.", "No test is named."], At)] },
            [Item($"refused/{Project}/7", "answer", "Too thin to build: Export a hike as a GPX file", "trailnotes · It says nothing of the format. No test is named.")]),
        ],
        ["FailingProjects"] =
        [
            (Waiting.Empty with { FailingProjects = [new FailingProject(Project, "trailnotes", "Adamniels", "Dev flow cannot run trailnotes's cards: the clone failed", "the clone failed", 6, At, At.AddHours(1))] },
            [Item($"failing/{Project}", "stopped", "Cannot run its cards: trailnotes", "trailnotes · the clone failed")]),
        ],
        ["Decisions"] =
        [
            (Waiting.Empty with { Decisions = [new DecisionItem(Decision, Project, "trailnotes", "Adamniels", 7, "Export a hike as a GPX file", Issue, 70, Pull, 90, Issue, "Should a route keep its pauses?", "Keep them", "Drop them", "They are part of the hike", null, At)] },
            [Item($"decision/{Decision}", "decision", "Decision to look at: Should a route keep its pauses?", "trailnotes · #7 Export a hike as a GPX file")]),
        ],
        ["Features"] =
        [
            (Waiting.Empty with { Features = [Feature("ready", null)] },
            [Item($"feature/{Project}/3", "ready", "Feature ready to merge: Routes", "trailnotes")]),
            (Waiting.Empty with { Features = [Feature("waiting_for_owner", "CI failed twice on its head")] },
            [Item($"feature/{Project}/3", "ready", "Feature waits for you: Routes", "trailnotes · CI failed twice on its head")]),
        ],
        ["QuestionCards"] =
        [
            (Waiting.Empty with { QuestionCards = [new QuestionCard(Guid.CreateVersion7(), Project, "trailnotes", "Adamniels", 7, "Export a hike as a GPX file", Issue, null, Run, [new ReadingQuestion("Which format?", "GPX 1.1", "It is the one apps read"), new ReadingQuestion("Pauses?", "Keep", "Part of it")], At)] },
            [Item($"questions/{Project}/7", "answer", "Questions before starting: Export a hike as a GPX file", "trailnotes · 2 questions before it starts")]),
        ],
        ["SetupProjects"] =
        [
            (Waiting.Empty with { SetupProjects = [new SetupProject(Project, "trailnotes", "Adamniels", "registered", "3", 2, At)] },
            [Item($"setup-check/{Project}", "stopped", "Setup check failed: trailnotes", "trailnotes · The check of its setup ended with exit code 2")]),
        ],
        ["SetupRuns"] =
        [
            (Waiting.Empty with { SetupRuns = [SetupRun("stopped", "It could not build the image")] },
            [Item($"setup-run/{Project}", "stopped", "Setup stopped: trailnotes", "trailnotes · It could not build the image")]),
            (Waiting.Empty with { SetupRuns = [SetupRun("waiting_for_owner", null)] },
            [Item($"setup-run/{Project}", "ready", "Setup waits for you: trailnotes", "trailnotes")]),
        ],
        ["FeatureDecisions"] =
        [
            (Waiting.Empty with { FeatureDecisions = [new FeatureDecisionItem(Project, "trailnotes", "Adamniels", 3, "Routes", 7, "Export a hike as a GPX file", Run, 1, null, "GPX 1.1", null, null, null, true, At)] },
            [Item($"decision/{Project}/7/{Run}/1", "decision", "Decision to answer: GPX 1.1", "trailnotes · Routes")]),
        ],
        ["Steps"] =
        [
            (Waiting.Empty with { Steps = [new StepItem(Project, "trailnotes", "Adamniels", 11, "Try the export on the phone", Issue, 3)] },
            [Item($"step/{Project}/11", "step", "Your step: Try the export on the phone", "trailnotes")]),
        ],
        ["Later"] = [(Waiting.Empty with { Later = [new LaterStep(Project, "trailnotes", "Adamniels", 12, "Release it", Issue, 3, "Can start when the feature is merged")] }, [])],
        ["NeedsRelink"] =
        [
            (Waiting.Empty with { NeedsRelink = true },
            [new WaitingItem("relink", "answer", "Renew your GitHub link", "Your GitHub link has expired. You can read, but not merge or comment.", "/devflow/projects")]),
        ],
    };

    /// <summary>Every kind the list holds, read from its shape: each of its lists of items but the
    /// projects' freshness, each own item by its <c>kind</c>, and the link to renew.</summary>
    public static IEnumerable<string> InTheList()
    {
        foreach (var property in typeof(WaitingList).GetProperties())
        {
            if (property.Name == nameof(WaitingList.Projects) || !property.PropertyType.IsGenericType
                || property.PropertyType.GetGenericTypeDefinition() != typeof(IReadOnlyList<>))
            {
                continue;
            }

            if (property.Name == nameof(WaitingList.OwnItems))
            {
                foreach (var own in typeof(OwnItem).GetCustomAttributes<JsonDerivedTypeAttribute>())
                {
                    yield return $"OwnItems/{own.TypeDiscriminator}";
                }

                continue;
            }

            yield return property.Name;
        }

        yield return nameof(WaitingList.NeedsRelink);
    }
}

public sealed partial class TellingTests
{
    public static TheoryData<string> EveryKind => [.. Kinds.InTheList()];

    [Theory]
    [MemberData(nameof(EveryKind))]
    public void Every_kind_has_its_group_its_text_and_its_address(string kind)
    {
        Assert.True(Kinds.Cases.TryGetValue(kind, out var cases), $"{kind} is a kind in the list with no case here: give it its group, its text and its address in WaitingItems, and a case here");
        foreach (var (list, told) in cases)
        {
            Assert.Equal(told, WaitingItems.Of(list));
            // Every path is the platform's own, as the service requires.
            Assert.All(told, item => Assert.Matches("^/devflow(\\?item=[a-z-]+(/[0-9a-f-]+)+|/projects)$", item.Path));
            Assert.All(told, item => Assert.Contains(item.Group, Groups.All.Select(group => group.Key)));
        }
    }

    [Fact]
    public void A_long_text_is_cut_at_a_word_to_the_contracts_lengths()
    {
        var title = string.Join(' ', Enumerable.Repeat("Export", 30));
        var reason = "Line one\r\n\tline two " + string.Join(' ', Enumerable.Repeat("🥾walk", 80));
        var item = Assert.Single(WaitingItems.Of(Waiting.Stopped(Waiting.StoppedCard(title: title) with { Reason = reason })));

        Assert.True(item.Title.EnumerateRunes().Count() <= 120);
        Assert.EndsWith("Export…", item.Title, StringComparison.Ordinal);
        Assert.StartsWith("Card stopped: Export Export", item.Title, StringComparison.Ordinal);
        Assert.True(item.Body.EnumerateRunes().Count() <= 300);
        Assert.StartsWith("trailnotes · Line one line two 🥾walk", item.Body, StringComparison.Ordinal);
        Assert.EndsWith("🥾walk…", item.Body, StringComparison.Ordinal);

        // A word longer than half the limit is cut within it.
        Assert.Equal(new string('a', 9) + "…", WaitingItems.Cut(new string('a', 30), 10));
        Assert.Equal("short", WaitingItems.Cut("  short ", 10));
    }
}