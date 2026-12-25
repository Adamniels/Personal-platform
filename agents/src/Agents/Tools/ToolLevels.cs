using System.Security.Claims;
using System.Text.Json.Nodes;

using Agents.Calls;
using Agents.Keys;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using PlatformAuth;

namespace Agents.Tools;

/// <summary>How the levels are applied: in <c>tools/list</c>, on a call, and in each tool's
/// <c>_meta</c>.</summary>
public static class ToolLevels
{
    /// <summary>
    /// The mark that makes Claude Code ask the person on every call of the tool, in auto and
    /// bypassPermissions too, and deny it when nobody can answer, from Claude Code v2.1.199. It is
    /// on every <c>everything</c> tool and on no other.
    /// </summary>
    public const string RequiresUserInteraction = "anthropic/requiresUserInteraction";

    /// <summary>The level <paramref name="tool"/> declares.</summary>
    /// <exception cref="InvalidOperationException">It declares none.</exception>
    public static Level Of(McpServerTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var levels = tool.Metadata.OfType<ToolLevelAttribute>().ToList();
        return levels.Count == 1
            ? levels[0].Level
            : throw new InvalidOperationException(
                $"The tool {tool.ProtocolTool.Name} declares {levels.Count} levels; each tool declares exactly one, with [ToolLevel].");
    }

    /// <summary>Checks every tool declares a level, and sets the mark on each <c>everything</c> tool
    /// and takes it off every other.</summary>
    internal static void Mark(McpServerOptions options)
    {
        foreach (var tool in options.ToolCollection ?? [])
        {
            var meta = tool.ProtocolTool.Meta;
            if (Of(tool) == Level.Everything)
            {
                meta ??= [];
                meta[RequiresUserInteraction] = true;
                tool.ProtocolTool.Meta = meta;
            }
            else
            {
                meta?.Remove(RequiresUserInteraction);
            }
        }
    }

    /// <summary>The level of the request's key, from the user its authentication made.</summary>
    internal static Level? CallerLevel(ClaimsPrincipal? user) =>
        user?.FindFirst(AgentKeyHandler.LevelClaim)?.Value switch
        {
            "read" => Level.Read,
            "change" => Level.Change,
            "everything" => Level.Everything,
            _ => null,
        };

    /// <summary><c>tools/list</c>, only the tools the key's level includes.</summary>
    internal static McpRequestHandler<ListToolsRequestParams, ListToolsResult> ListFilter(
        McpRequestHandler<ListToolsRequestParams, ListToolsResult> next) => async (context, cancellationToken) =>
    {
        var result = await next(context, cancellationToken);
        var level = CallerLevel(context.User);
        var collection = context.Server.ServerOptions.ToolCollection;
        result.Tools = [.. result.Tools.Where(tool =>
            level is { } caller
            && collection is not null
            && collection.TryGetPrimitive(tool.Name, out var registered)
            && caller.Includes(Of(registered)))];
        return result;
    };

    /// <summary>
    /// <c>tools/call</c>: refused, as an invalid request naming the level the tool needs, for a tool
    /// above the key's level. A service a tool called that did not answer is named in that tool's
    /// answer by <see cref="ServiceDownException"/>, an <see cref="McpException"/>, whose message the
    /// SDK makes the tool's error answer.
    /// </summary>
    internal static McpRequestHandler<CallToolRequestParams, CallToolResult> CallFilter(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) => async (context, cancellationToken) =>
    {
        if (context.MatchedPrimitive is McpServerTool tool)
        {
            var needs = Of(tool);
            var level = CallerLevel(context.User);
            if (level is not { } caller || !caller.Includes(needs))
            {
                throw new McpProtocolException(
                    $"The tool {tool.ProtocolTool.Name} needs a key at level {needs.Name()} or above, and this key is {level?.Name() ?? "none"}.",
                    McpErrorCode.InvalidParams);
            }
        }

        return await next(context, cancellationToken);
    };
}