
using DevFlow.CodeHost;
using DevFlow.Tests.PullRequests;

using static DevFlow.Tests.Merging.Landing;

namespace DevFlow.Tests.Merging;

/// <summary>
/// A card of a feature landing in the feature's branch: the merge check, the same function as for a
/// card on its own with the feature's branch as its base, merges an approved card there as the app
/// with <c>never</c>, or leaves it to the owner with <c>always</c>; once it is done, whoever merged
/// it, the app comments on its issue and closes it; a decision it marked for the owner opens no
/// attention issue; and the feature's next card starts from the branch with it in. Against real
/// Postgres and the fake code host. See "The merge check" in devflow/README.md and "A card of a
/// feature" under "The merge check" in devflow/docs/devflow-architecture.md.
/// The merge check's conditions for such a card are in <see cref="FeatureMergeCheckTests"/>, and
/// its issue told and closed in <see cref="LandedCardTests"/>, so the three run side by side.
/// </summary>
public sealed class FeatureLandingTests
{
    [Fact]
    public async Task AnApprovedCardMergesIntoTheFeaturesBranch()
    {
        await using var jobs = await Feature();
        var built = await Approved(jobs);
        var head = (string)built["head_commit"]!;
        var number = (await Built.Card(jobs, First)).PullRequestNumber!.Value;

        // One merge by the app, with a key for merging alone, a merge commit naming the approved
        // commit, of the pull request into the feature's branch.
        var merge = Assert.Single(Merged.AppMerges(jobs));
        Assert.Equal(number, merge.Number);
        Assert.Equal(head, merge.Commit);
        Assert.Equal("merge", merge.Method);
        Assert.Equal("merge", merge.Purpose);
        var pull = Merged.Pull(jobs, number);
        Assert.Equal(PullRequestState.Merged, pull.State);
        Assert.Equal(Branch, pull.BaseBranch);

        // Its merge commit recorded with the feature's branch, in the step that made the card done.
        var made = Assert.Single(await MergesMade(jobs));
        Assert.Equal((Branch, number), (made.Branch, made.Number));
        Assert.Matches("^[0-9a-f]{40}$", made.Commit);
        var card = await Built.Card(jobs, First);
        Assert.Equal("done", card.State);
        Assert.Null(card.Reason);

        // The watch finds the merge on the feature's branch fine: nothing stops the project.
        await jobs.Routes.Read(jobs.Project, User);
        Assert.Empty(await Landing.Stops(jobs));
    }

    [Fact]
    public async Task ACardOnItsOwnIsLeftToItsPullRequest()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Merged.Approved(jobs);
        Assert.Equal("done", (await Built.Card(jobs, Merged.Card)).State);

        await Tell(jobs);

        // Its pull request into the default branch closes it, by its closing keyword.
        Assert.DoesNotContain(jobs.Fake.Writes(User), write => write.Kind is "comment" or "issue_closed" && write.Number == Merged.Card);
    }

    [Fact]
    public async Task TheNextCardStartsFromTheMergedBranch()
    {
        await using var jobs = await Feature();
        var built = await Approved(jobs);
        var made = Assert.Single(await MergesMade(jobs));

        // The feature's branch is at the merge commit, whose parents are where the branch was and
        // the approved commit.
        var git = await GitDir(jobs);
        Assert.Equal(made.Commit, await Git(git, "rev-parse", $"refs/heads/{Branch}"));
        var parents = (await Git(git, "rev-list", "--parents", "-n", "1", made.Commit)).Split(' ');
        Assert.Equal(3, parents.Length);
        Assert.Equal((string)built["head_commit"]!, parents[2]);

        // The next card is handed out on the feature's branch, and its build starts from the merge.
        var next = await Built.Run(jobs, Built.Prepared(Built.Report()));
        Assert.Equal(Second, (int)next["card"]!);
        Assert.Equal(Branch, Assert.Single(await jobs.Runs(), run => run.CardNumber == Second).Base);
        Assert.Equal($"{(string)next["head_commit"]!} {made.Commit}", await Git(git, "rev-list", "--parents", "-n", "1", (string)next["head_commit"]!));
    }
}