using System.Text.Json.Nodes;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Merging;
using DevFlow.Tests.Features;
using DevFlow.Tests.PullRequests;
using DevFlow.Values;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace DevFlow.Tests.Merging;

/// <summary>
/// When CI has failed for good on a card's head or a feature's, Dev flow has read the failed jobs'
/// logs and kept, in <c>ci_failures</c>, the lines that show what failed, once per head, scrubbed of
/// the project's values. Against real Postgres and the fake code host. See "Failed CI is run again
/// once" in devflow/README.md.
/// </summary>
public sealed class CiFailuresTests
{
    private static CancellationToken Ct => Jobs.Jobs.Ct;

    /// <summary>The job whose log shows a test that failed, as GitHub writes a log, each line with
    /// its time stamp.</summary>
    private const string DotnetLog = """
        ﻿2026-12-06T09:14:02.1234567Z ##[group]Run dotnet test
        2026-12-06T09:14:02.2234567Z Build succeeded.
        2026-12-06T09:14:05.0000000Z   Failed DevFlow.Tests.Merging.SomeTests.ATest [12 ms]
        2026-12-06T09:14:05.0000001Z   Error Message:
        2026-12-06T09:14:05.0000002Z    Assert.Equal() Failure: Values differ
        2026-12-06T09:14:06.0000000Z Failed!  - Failed:     1, Passed:   900, Skipped:     0, Total:   901
        2026-12-06T09:14:06.1000000Z ##[error]Process completed with exit code 1.

        """;

    /// <summary>The job that judges the others, whose log holds no known failure.</summary>
    private const string CiOkLog = """
        2026-12-06T09:19:45.0000000Z dotnet: failure
        2026-12-06T09:19:45.1000000Z ##[error]Process completed with exit code 1.

        """;

    /// <summary>The jobs of CI's run <see cref="Rerun.RunId"/> on <paramref name="commit"/>, as
    /// <see cref="Rerun.Fail"/> staged it: <c>ci-ok</c> first, as GitHub may list it, then the job
    /// that failed, or those given.</summary>
    private static void Logs(Jobs.Jobs jobs, string commit, params FakeJob[] staged) =>
        Merged.Change(jobs, repository => repository with
        {
            Commits = [.. repository.Commits.Select(each => each.Id == commit
                ? each with
                {
                    Jobs = staged.Length > 0
                        ? staged
                        : [new FakeJob(11, Rerun.RunId, "ci-ok", CheckConclusion.Failure, CiOkLog), new FakeJob(12, Rerun.RunId, "dotnet (devflow)", CheckConclusion.Failure, DotnetLog)],
                }
                : each)],
        });

    /// <summary>CI failed on <paramref name="commit"/>, on <paramref name="attempt"/>, with its
    /// jobs' logs.</summary>
    private static void Fail(Jobs.Jobs jobs, string commit, int attempt = 1, params FakeJob[] staged)
    {
        Rerun.Fail(jobs, commit, attempt);
        Logs(jobs, commit, staged);
    }

    /// <summary>A head's row, read past row level security.</summary>
    internal sealed class Row
    {
        public string HeadCommit { get; init; } = "";

        public int? CardNumber { get; init; }

        public int? FeatureNumber { get; init; }

        public string State { get; init; } = "";

        public string Jobs { get; init; } = "";

        public JsonArray Kept => JsonNode.Parse(Jobs)!.AsArray();
    }

