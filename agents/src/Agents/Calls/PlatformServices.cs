using System.Net.Http.Headers;

using Agents.Keys;
using Agents.Settings;

using ModelContextProtocol;

namespace Agents.Calls;

/// <summary>The services the tools call, each a declared call of the MCP service, see "Declared
/// calls" in High-level/docs/feature-contract.md.</summary>
public enum PlatformService
{
    Review,
    Brain,
    DevFlow,
}

/// <summary>
/// A service a tool called did not answer, timed out, or failed. The tool's answer names it, and
/// the MCP service and its other tools keep working.
/// </summary>
public sealed class ServiceDownException(PlatformService service, string what)
    : McpException($"{PlatformServices.NameOf(service)} {what}, so this tool could not run. The other tools still work; try this one again later.")
{
    public PlatformService Service { get; } = service;
}

/// <summary>
/// Calls to Review, the brain and Dev flow on the agent's behalf: at each service's own address,
/// never the proxy's, with the request's agent token in <c>Authorization</c> and no
/// <c>Origin</c>, which the services' origin check lets through for an agent token in the header.
/// The services decide what the token's level may do. See "Calling the services" in
/// agents/README.md.
/// </summary>
public sealed class PlatformServices(IHttpClientFactory clients, AgentCaller caller)
{
    /// <summary>How long a service has to answer before the tool says it did not.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>The service's name as an answer writes it.</summary>
    public static string NameOf(PlatformService service) => service switch
    {
        PlatformService.Review => "Review",
        PlatformService.Brain => "The brain",
        PlatformService.DevFlow => "Dev flow",
        _ => throw new ArgumentOutOfRangeException(nameof(service)),
    };

    internal static string ClientName(PlatformService service) => $"service-{service}";

    /// <summary>A GET of <paramref name="path"/> on <paramref name="service"/>.</summary>
    public Task<HttpResponseMessage> Get(PlatformService service, string path, CancellationToken cancellationToken) =>
        Send(service, new HttpRequestMessage(HttpMethod.Get, path), cancellationToken);

    /// <summary>
    /// <paramref name="request"/>, its URI a path on the service, sent with the agent token. The
    /// answer is the service's for anything below 500, which the tool reads, a refusal included.
    /// </summary>
    /// <exception cref="ServiceDownException">The service did not answer in time, or answered 5xx.</exception>
    public async Task<HttpResponseMessage> Send(PlatformService service, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using (request)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", caller.Current.Token);
            HttpResponseMessage response;
            try
            {
                response = await clients.CreateClient(ClientName(service)).SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException)
            {
                throw new ServiceDownException(service, "did not answer");
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ServiceDownException(service, "did not answer in time");
            }

            if ((int)response.StatusCode >= 500)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                throw new ServiceDownException(service, $"did not answer: it failed with {status}");
            }

            return response;
        }
    }
}

internal static class PlatformServicesServiceCollectionExtensions
{
    public static IServiceCollection AddPlatformServices(this IServiceCollection services, AgentsSettings settings)
    {
        services.AddSingleton<AgentCaller>();
        services.AddSingleton<PlatformServices>();
        foreach (var (service, url) in new[]
        {
            (PlatformService.Review, settings.ReviewUrl),
            (PlatformService.Brain, settings.BrainUrl),
            (PlatformService.DevFlow, settings.DevFlowUrl),
        })
        {
            services.AddHttpClient(PlatformServices.ClientName(service), client =>
                {
                    client.BaseAddress = url;
                    client.Timeout = PlatformServices.Timeout;
                })
                // The agent token is in each request's Authorization header; no header value is
                // ever logged.
                .RedactLoggedHeaders(_ => true);
        }

        return services;
    }
}