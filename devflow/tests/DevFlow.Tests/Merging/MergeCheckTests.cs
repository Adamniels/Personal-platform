using System.Reflection;

using DevFlow.CodeHost;
using DevFlow.Merging;
using DevFlow.Tests.Features;
using DevFlow.Tests.GitHub;
using DevFlow.Tests.PullRequests;

namespace DevFlow.Tests.Merging;

/// <summary>
/// The merge check: a card whose pull request was approved is merged by Dev flow as the app when
/// every condition holds, read fresh, and otherwise waits for the owner with the reason; anything it
/// cannot read is no merge, tried again on the next minute. Against real Postgres and the fake code
/// host. The conditions one by one are in <see cref="MergeConditionTests"/>, CI and what cannot be
/// read in <see cref="MergeCheckCiTests"/>, and the paths that always wait in
/// <see cref="MergeCheckPathTests"/>, so the four run side by side. See "The merge check" in
/// devflow/README.md and devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class MergeCheckTests
{
    [Fact]
    public async Task EverythingHoldsAndItMerges()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var built = await Merged.Approved(jobs);
        var commit = (string)built["head_commit"]!;
        var number = await Merged.PullNumber(jobs);

        // The approve ran the check, and everything held: one merge by the app, with a key for
        // merging alone, a merge commit naming the approved commit.
        var merge = Assert.Single(Merged.AppMerges(jobs));
        Assert.Equal(number, merge.Number);
        Assert.Equal(commit, merge.Commit);
        Assert.Equal("merge", merge.Method);
        Assert.Equal("merge", merge.Purpose);
        Assert.Equal(PullRequestState.Merged, Merged.Pull(jobs, number).State);

        // Its merge commit is recorded, so the watch finds it fine, and the card is done.
        var made = Assert.Single(await Merged.MergesMade(jobs));
        Assert.Equal(number, made.Number);
        Assert.Matches("^[0-9a-f]{40}$", made.Commit);
        var card = await Built.Card(jobs, Merged.Card);
        Assert.Equal("done", card.State);
        Assert.Null(card.Reason);

        // Its page tells the merge: the merge commit, the commit approved and where it went.
        var (status, story) = await Built.Get(jobs, $"/devflow/api/projects/{jobs.Project}/cards/{Merged.Card}");
        Assert.Equal(200, status);
        Assert.Equal("done", (string)story!["state"]!);
        Assert.Equal(made.Commit, (string)story["merge"]!["commit"]!);
        Assert.Equal(commit, (string)story["merge"]!["approved"]!);
        Assert.Equal("main", (string)story["merge"]!["base"]!);

        // Checking again merges nothing more.
        await Merged.Check(jobs);
        Assert.Single(Merged.AppMerges(jobs));
    }

    /// <summary>Two cards built from the same main and approved in the same minute each hold main's
    /// tip as the check read it; once the first merges, the second no longer holds main's, and is
    /// not merged past it, though the watch has not read the first's merge yet.</summary>
    [Fact]
    public async Task ACardIsNotMergedPastOneMergedBeforeItInTheSameMinute()
    {
        await using var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(1), Jobs.Jobs.Card(2)]);

        // The owner pushes to main, so its watch names a tip the cards are built from.
        await jobs.Fake.Push(Jobs.Jobs.User, Jobs.FeatureJobs.Repo, "main", "Main moves on", Jobs.Jobs.Owner, Jobs.Jobs.Ct);
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);

        // Each built and approved while CI has not reported, so neither merges yet; a review is
        // handed out before the next build.
        var first = (string)(await Built.Run(jobs, Built.Prepared(Built.Report())))["head_commit"]!;
        await Built.Review(jobs, Built.Verdict("approve"));
        var second = (string)(await Built.Run(jobs, Built.Prepared(Built.Report())))["head_commit"]!;
        await Built.Review(jobs, Built.Verdict("approve"));
        Assert.Empty(Merged.AppMerges(jobs));
        Assert.Equal(MergeCheck.CiNotYet, (await Built.Card(jobs, 2)).Reason);

        // CI goes green on both, and one minute's check reads them both before merging either.
        Merged.Ci(jobs, first, Merged.GreenRuns, Merged.GreenStatuses);
        Merged.Ci(jobs, second, Merged.GreenRuns, Merged.GreenStatuses);
        await Merged.Check(jobs);

        var merged = Assert.Single(Merged.AppMerges(jobs));
        Assert.Equal(first, merged.Commit);
        var card = await Built.Card(jobs, 2);
        Assert.Equal(("waiting_for_owner", MergeCheck.BaseMoved), (card.State, card.Reason));

        // Once the watch has read main with the first card's merge, the second is behind it: main is
        // brought into its branch, and it waits for a worker to check it again.
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        Assert.Single(Merged.AppMerges(jobs));
        Assert.Single(Ending.BringIns(jobs));
        Assert.Equal(MergeCheck.Rechecking("main"), (await Built.Card(jobs, 2)).Reason);
        Assert.Equal("waiting_for_owner", (await Built.Card(jobs, 2)).State);
    }

    /// <summary>A head can have two reviews when a fix answered the first without a commit: the
    /// newest, by when it was recorded, is the one that counts.</summary>
    [Fact]
    public async Task TheNewestReviewOfTheHeadDecides()
    {
        // Changes, then a fix that argued, then an approve of the same head: it merges.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            var built = await Built.Run(jobs, Built.Prepared(Built.Report()));
            var head = (string)built["head_commit"]!;
            Merged.Ci(jobs, head, Merged.GreenRuns, Merged.GreenStatuses);
            await Built.Review(jobs, Built.Verdict("changes"));
            await Fixing.Fixed.Fix(jobs, Built.Prepared(Fixing.Fixed.Report(("B1", "Not changed: it is read on every change already."))), leaveNoCommit: true);
            await Built.Review(jobs, Built.Verdict("approve"));

            var merge = Assert.Single(Merged.AppMerges(jobs));
            Assert.Equal(head, merge.Commit);
            Assert.Equal("done", (await Built.Card(jobs, Merged.Card)).State);
        }

        // Approve, then changes of the same head, which no route makes alone: it waits.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            var built = await Merged.Approved(jobs, green: false);
            await Merged.Sql(jobs, """
                CREATE TEMP TABLE later_review AS SELECT * FROM runs WHERE project_id = @project AND kind = 'review';
                UPDATE later_review SET id = gen_random_uuid(), started_at = started_at + interval '1 minute', finished_at = finished_at + interval '1 minute';
                INSERT INTO runs SELECT * FROM later_review;
                INSERT INTO reviews (run_id, project_id, user_id, card_number, reviewed_commit, verdict, summary, findings, for_owner, pull_request_number, reviewed_at)
                SELECT l.id, v.project_id, v.user_id, v.card_number, v.reviewed_commit, 'changes', v.summary, v.findings, v.for_owner, v.pull_request_number,
                       v.reviewed_at + interval '1 minute'
                FROM reviews v CROSS JOIN later_review l WHERE v.project_id = @project;
                """);
            Merged.Ci(jobs, (string)built["head_commit"]!, Merged.GreenRuns, Merged.GreenStatuses);
            await Merged.Check(jobs);

            Assert.Equal(("waiting_for_owner", MergeCheck.ChangesAsked), await Merged.State(jobs));
            Assert.Empty(Merged.AppMerges(jobs));
        }
    }

    [Fact]
    public async Task AHeadThatMovedIsNotMerged()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var built = await Merged.Approved(jobs, green: false);
        var commit = (string)built["head_commit"]!;
        var number = await Merged.PullNumber(jobs);
        Merged.Ci(jobs, commit, Merged.GreenRuns, Merged.GreenStatuses);

        // Someone pushes to the pull request between the check's read and the merge.
        var pushed = new string('b', 40);
        jobs.Routes.Host.BeforeMergeAsApp = () =>
        {
            Merged.Change(jobs, repository => repository with
            {
                PullRequests = [.. repository.PullRequests.Select(pull => pull.Number == number ? pull with { HeadCommit = pushed } : pull)],
            });
            return Task.CompletedTask;
        };
        await Merged.Check(jobs);

        // GitHub refused it for the moved head: nothing merged, nothing recorded, and the card is
        // read again on the next minute.
        Assert.Equal(PullRequestState.Open, Merged.Pull(jobs, number).State);
        Assert.Empty(Merged.AppMerges(jobs));
        Assert.Empty(await Merged.MergesMade(jobs));
        Assert.Equal(("waiting_for_owner", MergeCheck.HeadMoved), await Merged.State(jobs));

        // Read again, its head is a commit the worker never checked, so it is the owner's.
        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", MergeCheck.NotChecked), await Merged.State(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    [Fact]
    public void NoLanguageModelDecides()
    {
        var assembly = typeof(MergeCheck).Assembly;
        // Everything the decision and its caller run, through their helpers, lambdas and async
        // state machines, within Dev flow's code.
        var starts = new MethodBase[]
        {
            typeof(MergeCheck).GetMethod(nameof(MergeCheck.Decide))!,
            typeof(MergeChecker).GetMethod(nameof(MergeChecker.CheckPending))!,
        };
        var reached = IlScan.Reachable(assembly, starts);

        // The walk reaches the merge itself, so it is not passing by seeing nothing.
        Assert.Contains(reached, method => IlScan.Outermost(method.DeclaringType!) == typeof(AppMerges));
        Assert.Contains(reached, method => IlScan.Outermost(method.DeclaringType!) == typeof(MergeCheck));

        // An agent, its brief, its report, a worker or a job: none is named on the way.
        var agents = assembly.GetTypes().Concat(typeof(Protocol.Report).Assembly.GetTypes())
            .Where(type => type.Namespace is { } name && Forbidden.Any(forbidden => name == forbidden || name.StartsWith(forbidden + ".", StringComparison.Ordinal)))
            .Where(type => !TextOnly.Contains(IlScan.Outermost(type)))
            .ToHashSet();
        Assert.Contains(typeof(Briefs.Brief), agents);
        Assert.Contains(typeof(Protocol.Report), agents);
        Assert.Contains(typeof(DevFlow.Jobs.Dispatcher), agents);
        Assert.Empty(reached.Where(method => IlScan.References(method, agents)).Select(method => $"{method.DeclaringType}.{method.Name}"));
    }

    /// <summary>The text functions the worker shares, which read no report and no agent's words:
    /// reading why CI failed for good scrubs a log of the project's values and keeps the lines that
    /// show what failed with them, and decides nothing. See "Why CI failed is read" under "The merge
    /// check" in devflow/docs/devflow-architecture.md.</summary>
    private static readonly HashSet<Type> TextOnly = [typeof(Protocol.CheckFailures), typeof(Protocol.ValueScrub), typeof(Protocol.JobValue)];

    /// <summary>Where an agent, its brief, its report, a worker and a job live.</summary>
    private static readonly string[] Forbidden = ["DevFlow.Briefs", "DevFlow.Protocol", "DevFlow.Jobs", "DevFlow.Workers", "DevFlow.ClaudeLogin", "DevFlow.Recipes"];
}