using DevFlow.Protocol;

namespace DevFlow.Tests.Machines;

/// <summary>A project's name as its workers' containers are named, which <c>sync</c> answers as a
/// slot's <c>project_name</c>. See "Workers" in devflow/README.md.</summary>
public sealed class ContainerNamesTests
{
    [Fact]
    public void AProjectsNameIsMadeSafeForDockerAndTheShell()
    {
        Assert.Equal("fodr", ContainerNames.Project("Fodr"));
        Assert.Equal("personal-platform", ContainerNames.Project("Personal-platform"));
        Assert.Equal("my-repo-x", ContainerNames.Project("My..Repo_x"));
        Assert.Equal("a-b", ContainerNames.Project("-.a__b.-"));
        Assert.Equal("project", ContainerNames.Project("..."));
        Assert.Equal(40, ContainerNames.Project(new string('a', 100)).Length);
    }
}