using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Briefs;
using DevFlow.Decisions;
using DevFlow.Protocol;
using DevFlow.PullRequests;

namespace DevFlow.Tests.PullRequests;

/// <summary>
/// A decision is written as a question the owner can answer without having read the code, as
/// Settled in the card "A decision is written as a question": every decision has a
/// <c>question</c>, one sentence of at most 120 characters ending with a question mark, which the
/// form a run answers with requires, while a report stored before it still reads, its decisions'
/// question null. See "The report" in devflow/README.md.
/// </summary>
public sealed class DecisionQuestionTests
{
    private const string Question = "Should the empty list say so in a plain sentence?";

    [Fact]
    public void A_report_with_a_decision_without_a_question_is_refused()
    {
        // With one, the report reads, the question kept as written.
        var json = Jobs.Jobs.GoodReport();
        Decision(json)["question"] = Question;
        Assert.True(Report.TryRead(JsonSerializer.SerializeToElement(json), out var read, out var error), error);
        Assert.Equal(Question, Assert.Single(read.Decisions).Question);

        // Without one, with a null, or with one that is not a question of one short line, it does not.
        foreach (var (what, question) in new (string, JsonNode?)[]
        {
            ("no question", null),
            ("a null", null),
            ("an empty one", ""),
            ("no question mark", "The empty list says so in a plain sentence."),
            ("only a question mark", "?"),
            ("space first", " Should the list say so?"),
            ("two lines", "Should the list say so?\nShould the board?"),
            ("a line after it", "Should the list say so?\n"),
            ("more than 120 characters", "Should " + new string('a', 112) + " go?"),
        })
        {
            json = Jobs.Jobs.GoodReport();
            if (what == "no question")
            {
                Decision(json).Remove("question");
            }
            else
            {
                Decision(json)["question"] = question?.DeepClone();
            }

            Assert.False(Report.TryRead(JsonSerializer.SerializeToElement(json), out _, out error), what);
            Assert.StartsWith("decisions", error, StringComparison.Ordinal);
        }

        // 120 characters is the most.
        json = Jobs.Jobs.GoodReport();
        Decision(json)["question"] = "Should " + new string('a', 111) + " ?";
        Assert.Equal(120, ((string)Decision(json)["question"]!).Length);
        Assert.True(Report.TryRead(JsonSerializer.SerializeToElement(json), out _, out error), error);

        // A setup's report holds its decisions to the same.
        var setup = Setup.SetupRunTests.Report();
        setup["decisions"] = new JsonArray(new JsonObject { ["chosen"] = "Node 26 from NodeSource", ["alternative"] = "The image's Node", ["why"] = "The project names 26", ["for_owner"] = false });
        Assert.False(SetupReport.TryRead(JsonSerializer.SerializeToElement(setup), out _, out error));
        Assert.StartsWith("decisions", error, StringComparison.Ordinal);

        // The schema the agent answers in asks for it first, as one short line ending with a
        // question mark, and never as null.
        foreach (var schema in new[] { Report.Schema(), SetupReport.Schema() })
        {
            var decision = schema["properties"]!["decisions"]!["items"]!;
            Assert.Equal(["question", "chosen", "alternative", "why", "for_owner"], decision["properties"]!.AsObject().Select(pair => pair.Key));
            Assert.Contains("question", decision["required"]!.AsArray().Select(name => (string)name!));
            var said = decision["properties"]!["question"]!;
            Assert.Equal("string", (string)said["type"]!);
            Assert.Equal(ReportDecision.MostQuestionLength, (int)said["maxLength"]!);
            Assert.Equal(ReportDecision.QuestionPattern, (string)said["pattern"]!);
        }
    }

