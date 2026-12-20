using System.Text.Json;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Features;
using DevFlow.Merging;
using DevFlow.PullRequests;
using DevFlow.Tests.Features;
using DevFlow.Tests.Fixing;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Merging;

/// <summary>
/// A card kept current with its base before it merges: one whose review approved its head and
/// whose check passed, but whose head lacks its base's tip, the default branch's or its feature's,
/// has the base brought into its branch by Dev flow as the app, with a merge commit recorded before
/// the lock is let go, as a feature's end brings the default branch in; whatever the setting
/// decides after, and never while a job runs on it. Against real Postgres and the fake code host.
/// See "The merge check" in devflow/README.md and devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class CardCurrentTests
{
    private static CancellationToken Ct => Jobs.Jobs.Ct;

    /// <summary>The project's one card built from main's tip and approved while CI has not
    /// reported, so it waits for CI; then main moved on by the owner and the project read a second
    /// later, so the card is behind main's tip as its watch names it. What the build answered and
    /// main's new tip.</summary>
    internal static async Task<(JsonObject Built, string Tip)> Behind(Jobs.Jobs jobs)
    {
        await Ending.MoveMain(jobs, "Main before the card");
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        var built = await Built.Run(jobs, Built.Prepared(Built.Report()));
        await Built.Review(jobs, Built.Verdict("approve"));
        Assert.Equal(MergeCheck.CiNotYet, (await Built.Card(jobs, Merged.Card)).Reason);
        Assert.Empty(Ending.BringIns(jobs));

        var tip = await Ending.MoveMain(jobs, "Main moves on");
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        Assert.Equal(tip, await Merged.BaseTip(jobs));
        return (built, tip);
    }

    [Fact]
    public async Task ABehindCardHasItsBaseBroughtIn()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var (built, tip) = await Behind(jobs);
        var head = (string)built["head_commit"]!;
        var branch = (string)built["branch"]!;
        var number = await Merged.PullNumber(jobs);

        await Merged.Check(jobs);

        // Main brought into the card's branch by the app, with a merge commit whose second parent is
        // main's tip, and nothing merged into main.
        var write = Assert.Single(Ending.BringIns(jobs));
        Assert.Equal(("main", branch, FakeCodeHost.AppLogin), (write.Head, write.Base, write.By));
        Assert.Equal("merge", write.Purpose);
        Assert.Empty(Merged.AppMerges(jobs));
        Assert.Equal(write.Commit, Merged.Pull(jobs, number).HeadCommit);

        // Recorded as Dev flow's own merge on the card's branch, its first parent the approved head.
        Assert.Equal((branch, write.Commit!, head), Assert.Single(await BroughtIn(jobs)));

        // Its head is now a commit no worker checked, so it waits for a worker to check it again,
        // not due, and the next check neither merges it nor brings anything in.
        Assert.False(await Merged.Due(jobs));
        Assert.Equal(("waiting_for_owner", MergeCheck.Rechecking("main")), Reason(await Built.Card(jobs, Merged.Card)));
        await Merged.Check(jobs);
        Assert.Single(Ending.BringIns(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
        Assert.False(await Ending.Stopped(jobs));
        Assert.NotEqual(tip, head);
    }

    [Fact]
    public async Task ACardOfAFeatureIsBroughtUpToItsFeaturesBranch()
    {
        await using var jobs = await Ending.Feature();
        await FeaturePage.Landed(jobs);

        // The second card built on the feature's branch and approved, CI not reported yet.
        var built = await Built.Run(jobs, Built.Prepared(Built.Report()));
        Assert.Equal(Ending.Second, (int)built["card"]!);
        await Built.Review(jobs, Built.Verdict("approve"));
        Assert.Equal(MergeCheck.CiNotYet, (await Built.Card(jobs, Ending.Second)).Reason);

        // Main moves, which is not the card's base; then the feature's branch moves.
        await Ending.MoveMain(jobs);
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        Assert.Empty(Ending.BringIns(jobs));

        await Reviewing.PushOnFeature(jobs);
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);

        // The feature's branch brought into the card's, not main.
        var write = Assert.Single(Ending.BringIns(jobs));
        Assert.Equal((Ending.Branch, (string)built["branch"]!), (write.Head, write.Base));
        Assert.Equal(((string)built["branch"]!, write.Commit!, (string)built["head_commit"]!), Assert.Single(await BroughtIn(jobs)));
        Assert.False(await Ending.Stopped(jobs));
    }

    [Theory]
    [MemberData(nameof(Merged.Presets), MemberType = typeof(Merged))]
    public async Task ACardWaitingForTheOwnerIsKeptCurrentToo(string preset)
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Merged.Preset(jobs, preset);
        await Ending.MoveMain(jobs, "Main before the card");
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);

        // Built and approved with CI green: on always it waits for the owner, otherwise it would
        // merge, so CI is made to fail, and it waits for the owner too, no longer due.
        var built = await Built.Run(jobs, Built.Prepared(Built.Report()));
        var head = (string)built["head_commit"]!;
        Merged.Ci(jobs, head, preset == "always" ? Merged.GreenRuns : [new("test", CheckStatus.Completed, CheckConclusion.Failure, "github-actions")], Merged.GreenStatuses);
        await Built.Review(jobs, Built.Verdict("approve"));
        Assert.False(await Merged.Due(jobs));
        Assert.Empty(Merged.AppMerges(jobs));

        // Read with nothing new, nothing is brought in.
        await Merged.Check(jobs);
        Assert.Empty(Ending.BringIns(jobs));

        // Main moves: the card is brought up to date all the same, so the owner's merge is never of
        // a stale branch, and only once.
        await Ending.MoveMain(jobs);
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        var write = Assert.Single(Ending.BringIns(jobs));
        Assert.Equal(("main", (string)built["branch"]!), (write.Head, write.Base));
        Assert.Equal(head, Assert.Single(await BroughtIn(jobs)).Parent);
        await Merged.Check(jobs);
        await Merged.Check(jobs);
        Assert.Single(Ending.BringIns(jobs));
        Assert.Empty(Merged.AppMerges(jobs));
    }

    /// <summary>The states a card is worked on in, a job running or due on its branch.</summary>
    public static TheoryData<string> WorkedOn() => ["reviewing", "fixing"];

    [Theory]
    [MemberData(nameof(WorkedOn))]
    public async Task ACardWorkedOnIsNotBroughtIn(string state)
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Behind(jobs);
        await Jobs.FeatureJobs.SetState(jobs, Merged.Card, state);

        await Merged.Check(jobs);
        Assert.Equal(0, Ending.Asked(jobs));

        // Waiting for the owner again with a job under way on its branch: still not.
        await Jobs.FeatureJobs.SetState(jobs, Merged.Card, "waiting_for_owner");
        await Merged.Sql(jobs, "UPDATE cards SET merge_check_due = true WHERE project_id = @project");
        await UnderWay(jobs);
        await Merged.Check(jobs);
        Assert.Equal(0, Ending.Asked(jobs));
        Assert.Empty(Ending.BringIns(jobs));
    }

    /// <summary>A card behind main whose branch conflicts with it, checked, so its conflict is
    /// an agent's to resolve. What the build answered and main's tip.</summary>
    private static async Task<(JsonObject Built, string Tip)> Conflicting(Jobs.Jobs jobs)
    {
        var (built, tip) = await Behind(jobs);
        Merged.Change(jobs, repository => repository with { Conflicts = [(string)built["branch"]!] });
        await Merged.Check(jobs);
        Assert.Equal(1, Ending.Asked(jobs));
        Assert.Empty(Ending.BringIns(jobs));
        Assert.Equal(("waiting_for_owner", MergeCheck.Conflicts("main")), Reason(await Built.Card(jobs, Merged.Card)));
        Assert.False(await Merged.Due(jobs));
        return (built, tip);
    }

    [Fact]
    public async Task ABehindCardThatConflictsGoesToAnAgent()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var (built, tip) = await Conflicting(jobs);
        var head = (string)built["head_commit"]!;
        var branch = (string)built["branch"]!;

        // The merge check does not ask again while it is resolved.
        await Merged.Check(jobs);
        Assert.Equal(1, Ending.Asked(jobs));

        // A conflict job for the card, on its branch with main as its base, from its head and
        // bringing in main's tip, with the card's own brief.
        var ran = await Built.Run(jobs, Built.Prepared(Built.Report()));
        Assert.Equal(("conflict", branch, Merged.Card), ((string)ran["kind"]!, (string)ran["branch"]!, (int)ran["card"]!));
        Assert.Contains("#1 ", (string)ran["brief"]!, StringComparison.Ordinal);
        Assert.Contains("`origin/main`", (string)ran["brief"]!, StringComparison.Ordinal);
        var run = await ConflictRun(jobs);
        Assert.Equal(((int?)Merged.Card, (int?)null, "main", head, tip, "succeeded"), (run.CardNumber, run.FeatureNumber, run.Base, run.FromCommit, run.DefaultCommit, run.Result));
        var merge = (string)ran["head_commit"]!;
        Assert.Equal(merge, run.HeadCommit);

        // Its success sends the card to review, of the merge commit, which the merge check then
        // reads as the head the worker checked.
        Assert.Equal(("reviewing", PullRequestOpener.ToReview), Reason(await Built.Card(jobs, Merged.Card)));
        Merged.Ci(jobs, merge, Merged.GreenRuns, Merged.GreenStatuses);
        var reviewed = await Built.Review(jobs, Built.Verdict("approve"));
        Assert.Equal("review", (string)reviewed["kind"]!);
        Assert.Equal(merge, Assert.Single(Merged.AppMerges(jobs)).Commit);
        Assert.Equal("done", (await Built.Card(jobs, Merged.Card)).State);
    }

    [Fact]
    public async Task AFailureInACardsConflictWaitsForTheOwner()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Conflicting(jobs);

        await Built.Run(jobs, Built.PreparedFailure(inCard: true, "The agent ran out of turns"));
        var card = await Built.Card(jobs, Merged.Card);
        Assert.Equal(("waiting_for_owner", MergeCheck.NotResolved("main", "The run failed: The agent ran out of turns")), Reason(card));
        Assert.False(await Merged.Due(jobs));
        Assert.Equal(StatusCodes.Status204NoContent, (await jobs.Next()).Response.StatusCode);
    }

    [Fact]
    public async Task ACardConflictIsTriedAgainOnlyOnceTheBaseMoves()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var (built, _) = await Conflicting(jobs);
        await Built.Run(jobs, Built.PreparedFailure(inCard: true, "The agent ran out of turns"));

        // Checked again at the same tip: not asked again.
        await Merged.Check(jobs);
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        Assert.Equal(1, Ending.Asked(jobs));

        // Main moves, and the conflict is gone: brought in.
        await Ending.MoveMain(jobs, "Main resolves it");
        Merged.Change(jobs, repository => repository with { Conflicts = [] });
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        Assert.Equal(2, Ending.Asked(jobs));
        var write = Assert.Single(Ending.BringIns(jobs));
        Assert.Equal(("main", (string)built["branch"]!), (write.Head, write.Base));
    }

    [Fact]
    public async Task ABroughtInCardSentBackGetsAFixFromTheMerge()
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        var (built, _) = await Behind(jobs);
        var number = await Merged.PullNumber(jobs);
        await Merged.Check(jobs);
        var merge = Assert.Single(Ending.BringIns(jobs)).Commit!;
        Assert.Equal(merge, Merged.Pull(jobs, number).HeadCommit);
        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", MergeCheck.Rechecking("main")), Reason(await Built.Card(jobs, Merged.Card)));

        // The owner sends it back while it waits: the fix starts from the commit its branch is at,
        // the merge Dev flow made there, not the head the build left, which the worker would refuse.
        Assert.Equal(StatusCodes.Status204NoContent, (await SendBack(jobs, Merged.Card, "Name it EmptyList.")).Response.StatusCode);
        Fixed.Later(jobs);
        var job = await jobs.Job();
        Assert.Equal(("fix", (string)built["branch"]!), ((string)job["kind"]!, (string)job["branch"]!));
        Assert.Equal(merge, (string)job["to_fix"]!["commit"]!);
        Assert.NotEqual((string)built["head_commit"]!, merge);
    }

    [Fact]
    public async Task ACardSentBackWhileItsConflictWaitsIsNotResolvedOnItsReturn()
    {
        await using var jobs = await Jobs.Jobs.Start(signIn: true);
        await Conflicting(jobs);
        Assert.NotNull(await CardColumn(jobs, "resolving_at"));

        // Sent back before a worker took the conflict: the fix runs, not the conflict job, and once
        // it ends the conflict is no agent's any more, so the card's next approval is checked and
        // brought in afresh rather than handed out as a conflict it no longer is.
        Assert.Equal(StatusCodes.Status204NoContent, (await SendBack(jobs, Merged.Card, "Name it EmptyList.")).Response.StatusCode);
        Fixed.Later(jobs);
        var fixedRun = await Built.Run(jobs, Built.Prepared(Fixed.Report()));
        Assert.Equal("fix", (string)fixedRun["kind"]!);
        Assert.Null(await CardColumn(jobs, "resolving_at"));
    }

    [Fact]
    public async Task ARefusedBringInWaitsForTheOwnerUntilTheBaseMoves()
    {
        await using var jobs = await Jobs.Jobs.Start();
        var (built, tip) = await Behind(jobs);
        jobs.Routes.Host.BringInAnswer = new BringInResult.Refused(StatusCodes.Status403Forbidden, "Resource not accessible by integration");

        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", MergeCheck.BringInRefused("main", StatusCodes.Status403Forbidden)), Reason(await Built.Card(jobs, Merged.Card)));
        Assert.False(await Merged.Due(jobs));
        Assert.Equal(tip, await CardColumn(jobs, "bring_in_failed_at"));

        // GitHub would answer now, but the tip it refused at is remembered: not tried again.
        jobs.Routes.Host.BringInAnswer = null;
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        Assert.Empty(Ending.BringIns(jobs));

        // Main moves: brought in.
        await Ending.MoveMain(jobs, "Main moves again");
        jobs.Routes.Time.Advance(TimeSpan.FromSeconds(1));
        await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        await Merged.Check(jobs);
        var write = Assert.Single(Ending.BringIns(jobs));
        Assert.Equal(("main", (string)built["branch"]!), (write.Head, write.Base));
        Assert.Null(await CardColumn(jobs, "bring_in_failed_at"));
    }

    /// <summary>The owner sends the card back from the list, as the page does.</summary>
    private static Task<HttpContext> SendBack(Jobs.Jobs jobs, int card, string comment) =>
        jobs.Routes.App.AndRead(jobs.Routes.App.SendJson("POST", $"/devflow/api/projects/{jobs.Project}/cards/{card}/send-back", Contract.Token, JsonSerializer.Serialize(new { comment })), jobs.Project);

    /// <summary>One of the card's text columns, read past row level security.</summary>
    private static async Task<string?> CardColumn(Jobs.Jobs jobs, string column)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<string?>(new CommandDefinition(
            $"SELECT {column} FROM cards WHERE project_id = @project AND number = @number",
            new { project = jobs.Project, number = Merged.Card },
            cancellationToken: Ct));
    }

    /// <summary>The project's one conflict run, read past row level security.</summary>
    private static async Task<RunRow> ConflictRun(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<RunRow>(new CommandDefinition(
            """
            SELECT card_number AS CardNumber, feature_number AS FeatureNumber, base AS Base, from_commit AS FromCommit,
                   default_commit AS DefaultCommit, result AS Result, head_commit AS HeadCommit
            FROM runs WHERE project_id = @project AND kind = 'conflict'
            """,
            new { project = jobs.Project },
            cancellationToken: Ct));
    }

    private sealed record RunRow(int? CardNumber, int? FeatureNumber, string Base, string FromCommit, string DefaultCommit, string? Result, string? HeadCommit);

    private static (string State, string? Reason) Reason(Built.CardPull card) => (card.State, card.Reason);

    /// <summary>A run of the card under way, as one a worker holds.</summary>
    private static Task UnderWay(Jobs.Jobs jobs) => Merged.Sql(jobs, """
        INSERT INTO runs (id, project_id, user_id, card_number, worker_id, kind, branch, base, head_commit, started_at, run_minutes)
        SELECT gen_random_uuid(), r.project_id, r.user_id, r.card_number, r.worker_id, 'review', r.branch, r.base, r.head_commit, now(), r.run_minutes
        FROM runs r WHERE r.project_id = @project AND r.kind = 'build' LIMIT 1
        """);

    /// <summary>The merge commits Dev flow recorded bringing a base into a card's branch, with no
    /// pull request: the branch, the merge commit and its first parent, oldest first.</summary>
    private static async Task<List<(string Branch, string Commit, string? Parent)>> BroughtIn(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<(string, string, string?)>(new CommandDefinition(
            """
            SELECT m.branch, m.commit, m.parent_commit FROM merges_made m
            WHERE m.project_id = @project AND m.number IS NULL
              AND NOT EXISTS (SELECT 1 FROM features f WHERE f.project_id = m.project_id AND f.branch = m.branch)
            ORDER BY m.merged_at
            """,
            new { project = jobs.Project },
            cancellationToken: Ct))];
    }
}