    private static async Task<List<Row>> Rows(Jobs.Jobs jobs)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        return [.. await admin.QueryAsync<Row>(new CommandDefinition(
            """
            SELECT head_commit AS HeadCommit, card_number AS CardNumber, feature_number AS FeatureNumber, state AS State, jobs::text AS Jobs
            FROM ci_failures WHERE project_id = @project ORDER BY first_tried_at, id
            """,
            new { project = jobs.Project },
            cancellationToken: Ct))];
    }

    private static async Task<(string State, string? Reason)> CardState(Jobs.Jobs jobs)
    {
        var card = await Built.Card(jobs, Merged.Card);
        return (card.State, card.Reason);
    }

    private static async Task<(string State, string? Reason)> FeatureState(Jobs.Jobs jobs)
    {
        var row = await Ending.Row(jobs);
        return (row.State, row.Reason);
    }

    /// <summary>The card built and approved while CI has not reported. Its head.</summary>
    private static async Task<string> Card(Jobs.Jobs jobs) => (string)(await Merged.Approved(jobs, green: false))["head_commit"]!;

    /// <summary>The feature published, its review an approve. Its head.</summary>
    private static async Task<string> Feature(Jobs.Jobs jobs)
    {
        var head = await Reviewing.Published(jobs);
        await Reviewing.Review(jobs, Built.Verdict("approve"));
        return head;
    }

    /// <summary>The kept jobs as they read: each name, whether its lines were recognised, and its
    /// lines.</summary>
    private static List<(string Name, bool Recognised, string Lines)> Kept(Row row) =>
        [.. row.Kept.Select(job => ((string)job!["name"]!, (bool)job["recognised"]!, (string)job["lines"]!))];

    /// <summary>What is kept of the two jobs <see cref="Logs"/> stages: the job with recognised
    /// lines first, those lines without GitHub's time stamps, then ci-ok's last lines.</summary>
    private static void AssertTheTwoJobs(Row row)
    {
        var kept = Kept(row);
        Assert.Equal([("dotnet (devflow)", true), ("ci-ok", false)], kept.Select(job => (job.Name, job.Recognised)));
        Assert.Contains("  Failed DevFlow.Tests.Merging.SomeTests.ATest [12 ms]\n", kept[0].Lines, StringComparison.Ordinal);
        Assert.Contains("   Assert.Equal() Failure: Values differ\n", kept[0].Lines, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-12-06T", kept[0].Lines, StringComparison.Ordinal);
        Assert.Equal("dotnet: failure\n##[error]Process completed with exit code 1.\n", kept[1].Lines);
        var address = (string)row.Kept[0]!["address"]!;
        Assert.StartsWith("https://github.com/", address, StringComparison.Ordinal);
        Assert.EndsWith($"/actions/runs/{Rerun.RunId}/job/12", address, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhatFailedIsKeptForTheHead()
    {
        // A card: its failed CI run again, failing again.
        await using (var jobs = await Jobs.Jobs.Start())
        {
            var head = await Card(jobs);
            Fail(jobs, head);
            await Merged.Check(jobs);
            Assert.Empty(await Rows(jobs));
            Fail(jobs, head, attempt: 2);
            await Merged.Check(jobs);

            // It says what it said, and waits for the owner as before; the head's one row holds each
            // job.
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok, again after Dev flow ran its failed jobs again"), await CardState(jobs));
            Assert.False(await Merged.Due(jobs));
            var row = Assert.Single(await Rows(jobs));
            Assert.Equal((head, (int?)Merged.Card, (int?)null, "read"), (row.HeadCommit, row.CardNumber, row.FeatureNumber, row.State));
            AssertTheTwoJobs(row);
            Assert.Single(jobs.Routes.Host.Calls, call => call.Operation == "FailedJobs");
        }

        // A feature: the same, read again each minute, and read once.
        await using (var jobs = await Ending.Feature())
        {
            var head = await Feature(jobs);
            Fail(jobs, head);
            await Reviewing.Minute(jobs);
            Assert.Empty(await Rows(jobs));
            Fail(jobs, head, attempt: 2);
            await Reviewing.Minute(jobs);
            await Reviewing.Minute(jobs);

            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok, again after Dev flow ran its failed jobs again"), await FeatureState(jobs));
            var row = Assert.Single(await Rows(jobs));
            Assert.Equal((head, (int?)null, (int?)Ending.Parent, "read"), (row.HeadCommit, row.CardNumber, row.FeatureNumber, row.State));
            AssertTheTwoJobs(row);
            Assert.Single(jobs.Routes.Host.Calls, call => call.Operation == "FailedJobs");
        }
    }

    [Fact]
    public async Task ALogWithNothingKnownKeepsItsLastLines()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Rerun.Setting(jobs, on: false);
        var head = await Card(jobs);
        var log = string.Concat(Enumerable.Range(1, 150).Select(i => $"2026-12-06T09:14:02.1234567Z step {i}\n"));
        Fail(jobs, head, staged: new FakeJob(12, Rerun.RunId, "deploy", CheckConclusion.Failure, log));

        await Merged.Check(jobs);

        var (name, recognised, lines) = Assert.Single(Kept(Assert.Single(await Rows(jobs))));
        Assert.Equal(("deploy", false), (name, recognised));
        Assert.Equal(string.Concat(Enumerable.Range(51, 100).Select(i => $"step {i}\n")), lines);
    }

    /// <summary>Not run again because the project does not, or because someone ran it again
    /// already, past its first attempt: CI failed for good all the same.</summary>
    [Theory]
    [InlineData("setting off")]
    [InlineData("run again already")]
    public async Task WhatFailedIsReadWithoutARerunToo(string why)
    {
        await using (var jobs = await Jobs.Jobs.Start())
        {
            if (why == "setting off")
            {
                await Rerun.Setting(jobs, on: false);
            }

            var head = await Card(jobs);
            Fail(jobs, head, attempt: why == "setting off" ? 1 : 2);
            await Merged.Check(jobs);

            Assert.Empty(Rerun.Posted(jobs));
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await CardState(jobs));
            var row = Assert.Single(await Rows(jobs));
            Assert.Equal((head, (int?)Merged.Card, "read"), (row.HeadCommit, row.CardNumber, row.State));
            AssertTheTwoJobs(row);
        }

        await using (var jobs = await Ending.Feature())
        {
            if (why == "setting off")
            {
                await Rerun.Setting(jobs, on: false);
            }

            var head = await Feature(jobs);
            Fail(jobs, head, attempt: why == "setting off" ? 1 : 2);
            await Reviewing.Minute(jobs);

            Assert.Empty(Rerun.Posted(jobs));
            Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await FeatureState(jobs));
            var row = Assert.Single(await Rows(jobs));
            Assert.Equal((head, (int?)Ending.Parent, "read"), (row.HeadCommit, row.FeatureNumber, row.State));
            AssertTheTwoJobs(row);
        }
    }

    /// <summary>A repository whose installation has not granted Actions keeps the names alone, as
    /// before, and a failure no GitHub Actions job made keeps nothing.</summary>
    [Fact]
    public async Task NothingIsReadWithoutActions()
    {
        await using var jobs = await Jobs.Jobs.Start();
        Rerun.Grant(jobs, FakeInstallation.Read);
        var head = await Card(jobs);
        Fail(jobs, head);
        await Merged.Check(jobs);

        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await CardState(jobs));
        Assert.Empty(await Rows(jobs));
        Assert.DoesNotContain(jobs.Routes.Host.Calls, call => call.Operation == "FailedJobs");
    }

    [Fact]
    public async Task ALogThatCannotBeReadIsTriedAgain()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Rerun.Setting(jobs, on: false);
        var head = await Card(jobs);
        Fail(jobs, head);
        jobs.Routes.Host.Unavailable["FailedJobs"] = true;
        int Asked() => jobs.Routes.Host.Calls.Count(call => call.Operation == "FailedJobs");

        // Each minute for ten minutes it says so, and stays due.
        for (var minute = 0; minute < 10; minute++)
        {
            await Merged.Check(jobs);
            Assert.Equal(("waiting_for_owner", CiFailures.Reading), await CardState(jobs));
            Assert.True(await Merged.Due(jobs));
            Assert.Equal(minute + 1, Asked());
            Assert.Equal("reading", Assert.Single(await Rows(jobs)).State);
            jobs.Routes.Time.Advance(TimeSpan.FromMinutes(1));
            await jobs.Routes.Read(jobs.Project, Jobs.Jobs.User);
        }

        // Then it waits for the owner with today's reason, and the head is given up on.
        await Merged.Check(jobs);
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await CardState(jobs));
        Assert.False(await Merged.Due(jobs));
        var row = Assert.Single(await Rows(jobs));
        Assert.Equal(("unread", 0), (row.State, row.Kept.Count));
        Assert.Equal(11, Asked());

        // A log read on a later try is kept, and the wait is as it was.
        await using var later = await Jobs.Jobs.Start();
        await Rerun.Setting(later, on: false);
        var other = await Card(later);
        Fail(later, other);
        later.Routes.Host.Unavailable["FailedJobs"] = true;
        await Merged.Check(later);
        Assert.Equal(("waiting_for_owner", CiFailures.Reading), await CardState(later));
        later.Routes.Host.Unavailable.Clear();
        later.Routes.Time.Advance(TimeSpan.FromMinutes(1));
        await later.Routes.Read(later.Project, Jobs.Jobs.User);
        await Merged.Check(later);
        Assert.Equal(("waiting_for_owner", "CI failed: ci-ok"), await CardState(later));
        var read = Assert.Single(await Rows(later));
        Assert.Equal("read", read.State);
        AssertTheTwoJobs(read);
    }

    [Fact]
    public async Task AProjectsValuesAreNotKept()
    {
        await using var jobs = await Jobs.Jobs.Start();
        await Rerun.Setting(jobs, on: false);
        const string secret = "s3cret-value-for-ci";
        Assert.True(await jobs.Routes.App.Services.GetRequiredService<ProjectValues>().Set(Jobs.Jobs.User, jobs.Project, "DEPLOY_KEY", secret, jobs.Routes.Time.GetUtcNow(), Ct));
        var head = await Card(jobs);
        var log = $"""
            2026-12-06T09:14:05.0000000Z   Failed DevFlow.Tests.Deploy.SignsIn [12 ms]
            2026-12-06T09:14:05.0000001Z    Expected the key {secret} to be taken
            2026-12-06T09:14:05.0000002Z    and {Uri.EscapeDataString(secret + " ")}
            {string.Concat(Enumerable.Range(1, 20).Select(i => $"2026-12-06T09:14:06.0000000Z noise {i} {secret}\n"))}
            """;
        Fail(jobs, head, staged: new FakeJob(12, Rerun.RunId, $"deploy {secret}", CheckConclusion.Failure, log));

        await Merged.Check(jobs);

        var row = Assert.Single(await Rows(jobs));
        Assert.DoesNotContain(secret, row.Jobs, StringComparison.Ordinal);
        Assert.DoesNotContain(Uri.EscapeDataString(secret), row.Jobs, StringComparison.Ordinal);
        var (name, recognised, lines) = Assert.Single(Kept(row));
        Assert.Equal(("deploy [value of DEPLOY_KEY]", true), (name, recognised));
        Assert.Contains("   Expected the key [value of DEPLOY_KEY] to be taken\n", lines, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>ci_failures</c> is guarded like every scoped table: through the door another user neither
    /// sees a project's rows nor changes or deletes them, nor plants one in it; and a row cannot
    /// name a project of another user.
    /// </summary>
    [Fact]
    public async Task AnotherUserReadsNothing()
    {
        var alice = Guid.Parse("0190a8f0-0000-7000-8000-00000000a11c");
        var bob = Guid.Parse("0190a8f0-0000-7000-8000-000000000b0b");
        await using var reading = await Reading.Reading.Start();
        var project = await reading.Project(alice);
        const string insert = """
            INSERT INTO ci_failures (id, project_id, user_id, head_commit, card_number, state, jobs, first_tried_at, decided_at)
            VALUES (@id, @project, @user, @head, 7, 'read', '[{"name": "ci-ok", "address": "https://github.com/", "recognised": false, "lines": ""}]', now(), now())
            """;
        await reading.Door.InUserTransaction(alice, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            insert, new { id = Guid.CreateVersion7(), project, user = alice, head = new string('a', 40) }, transaction, cancellationToken: Ct)), Ct);

        async Task<long> Count(Guid user) => await reading.Door.InUserTransaction(user, transaction => transaction.Connection!.QuerySingleAsync<long>(new CommandDefinition(
            "SELECT count(*) FROM ci_failures", transaction: transaction, cancellationToken: Ct)), Ct);
        Assert.Equal(1, await Count(alice));
        Assert.Equal(0, await Count(bob));

        foreach (var change in new[] { "UPDATE ci_failures SET jobs = '[]', state = 'unread' WHERE project_id = @project", "DELETE FROM ci_failures WHERE project_id = @project" })
        {
            Assert.Equal(0, await reading.Door.InUserTransaction(bob, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
                change, new { project }, transaction, cancellationToken: Ct)), Ct));
        }

        var asHer = await Assert.ThrowsAsync<PostgresException>(() => reading.Door.InUserTransaction(bob, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            insert, new { id = Guid.CreateVersion7(), project, user = alice, head = new string('b', 40) }, transaction, cancellationToken: Ct)), Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, asHer.SqlState);
        Assert.Contains("row-level security", asHer.MessageText, StringComparison.Ordinal);
        var planted = await Assert.ThrowsAsync<PostgresException>(() => reading.Door.InUserTransaction(bob, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            insert, new { id = Guid.CreateVersion7(), project, user = bob, head = new string('c', 40) }, transaction, cancellationToken: Ct)), Ct));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, planted.SqlState);

        await using var admin = await reading.Database.OpenAdmin(Ct);
        Assert.Equal("read", await admin.QuerySingleAsync<string>(new CommandDefinition(
            "SELECT state FROM ci_failures WHERE project_id = @project", new { project }, cancellationToken: Ct)));
        Assert.Equal(1, await admin.QuerySingleAsync<long>(new CommandDefinition(
            "SELECT count(*) FROM ci_failures", cancellationToken: Ct)));
    }
}