using DevFlow.Briefs;
using DevFlow.Jobs;

using Microsoft.AspNetCore.Http;

using Built = DevFlow.Tests.PullRequests.Built;
using Fixed = DevFlow.Tests.Fixing.Fixed;
using SetupRun = DevFlow.Tests.Setup.SetupRunTests;
using Stop = DevFlow.Tests.Stops.Stop;

namespace DevFlow.Tests.Jobs;

/// <summary>
/// What the earlier try of a card or a setup was, read when its next run is handed out: the newest
/// finished run of the kinds that push their work, when it failed in the card on the branch handed
/// out, with its kind, how it ended, its reason, where its work starts and the head it pushed. See
/// "The brief" in devflow/README.md.
/// </summary>
public sealed class EarlierTryTests
{
    private static Task<BriefEarlierTry?> OfCard(Jobs jobs, string branch) =>
        jobs.Routes.Door.InUserTransaction(Jobs.User, transaction => EarlierTries.OfCard(transaction, jobs.Project, 4, branch, Jobs.Ct), Jobs.Ct);

    private static Task<BriefEarlierTry?> OfSetup(Jobs jobs) =>
        jobs.Routes.Door.InUserTransaction(Jobs.User, transaction => EarlierTries.OfSetup(transaction, jobs.Project, 1, "devflow/setup", Jobs.Ct), Jobs.Ct);

    [Fact]
    public async Task ACardsBuildOrFixThatFailedInItIsItsEarlierTry()
    {
        await using var jobs = await Jobs.Start([Jobs.Card(4)]);

        // A first run has none.
        Assert.Null(await OfCard(jobs, "devflow/4-the-card"));

        // A build whose check failed: from the card's base, as the agent's copy names it, to what it
        // pushed, with its check's last lines and no lines that show what failed, which this worker did
        // not send; on any other branch, none.
        var failed = await Stop.Run(jobs, Built.Prepared(Jobs.GoodReport(), checkExit: 1));
        var branch = (string)failed!["branch"]!;
        var head = (string)failed["head_commit"]!;
        Assert.Equal(new BriefEarlierTry(BriefEarlierTry.Build, "check_failed", "The check failed with exit code 1", "origin/main", head, "Tests: 12 passed", null), await OfCard(jobs, branch));
        Assert.False((await OfCard(jobs, branch))!.LeftNothing);
        Assert.Null(await OfCard(jobs, branch + "-2"));

        // The build that succeeds after it ends it; a review is not a run that pushes, so the fix
        // after it is told of none either. A minute on, so the build that follows is the newest, as
        // it always is for a worker.
        Fixed.Later(jobs);
        await Fixed.BuiltAndReviewed(jobs);
        Assert.Null(await OfCard(jobs, branch));

        // A fix that failed in the card, having pushed nothing new: from the commit it was handed, to
        // that same commit, so it left nothing.
        var fix = await Fixed.Fix(jobs, Stop.InCard(), leaveNoCommit: true);
        var (from, _) = await Fixed.FixRun(jobs, (Guid)fix["job_id"]!);
        var tried = await OfCard(jobs, branch);
        Assert.Equal(new BriefEarlierTry(BriefEarlierTry.Fix, "failed_in_card", "The fix failed: it reached the most turns, 200 turns", from!, from), tried);
        Assert.True(tried!.LeftNothing);
    }

    [Fact]
    public async Task NoneAfterAFailureOutsideOrAStop()
    {
        // A failure outside the card.
        await using (var jobs = await Jobs.Start([Jobs.Card(4)]))
        {
            var outside = await Stop.Run(jobs, Stop.Outside());
            Assert.Null(await OfCard(jobs, (string)outside!["branch"]!));
        }

        // A report that stopped, the agent's own stop.
        await using (var jobs = await Jobs.Start([Jobs.Card(4)]))
        {
            var stopped = await Stop.Run(jobs, Built.Prepared(Jobs.GoodReport("stopped", "The card contradicts itself")));
            Assert.Equal("stopped", (await Stop.Card(jobs, 4)).State);
            Assert.Null(await OfCard(jobs, (string)stopped!["branch"]!));
        }
    }

    [Fact]
    public async Task ASetupsRunThatFailedInItIsItsEarlierTry()
    {
        await using var jobs = await SetupRun.Unset();
        var job = await SetupRun.Next(jobs);
        Assert.Null(await OfSetup(jobs));

        // A first run that failed in it, pushed: from the default branch, as the agent's copy names it.
        var head = await SetupRun.Push(jobs);
        var failed = Jobs.Failure(SetupRun.SetupWorker, "devflow/setup", inCard: true, "The run failed: it reached the most turns, 200 turns");
        failed["head_commit"] = head;
        Assert.Equal(StatusCodes.Status204NoContent, (await SetupRun.Send(jobs, job, failed)).Response.StatusCode);
        Assert.Equal(
            new BriefEarlierTry(BriefEarlierTry.Setup, "failed_in_card", "The setup failed: The run failed: it reached the most turns, 200 turns", "origin/main", head),
            await OfSetup(jobs));
    }

    [Fact]
    public async Task ASetupWhoseCheckFailedIsToldWhatItPrinted()
    {
        // What it pushed is not valid, judged as a check that failed: its check's lines are Dev
        // flow's words, in which nothing is recognised as a failure.
        await using var jobs = await SetupRun.Unset();
        var job = await SetupRun.Next(jobs);
        SetupRun.Stage(jobs, (".devflow/Dockerfile", "devflow/setup", "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nCOPY . /app\n"), (".devflow/project.json", "devflow/setup", Jobs.ProjectFile()));
        var head = await SetupRun.Push(jobs);
        Assert.Equal(StatusCodes.Status204NoContent, (await SetupRun.Send(jobs, job, SetupRun.Result(head))).Response.StatusCode);

        var tried = await OfSetup(jobs);
        Assert.Equal("check_failed", tried!.Result);
        Assert.Contains("a recipe cannot copy files into the image", tried.CheckOutput, StringComparison.Ordinal);
        Assert.Equal("", tried.CheckFailures);
    }
}