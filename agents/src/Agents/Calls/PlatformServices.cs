using System.Net.Http.Headers;

using Agents.Keys;
using Agents.Settings;

using Microsoft.Extensions.DependencyInjection.Extensions;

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
/// the MCP service and its other tools keep working. <paramref name="then"/> says what follows,
/// that the tool could not run unless a change it sent may still have happened.
/// </summary>
public sealed class ServiceDownException(PlatformService service, string what, string then = ServiceDownException.CouldNotRun)
    : McpException($"{PlatformServices.NameOf(service)} {what}, {then}")
{
    /// <summary>What follows when the service never had the call or refused it by failing.</summary>
    public const string CouldNotRun = "so this tool could not run. The other tools still work; try this one again later.";

    /// <summary>What follows when a change was sent and its answer never came: the service may
    /// have done it, so it is read before anything is tried, or approved, again.</summary>
    public const string MayHaveHappened = "so what this tool asked of it may still have happened. Read it again with the read tools before trying it again, and tell the owner it is not known yet whether it happened.";

    public PlatformService Service { get; } = service;
}

/// <summary>
/// How long a service has to answer a tool's call before the tool says it did not. A read is
/// quick, so it is given <see cref="Read"/>. A change is given the longer <see cref="Change"/>,
/// since Dev flow's changes wait on GitHub by design: a refresh waits up to its own 10 seconds for
/// the read, and a merge for GitHub's merge and the read after it.
/// </summary>
public sealed record ServiceWaits(TimeSpan Read, TimeSpan Change)
{
    public static readonly ServiceWaits Default = new(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(2));
}

/// <summary>
/// Calls to Review, the brain and Dev flow on the agent's behalf: at each service's own address,
/// never the proxy's, with the request's agent token in <c>Authorization</c> and no
/// <c>Origin</c>, which the services' origin check lets through for an agent token in the header.
/// The services decide what the token's level may do. See "Calling the services" in
/// agents/README.md.
/// </summary>
public sealed class PlatformServices(IHttpClientFactory clients, AgentCaller caller, ServiceWaits waits)
{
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
    /// A GET has <see cref="ServiceWaits.Read"/> to answer, any other method
    /// <see cref="ServiceWaits.Change"/>.
    /// </summary>
    /// <exception cref="ServiceDownException">The service did not answer in time, or answered 5xx.</exception>
    public async Task<HttpResponseMessage> Send(PlatformService service, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using (request)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", caller.Current.Token);
            var reads = request.Method == HttpMethod.Get;
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            wait.CancelAfter(reads ? waits.Read : waits.Change);
            HttpResponseMessage response;
            try
            {
                response = await clients.CreateClient(ClientName(service)).SendAsync(request, wait.Token);
            }
            catch (HttpRequestException)
            {
                throw new ServiceDownException(service, "did not answer");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // A change that was sent and not answered may still be done: Dev flow's merge
                // goes on with GitHub, for one, so the tool never says that it failed.
                throw new ServiceDownException(service, "did not answer in time", reads ? ServiceDownException.CouldNotRun : ServiceDownException.MayHaveHappened);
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
        services.TryAddSingleton(ServiceWaits.Default);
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
                    // Each call's own wait, by its method, see PlatformServices.Send.
                    client.Timeout = System.Threading.Timeout.InfiniteTimeSpan;
                })
                // The agent token is in each request's Authorization header; no header value is
                // ever logged.
                .RedactLoggedHeaders(_ => true);
        }

        return services;
    }
}