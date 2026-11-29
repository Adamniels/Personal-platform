namespace DevFlow.Machine;

/// <summary>
/// The address a worker calls Dev flow at, from the program's own: a loopback host, such as
/// <c>127.0.0.1</c>, <c>localhost</c> or <c>::1</c>, is the machine itself, which a container reaches
/// as <c>host.docker.internal</c>, on the same scheme and port; every worker is started with
/// <c>--add-host host.docker.internal:host-gateway</c>, so that holds on Linux as on Docker
/// Desktop. Any other address is given as it is. It replaces <c>DEVFLOW_WORKER_URL</c>. See "The
/// machine program" in devflow/README.md.
/// </summary>
internal static class WorkerUrl
{
    public const string DockerHost = "host.docker.internal";

    /// <summary>The worker's address for <paramref name="devFlow"/>, an origin with no
    /// path.</summary>
    public static string For(Uri devFlow)
    {
        ArgumentNullException.ThrowIfNull(devFlow);
        var address = devFlow.IsLoopback ? new UriBuilder(devFlow) { Host = DockerHost }.Uri : devFlow;
        return address.GetLeftPart(UriPartial.Authority);
    }
}