namespace DevFlow.Machine.Tests;

/// <summary>
/// The address a worker calls Dev flow at, from the program's own: a loopback host is the machine
/// itself, which a container reaches as <c>host.docker.internal</c>, on the same port. See "The
/// machine program" in devflow/README.md.
/// </summary>
public sealed class WorkerUrlTests
{
    [Theory]
    [InlineData("http://127.0.0.1:9080")]
    [InlineData("http://localhost:9080")]
    [InlineData("http://[::1]:9080")]
    public void TheLoopbackBecomesTheDockerHost(string address)
    {
        Assert.Equal("http://host.docker.internal:9080", WorkerUrl.For(new Uri(address)));
    }

    [Theory]
    [InlineData("https://platform.example:8443")]
    [InlineData("http://100.101.102.103:9080")]
    [InlineData("https://mac-mini.tail1234.ts.net")]
    public void AnyOtherAddressIsGivenAsItIs(string address)
    {
        Assert.Equal(address, WorkerUrl.For(new Uri(address)));
    }

    [Fact]
    public void TheSchemeIsKept()
    {
        Assert.Equal("https://host.docker.internal:8443", WorkerUrl.For(new Uri("https://localhost:8443")));
        Assert.Equal("http://host.docker.internal", WorkerUrl.For(new Uri("http://localhost")));
    }
}