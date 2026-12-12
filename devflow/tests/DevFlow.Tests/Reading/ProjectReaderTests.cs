using DevFlow.Reading;

namespace DevFlow.Tests.Reading;

/// <summary>
/// <see cref="ProjectReader"/>: one project read from the code host, its open pull requests in
/// one list, its cards and its issues, and the read recorded, against the fake and a real Postgres.
/// See "Reading and the snapshot" in devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class ProjectReaderTests
{
    private static CancellationToken Ct => Reading.Ct;

    /// <summary>Pull requests the retired runner left: one waiting for the owner, 42, one it
    /// stopped, 43, and one still in review, 44.</summary>
    private static void StageThree(Reading reading, Guid user) =>
        reading.Stage(user, [Reading.RunnersPull(), Reading.RunnersPull(43, 'c', "owner-blocked"), Reading.RunnersPull(44, 'd', "in-review")]);

    [Fact]
    public async Task AReadIsRecordedForTheProject()
    {
        await using var reading = await Reading.Start();
        var project = await reading.Project(Reading.Alice);
        await reading.LinkOwner(Reading.Alice, "Adamniels");
        StageThree(reading, Reading.Alice);
        var now = reading.Time.GetUtcNow();

        Assert.Equal(ReadResult.Read, await reading.Reader.Read(project, Reading.Alice, Ct));

        var read = await reading.ReadOf(project);
        Assert.Equal(new Reading.ReadRow(Reading.Alice, now.UtcDateTime, now.UtcDateTime, null), read);
    }

    [Fact]
    public async Task AnUnavailableHostRecordsTheFailure()
    {
        await using var reading = await Reading.Start();
        var project = await reading.Project(Reading.Alice);
        StageThree(reading, Reading.Alice);
        var succeeded = reading.Time.GetUtcNow();
        Assert.Equal(ReadResult.Read, await reading.Reader.Read(project, Reading.Alice, Ct));

        reading.Time.Advance(TimeSpan.FromMinutes(1));
        reading.Fake.SetUnavailable(Reading.Alice, true);
        Assert.Equal(ReadResult.Failed, await reading.Reader.Read(project, Reading.Alice, Ct));

        var failed = await reading.ReadOf(project);
        Assert.Equal(
            new Reading.ReadRow(Reading.Alice, reading.Time.GetUtcNow().UtcDateTime, succeeded.UtcDateTime, ProjectReader.HostUnavailable),
            failed);

        // A read that fails by throwing is recorded too, with a fixed phrase and never the text.
        reading.Fake.SetUnavailable(Reading.Alice, false);
        reading.Host.Throws[Reading.RepositoryId] = true;
        Assert.Equal(ReadResult.Failed, await reading.Reader.Read(project, Reading.Alice, Ct));
        Assert.Equal(ProjectReader.ReadFailed, (await reading.ReadOf(project))!.LastError);
        Assert.DoesNotContain("secret-from-the-host", (await reading.ReadOf(project))!.LastError, StringComparison.Ordinal);

        // And the next read that succeeds clears the error.
        reading.Host.Throws.Clear();
        reading.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(ReadResult.Read, await reading.Reader.Read(project, Reading.Alice, Ct));
        var now = reading.Time.GetUtcNow().UtcDateTime;
        Assert.Equal(new Reading.ReadRow(Reading.Alice, now, now, null), await reading.ReadOf(project));
    }

    [Fact]
    public async Task NoPullRequestCostsMoreThanTheList()
    {
        await using var reading = await Reading.Start();
        var project = await reading.Project(Reading.Alice);
        await reading.LinkOwner(Reading.Alice, "Adamniels");
        StageThree(reading, Reading.Alice);

        Assert.Equal(ReadResult.Read, await reading.Reader.Read(project, Reading.Alice, Ct));

        // The default branch and its changes, for the watch; then the list, and nothing more of
        // any pull request in it, the runner's with an owner label among them, since none is a
        // card's; then the issues carrying the pick-up label, none here; then every open issue and
        // those closed since the start of the Stockholm day 14 days back; and last the recipe and
        // project.json, for the version and whether .devflow/ is valid.
        Assert.Equal(
            [
                ("DefaultBranch", ""), ("Activity", "main "),
                ("OpenPullRequests", ""),
                ("LabelledIssues", "devflow"),
                ("OpenIssues", ""), ("RecentlyClosedIssues", "2026-12-31T23:00:00.0000000+00:00"),
                ("FolderFile", ".devflow/Dockerfile"),
                ("FolderFile", ".devflow/project.json"),
            ],
            reading.Host.Calls.Select(call => (call.Operation, call.Argument)));
        Assert.All(reading.Host.Calls, call => Assert.Equal((Reading.Alice, Reading.RepositoryId), (call.User, call.Repository)));
    }

    [Fact]
    public async Task AProjectGoneIsNotRead()
    {
        await using var reading = await Reading.Start();
        var bobs = await reading.Project(Reading.Bob);
        StageThree(reading, Reading.Bob);

        // Another user's project is not there for Alice, and nothing is asked of the host.
        Assert.Equal(ReadResult.NoSuchProject, await reading.Reader.Read(bobs, Reading.Alice, Ct));
        Assert.Empty(reading.Host.Calls);
        Assert.Null(await reading.ReadOf(bobs));
    }
}

/// <summary>A statement on a connection opened around the door, for a test that sets a row up.</summary>
internal static class TestDatabaseExtensions
{
    public static async Task Execute(System.Data.Common.DbConnection connection, string sql) =>
        await Dapper.SqlMapper.ExecuteAsync(connection, new Dapper.CommandDefinition(sql, cancellationToken: TestContext.Current.CancellationToken));
}