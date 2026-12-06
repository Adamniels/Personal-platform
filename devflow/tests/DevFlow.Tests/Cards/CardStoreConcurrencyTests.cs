using Dapper;

using static DevFlow.Tests.Cards.FeatureSupport;

namespace DevFlow.Tests.Cards;

/// <summary>
/// A read stores what it decided from the rows it selected, while workers, reviews, merges, stops
/// and the owner change those rows on connections of their own. A row changed after the read's
/// select and before its write is left whole for the next read, by its version, rather than written
/// over. Each test holds the other writer's change open on a second connection and commits it once
/// the read waits on it, see <see cref="HeldChange"/>. See "Features and their cards" in
/// devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class CardStoreConcurrencyTests
{
    /// <summary>What a claim does to a card, as <see cref="DevFlow.Jobs.JobStore.Claim"/> does it:
    /// the card is building, and its run is recorded, for a worker of its own, started at the
    /// test's clock so no later read finds it lost.</summary>
    private const string Claim = """
        INSERT INTO workers (project_id, id, user_id, name, recipe_version, base_image, first_seen_at, last_seen_at)
        VALUES (@project, @worker, @user, 'held-worker', '1', 'base', @at, @at);
        UPDATE cards SET state = 'building', reason = NULL WHERE project_id = @project AND number = @number;
        INSERT INTO runs (id, project_id, user_id, card_number, worker_id, kind, branch, base, started_at, run_minutes)
        VALUES (gen_random_uuid(), @project, @user, @number, @worker, 'build', 'devflow/' || @number, 'main', @at, 90);
        """;

    [Fact]
    public async Task AQueuedCardClaimedDuringTheStoreKeepsItsRun()
    {
        var (reading, project) = await Start();
        await using var _ = reading;
        Stage(reading, [Labelled(10)]);
        await Read(reading, project);
        Assert.Equal("queued", (await StoredCards(reading, project)).Single().State);

        await using var claim = await HeldChange.Make(reading.Database, Claim, ClaimOf(reading, project, 10));
        await claim.CommitOnceWaitedOn(() => Read(reading, project));

        Assert.Equal("building", (await StoredCards(reading, project)).Single().State);
        Assert.Equal(1, await RunsUnderWay(reading, project, 10));
    }

    [Fact]
    public async Task AStartedCardsNewStateIsNotWrittenBack()
    {
        var (reading, project) = await Start();
        await using var _ = reading;
        Stage(reading, [Labelled(10)]);
        await Read(reading, project);
        await SetState(reading, project, 10, "building");

        await using var review = await HeldChange.Make(
            reading.Database, "UPDATE cards SET state = 'reviewing' WHERE project_id = @project AND number = 10", new { project });
        await review.CommitOnceWaitedOn(() => Read(reading, project));

        Assert.Equal("reviewing", (await StoredCards(reading, project)).Single().State);
    }

    [Fact]
    public async Task ACardClaimedDuringTheStoreIsNotDeleted()
    {
        var (reading, project) = await Start();
        await using var _ = reading;
        Stage(reading, [Labelled(10)]);
        await Read(reading, project);

        // Its label is taken off: the read no longer finds it, and it was queued when it selected.
        Stage(reading, [Issue(10)]);
        await using var claim = await HeldChange.Make(reading.Database, Claim, ClaimOf(reading, project, 10));
        await claim.CommitOnceWaitedOn(() => Read(reading, project));

        var kept = Assert.Single(await StoredCards(reading, project));
        Assert.Equal(("building", false), (kept.State, kept.Unlabelled));
        Assert.Equal(1, await RunsUnderWay(reading, project, 10));

        // The next read sees it under way, and marks it unlabelled to finish first.
        await Read(reading, project);
        var marked = Assert.Single(await StoredCards(reading, project));
        Assert.Equal(("building", true), (marked.State, marked.Unlabelled));
    }

    [Fact]
    public async Task AFeatureThatChangedDuringTheStoreKeepsItsState()
    {
        var (reading, project) = await Start();
        await using var _ = reading;
        Stage(reading, [Labelled(110, subIssues: [111, 112]), Issue(111), Issue(112)]);
        await Read(reading, project);
        Assert.Equal("queued", (await StoredFeatures(reading, project)).Single().State);

        await using var building = await HeldChange.Make(
            reading.Database, "UPDATE features SET state = 'building' WHERE project_id = @project AND number = 110", new { project });
        await building.CommitOnceWaitedOn(() => Read(reading, project));

        Assert.Equal("building", (await StoredFeatures(reading, project)).Single().State);
    }

    [Fact]
    public async Task ARowLeftByOneReadIsWrittenByTheNext()
    {
        var (reading, project) = await Start();
        await using var _ = reading;
        Stage(reading, [Labelled(110, subIssues: [111, 112]), Issue(111), Issue(112)]);
        await Read(reading, project);
        await SetState(reading, project, 111, "building");

        // The feature's cards swap places and #111 is renamed, while #111 moves on to review.
        Stage(reading, [Labelled(110, subIssues: [112, 111]), Issue(111) with { Title = "Renamed" }, Issue(112)]);
        await using var review = await HeldChange.Make(
            reading.Database, "UPDATE cards SET state = 'reviewing' WHERE project_id = @project AND number = 111", new { project });
        await review.CommitOnceWaitedOn(() => Read(reading, project));

        // #111 is left whole, where it was and as it was titled; #112, written, takes a place
        // clear of it.
        Assert.Equal(("Issue 111", "Issue 111"), await TitlesOf(reading, project, 111));
        var left = await StoredCards(reading, project);
        Assert.Equal(("reviewing", 1), (left[0].State, left[0].Position!.Value));
        Assert.Equal(110, left[1].Feature);
        Assert.NotEqual(1, left[1].Position);

        await Read(reading, project);

        Assert.Equal(("Renamed", "Renamed"), await TitlesOf(reading, project, 111));
        Assert.Equal(
            [(111, "reviewing", 110, 2), (112, "queued", 110, 1)],
            (await StoredCards(reading, project)).Select(card => (card.Number, card.State, card.Feature!.Value, card.Position!.Value)));
    }

    [Fact]
    public async Task AFeatureLeftByTheReadStillHoldsItsCards()
    {
        var (reading, project) = await Start();
        await using var _ = reading;
        Stage(reading, [Labelled(110, subIssues: [111, 112]), Issue(111), Issue(112)]);
        await Read(reading, project);

        Stage(reading, [Labelled(110, subIssues: [111, 112, 113]), Issue(111), Issue(112), Issue(113)]);
        await using var building = await HeldChange.Make(
            reading.Database, "UPDATE features SET state = 'building' WHERE project_id = @project AND number = 110", new { project });
        await building.CommitOnceWaitedOn(() => Read(reading, project));

        Assert.Equal("building", (await StoredFeatures(reading, project)).Single().State);
        Assert.Equal(
            [(111, 110, 1), (112, 110, 2), (113, 110, 3)],
            (await StoredCards(reading, project)).Select(card => (card.Number, card.Feature!.Value, card.Position!.Value)));
    }

    private static object ClaimOf(Reading.Reading reading, Guid project, int number) =>
        new { project, number, user = Reading.Reading.Alice, worker = Guid.CreateVersion7(), at = reading.Time.GetUtcNow() };

    private static async Task<int> RunsUnderWay(Reading.Reading reading, Guid project, int number)
    {
        await using var admin = await reading.Database.OpenAdmin(Ct);
        return await admin.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT count(*) FROM runs WHERE project_id = @project AND card_number = @number AND finished_at IS NULL",
            new { project, number },
            cancellationToken: Ct));
    }

    /// <summary>The card's title, and the title it was last picked with.</summary>
    private static async Task<(string Title, string? Picked)> TitlesOf(Reading.Reading reading, Guid project, int number)
    {
        await using var admin = await reading.Database.OpenAdmin(Ct);
        return await admin.QuerySingleAsync<(string, string?)>(new CommandDefinition(
            "SELECT title, picked_title FROM cards WHERE project_id = @project AND number = @number",
            new { project, number },
            cancellationToken: Ct));
    }
}