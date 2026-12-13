using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;

using static DevFlow.Tests.FakeWorlds;

// The tests' own Repository, the repository's files, would hide the code host's record.

namespace DevFlow.Tests;

/// <summary>
/// A world or a switch staged through the fake's addresses that is malformed is refused, naming the
/// field. See <see cref="FakeEndpointsTests"/> and "The code host" in devflow/README.md.
/// </summary>
public sealed class FakeWorldValidationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;


    public static TheoryData<string, string> Malformed() => new()
    {
        { "installations[0].repositories[0].name", Changed(world => Repo(world).Remove("name")) },
        { "installations[0].repositories[0].pull_requests[0].state", Changed(world => Repo(world)["pull_requests"]![0]!["state"] = "approved") },
        { "installations[0].repositories[0].pull_requests[0].number", Changed(world => Repo(world)["pull_requests"]![0]!["number"] = "304") },
        { "installations[0].repositories[0].pull_requests[0].title", Changed(world => Repo(world)["pull_requests"]![0]!["title"] = null) },
        { "installations[0].repositories[0].commits[0].sha", Changed(world => Repo(world)["commits"]![0]!["sha"] = "3f2c") },
        { "installations[0].repositories[0].commits[0].statuses[0].description", Changed(world => Repo(world)["commits"]![0]!["statuses"]![0]!.AsObject().Remove("description")) },
        { "installations[0].repositories[0].files[0].content", Changed(world => Repo(world)["files"]![0]!["content"] = "not base64!") },
        { "installations[0].account", Changed(world => world["installations"]![0]!.AsObject().Remove("account")) },
        { "installations", """{"installations": null}""" },
        { "installations", "{}" },
        { "installations[1].id", Changed(world => world["installations"]!.AsArray().Add(world["installations"]![0]!.DeepClone())) },
        { "installations[0].repositories[0].pull_requests[1].number", Changed(world => Repo(world)["pull_requests"]!.AsArray().Add(Repo(world)["pull_requests"]![0]!.DeepClone())) },
        { "installations[0].repositories[0].files[1]", Changed(world => Repo(world)["files"]!.AsArray().Add(Repo(world)["files"]![0]!.DeepClone())) },
        { "installations[0].repositories[0].issues", Changed(world => Repo(world).Remove("issues")) },
        { "installations[0].repositories[0].issues[0].edits[0].kind", Changed(world => Repo(world)["issues"]![0]!["edits"]![0]!["kind"] = "label") },
        { "installations[0].repositories[0].issues[0].label_events[0].change", Changed(world => Repo(world)["issues"]![0]!["label_events"]![0]!["change"] = "renamed") },
        { "installations[0].repositories[0].issues[0].label_events[0].actor", Changed(world => Repo(world)["issues"]![0]!["label_events"]![0]!["actor"] = null) },
        { "installations[0].repositories[0].issues[1].number", Changed(world => Repo(world)["issues"]![1]!["number"] = 338) },
        { "installations[0].repositories[0].issues[1].number", Changed(world =>
        {
            // 304 is the pull request's; nothing else blocks on 339 by then.
            Repo(world)["issues"]![0]!["blocked_by"] = new JsonArray();
            Repo(world)["issues"]![1]!["number"] = 304;
        }) },
        { "installations[0].repositories[0].issues[0].blocked_by[0]", Changed(world => Repo(world)["issues"]![0]!["blocked_by"]![0] = 400) },
        { "installations[0].repositories[0].issues[0].sub_issues[0].number", Changed(world => Repo(world)["issues"]![0]!["sub_issues"] = new JsonArray(new JsonObject { ["number"] = 400, ["repository"] = null })) },
        { "installations[0].repositories[0].issues[0].sub_issues[0].number", Changed(world => Repo(world)["issues"]![0]!["sub_issues"] = new JsonArray(new JsonObject { ["number"] = 338, ["repository"] = null })) },
        { "installations[0].repositories[0].issues[0].sub_issues[1].repository", Changed(world => Repo(world)["issues"]![0]!["sub_issues"] = new JsonArray(
            new JsonObject { ["number"] = 339, ["repository"] = null }, new JsonObject { ["number"] = 339, ["repository"] = 9999 })) },
        { "installations[0].repositories[0].issues[0].sub_issues[0].repository", Changed(world => Repo(world)["issues"]![0]!["sub_issues"] = new JsonArray(new JsonObject { ["number"] = 339 })) },
        { "the body", "{\"installations\": [" },
        { "the body", "" },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public async Task AMalformedWorldIsRefusedNamingTheField(string field, string body)
    {
        await using var devflow = await Harness.Start();
        await devflow.SendJson("PUT", WorldPath, Contract.Token, FakeEndpointsTests.StagedWorld);

        var refused = await devflow.SendJson("PUT", WorldPath, Contract.Token, body);

        Assert.Equal(StatusCodes.Status400BadRequest, refused.Response.StatusCode);
        Assert.StartsWith("application/problem+json", refused.Response.ContentType, StringComparison.Ordinal);
        var problem = (await Json(refused))!;
        Assert.Equal("The world is malformed", (string?)problem["title"]);
        Assert.StartsWith($"{field}: ", (string?)problem["detail"], StringComparison.Ordinal);
        // Nothing of .NET's own names reaches the caller.
        Assert.DoesNotContain("DevFlow.", (string?)problem["detail"], StringComparison.Ordinal);

        // The world before it is kept.
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(FakeEndpointsTests.StagedWorld), await Json(await devflow.Get(WorldPath, Contract.Token))));
    }

    [Theory]
    [InlineData("{}", "unavailable")]
    [InlineData("""{"unavailable": "yes"}""", "unavailable")]
    [InlineData("""{"unavailable": true, "for": 5}""", "for")]
    public async Task AMalformedSwitchIsRefusedNamingTheField(string body, string field)
    {
        await using var devflow = await Harness.Start();

        var refused = await devflow.SendJson("POST", UnavailablePath, Contract.Token, body);

        Assert.Equal(StatusCodes.Status400BadRequest, refused.Response.StatusCode);
        Assert.StartsWith($"{field}: ", (string?)(await Json(refused))!["detail"], StringComparison.Ordinal);
    }
}