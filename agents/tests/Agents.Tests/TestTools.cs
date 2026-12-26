using System.ComponentModel;

using Agents.Calls;
using Agents.Tools;

using ModelContextProtocol.Server;

using PlatformAuth;

namespace Agents.Tests;

/// <summary>One tool per level, each answering its own level, for the tests of the filtering.</summary>
[McpServerToolType]
public sealed class LevelTools
{
    [McpServerTool(Name = "test_read"), ToolLevel(Level.Read), Description("A test tool at read.")]
    public static string Read() => "read";

    [McpServerTool(Name = "test_change"), ToolLevel(Level.Change), Description("A test tool at change.")]
    public static string Change() => "change";

    [McpServerTool(Name = "test_everything"), ToolLevel(Level.Everything), Description("A test tool at everything.")]
    public static string Everything() => "everything";
}

/// <summary>A tool that reads Review's health, for the test of a service that is down.</summary>
[McpServerToolType]
public sealed class ReviewHealthTool
{
    [McpServerTool(Name = "test_review_health"), ToolLevel(Level.Read), Description("Review's health.")]
    public static async Task<string> ReviewHealth(PlatformServices services, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        using var response = await services.Get(PlatformService.Review, "/review/api/health", cancellationToken);
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}