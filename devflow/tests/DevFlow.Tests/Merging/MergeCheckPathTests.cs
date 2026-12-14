using DevFlow.CodeHost;
using DevFlow.Merging;
using DevFlow.Tests.PullRequests;

namespace DevFlow.Tests.Merging;

/// <summary>
/// The merge check and the paths a card changes: one under .github/, under .devflow/ or under a
/// check path of the default branch's project.json always waits for the owner, whatever the
/// setting, and files not read are tried again. Against real Postgres and the fake code host. See
/// <see cref="MergeCheckTests"/> and "The merge check" in devflow/README.md.
/// </summary>
public sealed class MergeCheckPathTests
{
    /// <summary>A change under .github/ is the owner's whatever the setting, the first such file
    /// named, before the setting's own rows decide, and it is not tried again.</summary>
    [Theory]
    [MemberData(nameof(Merged.Presets), MemberType = typeof(Merged))]
    public async Task AChangeUnderDotGithubWaitsOnEveryPreset(string preset)
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Merged.ApprovedChanging(
            jobs,
            preset,
            new ChangedFile("src/lib.rs", null),
            new ChangedFile(".github/actions/build/action.yml", null),
            new ChangedFile(".github/dependabot.yml", null));

        Assert.Equal(
            ("waiting_for_owner", "It changes .github/actions/build/action.yml, which is under .github/: a change there always waits for you"),
            await Merged.State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    /// <summary>A file moved out of .github/ changes it too, and the old path is named.</summary>
    [Fact]
    public async Task ARenameOutOfDotGithubWaits()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Merged.ApprovedChanging(jobs, "never", new ChangedFile("docs/dependabot.yml", ".github/dependabot.yml"));

        Assert.Equal(("waiting_for_owner", MergeCheck.UnderDotGithub(".github/dependabot.yml")), await Merged.State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    /// <summary>Only a path whose first folder is .github counts, whatever its case: one that only
    /// starts with the name, or holds a .github folder further down, merges as before.</summary>
    [Theory]
    [InlineData(".githubrc", false)]
    [InlineData("src/.github/x", false)]
    [InlineData(".github-ci/build.yml", false)]
    [InlineData(".GitHub/CODEOWNERS", true)]
    [InlineData(".GITHUB/workflows/ci.yml", true)]
    public async Task APathOnlyStartingWithDotGithubDoesNotWait(string path, bool waits)
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Merged.ApprovedChanging(jobs, "never", new ChangedFile(path, null));

        if (waits)
        {
            Assert.Equal(("waiting_for_owner", MergeCheck.UnderDotGithub(path)), await Merged.State(jobs));
            Assert.Empty(Merged.AppMerges(jobs));
        }
        else
        {
            Assert.Equal("done", (await Merged.State(jobs)).State);
            Assert.Single(Merged.AppMerges(jobs));
        }
    }

    /// <summary>A change under .devflow/, which says how the project is checked, is the owner's
    /// whatever the setting, as one under .github/ is, the first such file named and not tried
    /// again.</summary>
    [Theory]
    [MemberData(nameof(Merged.Presets), MemberType = typeof(Merged))]
    public async Task AChangeUnderDotDevflowWaitsOnEveryPreset(string preset)
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Merged.ApprovedChanging(
            jobs,
            preset,
            new ChangedFile("src/lib.rs", null),
            new ChangedFile(".devflow/check.sh", null),
            new ChangedFile(".devflow/project.json", null));

        Assert.Equal(
            ("waiting_for_owner", "It changes .devflow/check.sh, which decides how the project is checked: a change there always waits for you"),
            await Merged.State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    /// <summary>A path the default branch's project.json lists in check_paths is held as .devflow/
    /// is, on never too, with the same sentence naming the file.</summary>
    [Fact]
    public async Task AChangeUnderACheckPathWaits()
    {
        await using var jobs = await Jobs.Jobs.Start(projectFile: Jobs.Jobs.ProjectFile(checkPaths: ["scripts/devflow/"]));
        await Merged.ApprovedChanging(jobs, "never", new ChangedFile("src/lib.rs", null), new ChangedFile("scripts/devflow/check.sh", null));

        Assert.Equal(
            ("waiting_for_owner", "It changes scripts/devflow/check.sh, which decides how the project is checked: a change there always waits for you"),
            await Merged.State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    /// <summary>A file moved out of a check path changes it too, and the old path is named.</summary>
    [Fact]
    public async Task ARenameOutOfACheckPathWaits()
    {
        await using var jobs = await Jobs.Jobs.Start(projectFile: Jobs.Jobs.ProjectFile(checkPaths: ["scripts/devflow/"]));
        await Merged.ApprovedChanging(jobs, "never", new ChangedFile("scripts/old/check.sh", "scripts/devflow/check.sh"));

        Assert.Equal(("waiting_for_owner", MergeCheck.ChangesTheCheck("scripts/devflow/check.sh")), await Merged.State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    /// <summary>The paths are read from the default branch's project.json, never the card's: a card
    /// whose own project.json drops an entry is still held to it, and the change to project.json
    /// waits by the .devflow/ rule as well, which decides first.</summary>
    [Fact]
    public async Task ACardCannotShortenCheckPathsForItself()
    {
        await using var jobs = await Jobs.Jobs.Start(projectFile: Jobs.Jobs.ProjectFile(checkPaths: ["scripts/devflow/"]));
        await Merged.Preset(jobs, "never");
        var built = await Built.Run(jobs, Built.Prepared(Built.Report()));
        Merged.Ci(jobs, (string)built["head_commit"]!, Merged.GreenRuns, Merged.GreenStatuses);
        var number = await Merged.PullNumber(jobs);
        var branch = Merged.Pull(jobs, number).HeadBranch;

        // The card's branch has the entry taken out of its own project.json; only the script
        // changes in what is staged first.
        Merged.Change(jobs, repository => repository with
        {
            Files = [.. repository.Files, new FakeFile(".devflow/project.json", branch, System.Text.Encoding.UTF8.GetBytes(Jobs.Jobs.ProjectFile(checkPaths: [])))],
        });
        Merged.Files(jobs, number, [new ChangedFile("scripts/devflow/check.sh", null)]);
        await Built.Review(jobs, Built.Verdict("approve"));

        Assert.Equal(("waiting_for_owner", MergeCheck.ChangesTheCheck("scripts/devflow/check.sh")), await Merged.State(jobs));
        Assert.Empty(Merged.AppMerges(jobs));

        // With the change to project.json in the pull request, as it is, the .devflow/ rule names it.
        await Merged.Sql(jobs, "UPDATE cards SET merge_check_due = true WHERE project_id = @project");
        Merged.Files(jobs, number, [new ChangedFile("scripts/devflow/check.sh", null), new ChangedFile(".devflow/project.json", null)]);
        await Merged.Check(jobs);

        Assert.Equal(("waiting_for_owner", MergeCheck.ChangesTheCheck(".devflow/project.json")), await Merged.State(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    /// <summary>The files are needed on every preset now, so files not read wait and are tried
    /// again, and files at GitHub's limit, which may not be all, are the owner's.</summary>
    [Theory]
    [MemberData(nameof(Merged.Presets), MemberType = typeof(Merged))]
    public async Task UnreadFilesWaitAndAreTriedAgainOnEveryPreset(string preset)
    {
        await using var jobs = await Jobs.Jobs.Start();
        jobs.Routes.Host.Unavailable["PullRequestFiles"] = true;
        await Merged.ApprovedChanging(jobs, preset, new ChangedFile("src/lib.rs", null));

        Assert.Equal(("waiting_for_owner", "Dev flow could not read the files of its pull request; it tries again each minute"), await Merged.State(jobs));
        Assert.True(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));

        // The next minute they are read, and are at GitHub's limit.
        jobs.Routes.Host.Unavailable.Clear();
        var limit = Enumerable.Range(0, ICodeHost.MostPullRequestFiles).Select(index => new ChangedFile(FormattableString.Invariant($"web/{index}.ts"), null)).ToList();
        Merged.Files(jobs, await Merged.PullNumber(jobs), limit);
        await Merged.Check(jobs);

        Assert.Equal(("waiting_for_owner", "Too many files to check the paths"), await Merged.State(jobs));
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }
}