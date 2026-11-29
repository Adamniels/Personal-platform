namespace DevFlow.Machine.Tests;

/// <summary>Where the program keeps its state, on each OS, as "Installed as the user" in the
/// feature settles it.</summary>
public sealed class StateFolderTests
{
    private static Func<string, string?> Environment(params (string Name, string Value)[] variables) =>
        name => variables.FirstOrDefault(pair => pair.Name == name).Value;

    [Fact]
    public void OnMacOsItIsApplicationSupport() =>
        Assert.Equal("/Users/adam/Library/Application Support/devflow-machine",
            StateFolder.For("macos", Environment(("HOME", "/Users/adam"), ("XDG_DATA_HOME", "/elsewhere")), out _));

    [Fact]
    public void OnLinuxItIsTheXdgDataHome()
    {
        Assert.Equal("/home/adam/.local/share/devflow-machine", StateFolder.For("linux", Environment(("HOME", "/home/adam")), out _));
        Assert.Equal("/data/devflow-machine", StateFolder.For("linux", Environment(("HOME", "/home/adam"), ("XDG_DATA_HOME", "/data")), out _));
        // A relative XDG_DATA_HOME is invalid, and ignored.
        Assert.Equal("/home/adam/.local/share/devflow-machine", StateFolder.For("linux", Environment(("HOME", "/home/adam"), ("XDG_DATA_HOME", "data")), out _));
    }

    [Fact]
    public void NoHomeIsSaid()
    {
        Assert.Null(StateFolder.For("linux", Environment(), out var problem));
        Assert.Contains("HOME", problem, StringComparison.Ordinal);
    }
}