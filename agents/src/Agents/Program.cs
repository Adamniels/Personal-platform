// The MCP service's entry point: it serves, listening where AGENTS_LISTEN_ADDR says. A setting
// that does not parse stops it here, naming the setting. See agents/README.md.
using Agents;
using Agents.Settings;

try
{
    var settings = AgentsSettings.Load(Environment.GetEnvironmentVariable);
    await using var app = AgentsApp.Build(settings, tools: null, builder => builder.WebHost.UseUrls(settings.ListenUrl));
    await app.RunAsync();
    return 0;
}
catch (StartupException refused)
{
    await Console.Error.WriteLineAsync($"agents: {refused.Message}");
    return 1;
}