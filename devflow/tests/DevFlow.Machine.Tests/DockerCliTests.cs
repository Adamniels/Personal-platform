using static DevFlow.Machine.Tests.Support;

namespace DevFlow.Machine.Tests;

/// <summary>
/// The docker seam over the <c>docker</c> command, against the fake <c>docker</c>: what it asks,
/// and how it reads the answers. See "The machine program" in devflow/README.md.
/// </summary>
public sealed class DockerCliTests
{
    private const string Image = "platform-hosted/devflow-worker:2026.11.29";

    [Fact]
    public async Task ContainersAreReadByLabel()
    {
        using var docker = new FakeDocker();
        var worker = Guid.CreateVersion7();
        var setup = Guid.CreateVersion7();
        var emptyRecipe = Guid.CreateVersion7();
        var noImageLabel = Guid.CreateVersion7();
        docker.Containers(
            FakeDocker.Container("fodr-worker-1", "running", "devflow/fodr:3",
                ("devflow.managed", "true"), ("devflow.slot", worker.ToString()), ("devflow.recipe_version", "3"), ("devflow.base_image", Image)),
            // A setup worker's: its recipe label none, empty or missing is no recipe.
            FakeDocker.Container("fodr-setup-1", "exited", Image,
                ("devflow.managed", "true"), ("devflow.slot", setup.ToString()), ("devflow.recipe_version", "none"), ("devflow.base_image", Image)),
            FakeDocker.Container("fodr-setup-2", "running", Image,
                ("devflow.managed", "true"), ("devflow.slot", emptyRecipe.ToString()), ("devflow.recipe_version", ""), ("devflow.base_image", Image)),
            // Without its base image label, the image it runs is its base.
            FakeDocker.Container("old-worker-1", "created", Image,
                ("devflow.managed", "true"), ("devflow.slot", noImageLabel.ToString())),
            // Labelled managed but for no slot, and a slot that is no id: neither is a slot's.
            FakeDocker.Container("stray", "running", Image, ("devflow.managed", "true")),
            FakeDocker.Container("odd", "running", Image, ("devflow.managed", "true"), ("devflow.slot", "fodr")),
            // Not managed, though docker's filter would never list it.
            FakeDocker.Container("postgres", "running", "postgres:18", ("devflow.slot", Guid.CreateVersion7().ToString())));

        var containers = await docker.Cli.Containers(Ct);

        Assert.Equal(["ps", "--all", "--filter", "label=devflow.managed=true", "--format", "{{json .}}"], Assert.Single(docker.Calls));
        Assert.Equal(
            [
                new DockerContainer(worker, "fodr-worker-1", "running", "3", Image),
                new DockerContainer(setup, "fodr-setup-1", "exited", null, Image),
                new DockerContainer(emptyRecipe, "fodr-setup-2", "running", null, Image),
                new DockerContainer(noImageLabel, "old-worker-1", "created", null, Image),
            ],
            containers);
    }

    [Fact]
    public async Task AStartIsReadToTheTenthOfAMicrosecond()
    {
        using var docker = new FakeDocker();
        docker.Started("devflow-fodr-try", "2026-12-27T09:30:00.123456789Z");

        Assert.Equal(new DateTimeOffset(2026, 12, 27, 9, 30, 0, TimeSpan.Zero).AddTicks(1234567), await docker.Cli.StartedAt("devflow-fodr-try", Ct));
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 9, 30, 2, TimeSpan.Zero), DockerCli.Instant("2026-12-27T09:30:02Z"));
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 10, 30, 2, 500, TimeSpan.FromHours(1)), DockerCli.Instant("2026-12-27T10:30:02.5+01:00"));
        Assert.Null(DockerCli.Instant("0001-01-01T00:00:00Z"));
        Assert.Null(DockerCli.Instant("not a time"));
        Assert.Null(await docker.Cli.StartedAt("devflow-fodr-gone", Ct));
    }

    [Fact]
    public async Task NoContainerIsAnEmptyList()
    {
        using var docker = new FakeDocker();
        docker.Containers();

        Assert.Empty(await docker.Cli.Containers(Ct));
    }

    [Fact]
    public async Task DockerFailingToListThrowsWhy()
    {
        using var docker = new FakeDocker();
        docker.NotRunning("Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?");

        var failed = await Assert.ThrowsAsync<DockerFailedException>(() => docker.Cli.Containers(Ct));

        Assert.Equal("Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?", failed.Message);
    }

    [Fact]
    public async Task InfoReadsMemory()
    {
        using var docker = new FakeDocker();
        docker.Running(EightGb);

        Assert.Equal(new DockerState("running", EightGb), await docker.Cli.Info(Ct));
        Assert.Equal(["info", "--format", "{{json .}}"], Assert.Single(docker.Calls));
    }

    [Fact]
    public async Task InfoSaysWhyDockerIsNotRunning()
    {
        using var docker = new FakeDocker();
        docker.NotRunning("Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?");

        Assert.Equal(
            new DockerState("Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?", null),
            await docker.Cli.Info(Ct));

        // A reason too long for Dev flow is cut to its 255 characters.
        docker.NotRunning(new string('x', 300));
        Assert.Equal(new string('x', 255), (await docker.Cli.Info(Ct)).Docker);
    }

    [Fact]
    public async Task NoDockerOnThePathIsSaid()
    {
        using var folder = Folder();
        var cli = new DockerCli(Path.Combine(folder.State, "docker"));

        Assert.Equal(new DockerState("docker was not found on PATH", null), await cli.Info(Ct));
        var failed = await Assert.ThrowsAsync<DockerFailedException>(() => cli.Containers(Ct));
        Assert.Equal("docker was not found on PATH", failed.Message);
    }
}