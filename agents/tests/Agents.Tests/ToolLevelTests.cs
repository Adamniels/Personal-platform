using System.Text.Json;
using System.Text.Json.Nodes;

using Agents.Tools;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using PlatformAuth;

namespace Agents.Tests;

/// <summary>
/// Each tool declares one level; a key sees only the tools its level allows, in <c>tools/list</c>
/// and on a call; and only an <c>everything</c> tool carries the mark that makes Claude Code ask.
/// </summary>
public sealed class ToolLevelTests
{
    private const string Mark = "anthropic/requiresUserInteraction";

    [Theory]
    [InlineData(Level.Read, new[] { "test_read" })]
    [InlineData(Level.Change, new[] { "test_read", "test_change" })]
    [InlineData(Level.Everything, new[] { "test_read", "test_change", "test_everything" })]
    public async Task Tools_list_shows_only_the_tools_the_level_allows(Level level, string[] expected)
    {
        await using var agents = await Harness.Start([typeof(LevelTools)]);
        await using var client = await agents.Connect(agents.Core.NewKey(level));

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expected.Order(StringComparer.Ordinal), tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Only_everything_tools_carry_requires_user_interaction()
    {
        // Every tool the service registers, and the test tools of each level.
        Type[] all = [.. AgentsApp.Tools, typeof(LevelTools), typeof(ReviewHealthTool)];
        await using var agents = await Harness.Start(all);
        var registered = agents.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!;
        Assert.Contains(registered, tool => tool.ProtocolTool.Name == "whoami");
        await using var client = await agents.Connect(agents.Core.NewKey(Level.Everything));
        var listed = (await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        Assert.Equal(registered.Count, listed.Count);

        foreach (var tool in registered)
        {
            var level = ToolLevels.Of(tool);
            var meta = listed[tool.ProtocolTool.Name].ProtocolTool.Meta;
            if (level == Level.Everything)
            {
                Assert.NotNull(meta);
                Assert.True(meta.TryGetPropertyValue(Mark, out var value));
                Assert.Equal(JsonValueKind.True, value!.GetValueKind());
            }
            else
            {
                Assert.False(meta?.ContainsKey(Mark) ?? false, $"{tool.ProtocolTool.Name} carries {Mark}");
            }
        }
    }

    [Theory]
    [InlineData(Level.Read, "test_change")]
    [InlineData(Level.Read, "test_everything")]
    [InlineData(Level.Change, "test_everything")]
    public async Task A_tool_above_the_level_is_refused_on_a_call(Level level, string tool)
    {
        await using var agents = await Harness.Start([typeof(LevelTools)]);
        await using var client = await agents.Connect(agents.Core.NewKey(level));

        var refused = await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync(tool, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains(tool, refused.Message, StringComparison.Ordinal);
        Assert.Contains($"this key is {level.Name()}", refused.Message, StringComparison.Ordinal);

        // A tool at the level runs.
        var allowed = await client.CallToolAsync("test_read", cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(true, allowed.IsError);
        Assert.Equal("read", Assert.IsType<TextContentBlock>(Assert.Single(allowed.Content)).Text);
    }

    [Fact]
    public void A_tool_without_a_level_stops_the_service()
    {
        var refused = Assert.Throws<InvalidOperationException>(() =>
            AgentsApp.Build(Harness.Settings(), [typeof(NoLevelTool)]));

        Assert.Contains("no_level", refused.Message, StringComparison.Ordinal);
    }
}

/// <summary>A tool that names no level, which the service refuses to serve.</summary>
[McpServerToolType]
public sealed class NoLevelTool
{
    [McpServerTool(Name = "no_level")]
    public static string NoLevel() => "none";
}