    [Fact]
    public void A_stored_report_from_before_questions_still_reads()
    {
        var json = Jobs.Jobs.GoodReport();
        json["decisions"] = new JsonArray(
            new JsonObject { ["chosen"] = "A plain sentence", ["alternative"] = "An illustration", ["why"] = "Nothing else on the page is drawn", ["for_owner"] = false },
            new JsonObject { ["chosen"] = "Show it on every list", ["alternative"] = "Only on habits", ["why"] = "The lists look the same", ["for_owner"] = true });
        var before = JsonSerializer.SerializeToElement(json);

        Assert.False(Report.TryRead(before, out _, out _));
        Assert.True(Report.TryReadStored(before, out var stored));
        Assert.Equal(
            [(null, "A plain sentence", "An illustration", "Nothing else on the page is drawn", false), ((string?)null, "Show it on every list", "Only on habits", "The lists look the same", true)],
            stored.Decisions.Select(decision => (decision.Question, decision.Chosen, decision.Alternative, decision.Why, decision.ForOwner)));

        // Nothing else is lost.
        Assert.Equal("Added the empty state to the habits list.", stored.Summary);
        Assert.Equal("Add the empty state", Assert.Single(stored.Tasks).Text);
        Assert.Equal("/habits", Assert.Single(stored.Pages).Path);
        Assert.Equal(["Count the habits in the title"], stored.FollowUps);
        Assert.Equal("The empty state is in list.tsx; its copy is in en.json.", stored.Handover);

        // A stored one with a question keeps it, and one stored without pictures too reads.
        Decision(json)["question"] = Question;
        json.Remove("pictures");
        Assert.True(Report.TryReadStored(JsonSerializer.SerializeToElement(json), out stored));
        Assert.Equal([Question, null], stored.Decisions.Select(decision => decision.Question));

        // A setup's report stored before questions reads the same.
        var setup = Setup.SetupRunTests.Report();
        setup["decisions"] = new JsonArray(new JsonObject { ["chosen"] = "Node 26 from NodeSource", ["alternative"] = "The image's Node", ["why"] = "The project names 26", ["for_owner"] = false });
        Assert.True(SetupReport.TryReadStored(JsonSerializer.SerializeToElement(setup), out var setupStored));
        Assert.Null(Assert.Single(setupStored.Decisions).Question);
        Assert.Equal("Node 26 from NodeSource", setupStored.Decisions[0].Chosen);
    }

    [Fact]
    public void Every_brief_with_decisions_asks_for_a_plain_question()
    {
        var card = new BriefCard(12, "Show the habits empty state", "When there are no habits, say so.");
        var facts = new BriefFacts("npm ci && npm test", "devflow/12-show-the-habits-empty-state", "main", Guid.NewGuid(), "npm run dev", "http://localhost:5173");
        var feature = new BriefFeature(361, "Dev flow: features", "Cards of a feature.", []);
        var fix = new FixInput(null, null, null, ["Name it EmptyList."], 3);
        var conflict = new ConflictFacts("npm test", "devflow/feature-361", "main", ["src/list.tsx"]);
        var briefs = new Dictionary<string, string>
        {
            ["developer"] = Brief.Developer(card, facts),
            ["fixer"] = Brief.Fixer(card, facts, fix),
            ["feature fixer"] = Brief.FeatureFixer(feature, facts, fix),
            ["conflict"] = Brief.Conflict(feature, conflict),
            ["card conflict"] = Brief.CardConflict(card, feature, conflict),
            ["setup"] = Brief.Setup(new SetupFacts("devflow/setup", "main")),
        };

        foreach (var (name, brief) in briefs)
        {
            Assert.Contains("`decisions`", brief, StringComparison.Ordinal);
            foreach (var said in new[]
            {
                "`question`",
                "at most 120 characters",
                "ends with a question mark",
                "\"Should Claude be able to drop a card?\"",
                "no file names, no names from the code and no numbers of issues",
                "someone who has not read the card",
                "those not for the owner too",
                "start with a plain sentence",
            })
            {
                Assert.True(System.Text.RegularExpressions.Regex.Replace(brief, @"\s+", " ").Contains(said, StringComparison.Ordinal), $"the {name} brief does not say {said}");
            }
        }
    }

    /// <summary>Wherever Dev flow writes a decision, the pull request's body and the decision's
    /// issue, its question heads it, and what was chosen heads one without, as before.</summary>
    [Fact]
    public void ADecisionIsHeadedByItsQuestionInWhatDevFlowWrites()
    {
        Assert.Equal(
            "**For you.** **Should the list keep its order?** Chosen: Keep it. Alternative: Sort it. Why: The owner orders it.",
            PullRequestText.Decision(new ReportDecision("Should the list keep its order?", "Keep it", "Sort it", "The owner orders it", true)));
        Assert.Equal(
            "**For you.** Keep it. Alternative: Sort it. Why: The owner orders it.",
            PullRequestText.Decision(new ReportDecision(null, "Keep it", "Sort it", "The owner orders it", true)));

        var asked = new UnopenedDecision(
            Guid.NewGuid(), 4, "https://github.com/o/r/issues/4", 7, "https://github.com/o/r/pull/7", 0,
            "Should the list keep its order?", "Keep it", "Sort it", "The owner orders it", null, "devflow-attention");
        Assert.Equal("Decision in #7: Should the list keep its order?", DecisionText.Title(7, DecisionText.Heading(asked)));
        Assert.Contains("you.\n\n**Should the list keep its order?**\n\n- **Chosen.** Keep it\n", DecisionText.Body(asked), StringComparison.Ordinal);

        var before = asked with { Question = null };
        Assert.Equal("Decision in #7: Keep it", DecisionText.Title(7, DecisionText.Heading(before)));
        Assert.Contains("you.\n\n- **Chosen.** Keep it\n", DecisionText.Body(before), StringComparison.Ordinal);
    }

    private static JsonObject Decision(JsonObject report) => report["decisions"]![0]!.AsObject();
}