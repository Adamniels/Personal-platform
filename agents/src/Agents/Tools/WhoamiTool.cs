using System.ComponentModel;
using System.Globalization;

using Agents.Keys;
using Agents.Settings;

using ModelContextProtocol.Server;

using PlatformAuth;

namespace Agents.Tools;

/// <summary><c>whoami</c>: who the key acts for, and at which level, from its token alone.</summary>
[McpServerToolType]
public sealed class WhoamiTool
{
    [McpServerTool(Name = "whoami", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [ToolLevel(Level.Read)]
    [Description("Who this agent key acts for on the owner's platform: the account, the key's level (read, change or everything) and what that level allows, and the key's id. Answered from the key's token, without calling any service.")]
    public static string Whoami(AgentCaller caller, AgentsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(settings);
        var claims = caller.Current.Claims;
        var level = claims.Level!.Value;
        var allows = level switch
        {
            Level.Read => "it may read, and change nothing",
            Level.Change => "it may read, and make the changes Claude Code's normal rules allow, but nothing that asks the owner every time",
            _ => "it may use every tool, those that ask the owner every time included",
        };
        return string.Create(
            CultureInfo.InvariantCulture,
            $"""
            This key acts for the account {claims.AccountId}, at level {level.Name()}: {allows}.
            Its key id is {claims.AgentKeyId}.
            The owner makes and takes away agent keys at {Answers.Link(settings.PublicOrigin, "/settings/agents")}.
            """);
    }
}