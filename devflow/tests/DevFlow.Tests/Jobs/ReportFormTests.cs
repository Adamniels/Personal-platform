using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Jobs;
using DevFlow.Protocol;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.Jobs.Handing;

namespace DevFlow.Tests.Jobs;

/// <summary>
/// A job's report checked against its form: one that breaks it is refused, its fault named, and
/// the good report taken. Against the fake and a real Postgres. See <see cref="ResultTests"/>
/// and "Jobs" in devflow/README.md.
/// </summary>
public sealed class ReportFormTests
{
    /// <summary>A report that breaks its form, by name, so each case says which.</summary>
    public static TheoryData<string> Broken => ["missing", "unknown", "mistyped", "null", "outcome", "stopped without why", "nested", "not an object"];

    private static JsonNode? Break(string how)
    {
        var report = Jobs.GoodReport();
        switch (how)
        {
            case "missing":
                report.Remove("handover");
                break;
            case "unknown":
                report["files_changed"] = new JsonArray("a.ts");
                break;
            case "mistyped":
                report["tasks"] = "all of them";
                break;
            case "null":
                report["summary"] = null;
                break;
            case "outcome":
                report["outcome"] = "finished";
                break;
            case "stopped without why":
                report["outcome"] = "stopped";
                break;
            case "nested":
                report["decisions"]![0]!.AsObject().Remove("for_owner");
                break;
            case "not an object":
                return JsonValue.Create("done");
        }

        return report;
    }

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task AReportIsCheckedAgainstItsSchema(string how)
    {
        var (jobs, id, branch) = await Handed();
        await using var _ = jobs;

        var response = await jobs.Post(WorkerApi.ResultPath(id), Jobs.Result(Jobs.FirstWorker, branch, Break(how)));

        // The result is taken; the report is a failure in the card, with why, which, a first one,
        // runs the card again, see "Stops".
        Assert.Equal(StatusCodes.Status204NoContent, response.Response.StatusCode);
        var card = await jobs.Card(1);
        Assert.Equal("queued", card.State);
        var run = Assert.Single(await jobs.Runs());
        Assert.Equal("report_invalid", run.Result);
        Assert.StartsWith("The report did not match its form: ", run.Reason, StringComparison.Ordinal);
        Assert.Equal(RunStore.Again(run.Reason!), card.Reason);
        Assert.NotNull(run.FinishedAt);
        // The report is kept as it came, for the owner to read.
        Assert.True(JsonNode.DeepEquals(Break(how), JsonNode.Parse(run.Report!)));
    }

    [Fact]
    public async Task AReportsFaultIsNamed()
    {
        var (jobs, id, branch) = await Handed();
        await using var _ = jobs;
        var report = Jobs.GoodReport();
        report.Remove("handover");

        await jobs.Post(WorkerApi.ResultPath(id), Jobs.Result(Jobs.FirstWorker, branch, report));

        Assert.Contains("handover", (await jobs.Card(1)).Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void TheReportTypeTakesTheGoodReport()
    {
        using var document = JsonDocument.Parse(Jobs.GoodReport().ToJsonString());
        Assert.True(Report.TryRead(document.RootElement, out var report, out var error), error);
        Assert.Equal(ReportOutcome.Done, report.Outcome);
        Assert.Equal("The empty state is in list.tsx; its copy is in en.json.", report.Handover);
        Assert.True(Assert.Single(report.Pages).Looked);
    }
}