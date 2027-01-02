using System.Text.Json.Nodes;

using DevFlow.Telling;

namespace DevFlow.Tests.Telling;

/// <summary>
/// Dev flow's groups. The notification service keeps one list of them for every account, and the
/// demo and the browser tests say them from demo/data/notifications.json, so that file must say
/// what Dev flow says as it starts, or the two would take turns changing them.
/// </summary>
public sealed class GroupsTests
{
    [Fact]
    public void The_demo_says_the_groups_Dev_flow_says()
    {
        var demo = JsonNode.Parse(File.ReadAllText(Repository.Path("demo", "data", "notifications.json")))!["source"]!;

        Assert.Equal(Groups.SourceName, (string)demo["name"]!);
        Assert.Equal(
            Groups.All,
            [.. demo["groups"]!.AsArray().Select(group => new TellingGroup(
                (string)group!["key"]!, (string)group["name"]!, (string)group["description"]!, (bool)group["on_by_default"]!))]);
    }

    [Fact]
    public void Every_group_is_on_but_the_decisions()
    {
        Assert.Equal(["stopped", "ready", "answer", "step", "decision"], Groups.All.Select(group => group.Key));
        Assert.Equal(["decision"], Groups.All.Where(group => !group.OnByDefault).Select(group => group.Key));
    }
}