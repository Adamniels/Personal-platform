using PlatformAuth;

namespace Agents.Tools;

/// <summary>
/// The level a tool needs, exactly one per tool: <c>read</c>, <c>change</c> or <c>everything</c>,
/// one per column of the owner's table in the feature "Access for Claude and other agents". A key
/// sees and calls only the tools its level includes. The services check the level again on every
/// call, so this filtering is what a model sees, and the services are what the platform
/// guarantees. See "Tools and their levels" in agents/README.md.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ToolLevelAttribute(Level level) : Attribute
{
    public Level Level { get; } = level;
}