using System.Text.Json.Nodes;

using DevFlow.Tests.Features;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

// The tests are named as the card that asked for them names them, #710, rather than in Dev flow's
// own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Tests.Reading;

/// <summary>
/// The one list of what needs the owner, <c>GET /devflow/api/waiting</c>, and the one number every
/// count says: a feature's open decisions, his own steps that can be done now, and what comes later
/// apart and in no count. Against real Postgres and the fake code host. See "What waits" in
/// devflow/README.md.
/// </summary>
public sealed class NeedsYouTests
{
    private static async Task<JsonObject> Get(Jobs.Jobs jobs, string path)
    {
        var (status, body) = await Built.Get(jobs, path);
        Assert.Equal(StatusCodes.Status200OK, status);
        return body!.AsObject();
    }

    private static Task<JsonObject> Waiting(Jobs.Jobs jobs) => Get(jobs, "/devflow/api/waiting");

    [Fact]
    public async Task An_open_decision_of_a_feature_waits_and_leaves_once_answered()
    {
        await using var jobs = await FeaturePage.Feature();
        var before = await Waiting(jobs);
        Assert.Empty(before["feature_decisions"]!.AsArray());

        await FeaturePage.Landed(jobs);

        // Its card landed while the feature is still being built: its decision for me waits, one
        // item, headed by its question, with its feature and card, and counted.
        var list = await Waiting(jobs);
        var item = Assert.Single(list["feature_decisions"]!.AsArray())!;
        Assert.Equal(
            (jobs.Project.ToString(), FeaturePage.Parent, "Dev flow: features", FeaturePage.First, "Read the sub-issues"),
            ((string)item["project_id"]!, (int)item["feature_number"]!, (string)item["feature_title"]!, (int)item["card_number"]!, (string)item["card_title"]!));
        Assert.Equal("Should every list say when it is empty?", (string)item["question"]!);
        Assert.Equal("Show it on every list", (string)item["chosen"]!);
        Assert.Equal(1, (int)item["position"]!);
        Assert.Equal(1, (int)list["count"]!);

        // Answered "Fine as it is" on the feature's page, it leaves the list and every count.
        var answered = await jobs.Routes.App.SendJson("POST", FeaturePage.FinePath(jobs.Project, (Guid)item["run_id"]!, (int)item["position"]!), Contract.Token, "{}");
        Assert.Equal(StatusCodes.Status200OK, answered.Response.StatusCode);
        list = await Waiting(jobs);
        Assert.Empty(list["feature_decisions"]!.AsArray());
        Assert.Equal(0, (int)list["count"]!);
    }
}
