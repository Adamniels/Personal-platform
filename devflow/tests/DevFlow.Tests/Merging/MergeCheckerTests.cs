using DevFlow.CodeHost;

namespace DevFlow.Tests.Merging;

/// <summary>
/// What <see cref="DevFlow.Merging.MergeChecker"/> reads of the code host for the merge check,
/// against real Postgres and the fake code host. <see cref="MergeCheckTests"/> holds what it decides.
/// See "The merge check" in devflow/README.md.
/// </summary>
public sealed class MergeCheckerTests
{
    /// <summary>The pull request's files are read for every card checked, whatever the preset,
    /// since a change under .github/ waits on all of them; on <c>never</c> they were not read
    /// before.</summary>
    [Theory]
    [MemberData(nameof(Merged.Presets), MemberType = typeof(Merged))]
    public async Task ReadsTheFilesOnEveryPreset(string preset)
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Merged.ApprovedChanging(jobs, preset, new ChangedFile("src/lib.rs", null));
        var number = await Merged.PullNumber(jobs);

        Assert.Contains(jobs.Routes.Host.Calls, call => call.Operation == "PullRequestFiles" && call.Argument == $"{number}");
    }
}