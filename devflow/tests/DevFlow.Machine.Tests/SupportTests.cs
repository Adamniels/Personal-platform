using static DevFlow.Machine.Tests.Support;

namespace DevFlow.Machine.Tests;

/// <summary>
/// What the tests share holds up while the program runs beside the test: what it writes can be read
/// as it writes, the fakes record calls made at once whole, and a fake can be run as soon as it is
/// made, whatever other tests start meanwhile.
/// </summary>
public sealed class SupportTests
{
    [Fact]
    public async Task WhatIsWrittenCanBeReadMeanwhile()
    {
        const int Lines = 20_000;
        var writer = Writer(out var text);

        var writing = Task.Run(() =>
        {
            for (var line = 0; line < Lines; line++)
            {
                writer.WriteLine($"line {line} of the program's log");
            }
        }, Ct);
        while (!writing.IsCompleted)
        {
            var read = text.ToString();
            Assert.True(read.Length == 0 || read.EndsWith('\n'), "a line was read half written");
        }

        await writing;
        Assert.Equal(Lines, text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task CallsMadeAtOnceAreRecordedWhole()
    {
        using var docker = new FakeDocker();
        docker.HasImage("devflow-fodr:1");

        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => docker.Cli.ImageExists("devflow-fodr:1", Ct), Ct)));

        Assert.Equal(50, docker.Calls.Count);
        Assert.All(docker.Calls, call => Assert.Equal(["image", "inspect", "--format", "{{.Id}}", "devflow-fodr:1"], call));
    }

    [Fact]
    public async Task AFakeRunsAsSoonAsItIsMade()
    {
        // Linux refuses to run a file some process holds open for writing, "Text file busy", and a
        // process another test starts holds for a moment every file this one has open.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (var made = 0; made < 8; made++)
            {
                using var docker = new FakeDocker();
                Assert.Equal(DockerState.Running, (await docker.Cli.Info(Ct)).Docker);
            }
        }, Ct)));
    }
}