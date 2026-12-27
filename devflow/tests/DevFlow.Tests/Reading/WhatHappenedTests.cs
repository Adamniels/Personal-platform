using System.Globalization;
using System.Text.Json.Nodes;

using Dapper;

using DevFlow.Features;
using DevFlow.Merging;
using DevFlow.Reading;
using DevFlow.Tests.Features;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Reading;

using Built = DevFlow.Tests.PullRequests.Built;
using Merged = DevFlow.Tests.Merging.Merged;

/// <summary>
/// What happened, for Home, <see cref="WhatHappened"/>: since midnight yesterday in the user's zone,
/// the cards merged one line per feature and day, a feature merged or approved and a card stopped,
/// newest first; and the cards done on each of the last seven days. Against real Postgres, with what
/// Dev flow stores staged past row level security. See <c>GET /devflow/api/display</c> under "What it
/// serves" in devflow/README.md.
/// </summary>
public sealed class WhatHappenedTests
{
    private const string Display = "/devflow/api/display";

    private const string Commit = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset Utc(string instant) => DateTimeOffset.Parse(instant + "Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Since_yesterday_starts_at_midnight_yesterday_in_the_users_zone()
    {
        var stockholm = DevFlowTime.DefaultZone;

        // In winter Stockholm is an hour ahead: at 10:00 on the 27th, yesterday began at 23:00 UTC
        // on the 25th, and just after midnight it is already the next day's yesterday.
        Assert.Equal(Utc("2026-12-25T23:00:00"), WhatHappened.SinceOf(Utc("2026-12-27T09:00:00"), stockholm));
        Assert.Equal(Utc("2026-12-26T23:00:00"), WhatHappened.SinceOf(Utc("2026-12-27T23:30:00"), stockholm));

        // Across the start of summer time, 29 March: on the 30th, yesterday began at midnight in
        // winter time, an hour ahead of UTC, though now it is two.
        Assert.Equal(Utc("2026-03-28T23:00:00"), WhatHappened.SinceOf(Utc("2026-03-30T08:00:00"), stockholm));
        // And across its end, 25 October: on the 26th, yesterday began in summer time.
        Assert.Equal(Utc("2026-10-24T22:00:00"), WhatHappened.SinceOf(Utc("2026-10-26T08:00:00"), stockholm));

        // In another zone, its own midnight.
        var york = DevFlowTime.FindIana("America/New_York")!;
        Assert.Equal(Utc("2026-12-26T05:00:00"), WhatHappened.SinceOf(Utc("2026-12-27T15:00:00"), york));

        // Through the store, in the user's zone as stored: a card merged a second before yesterday
        // began is not since yesterday, one merged as it began is.
        await using var world = await World.Start();
        var now = Utc("2026-03-30T08:00:00");
        var project = await world.Project("habits");
        await world.Card(project, 1, "Before", merged: Utc("2026-03-28T22:59:59"));
        await world.Card(project, 2, "At midnight", merged: Utc("2026-03-28T23:00:00"));
        var (recent, week) = await WhatHappened.For(world.Routes.Door, Routes.User, now, Ct);
        var line = Assert.Single(recent);
        Assert.Equal(HappenedKinds.CardsMerged, line.Kind);
        Assert.Equal(1, line.Count);
        Assert.Equal(Utc("2026-03-28T23:00:00"), line.At);
        // In the zone's own offset then, winter time.
        Assert.Equal(TimeSpan.FromHours(1), line.At.Offset);
        // Both are in the week, on the days they were merged in Stockholm.
        Assert.Equal(1, week.Single(day => day.Day == new DateOnly(2026, 3, 28)).Cards);
        Assert.Equal(1, week.Single(day => day.Day == new DateOnly(2026, 3, 29)).Cards);

        // The user in New York: at the same moment, yesterday began at 04:00 UTC on the 29th, after
        // both merges, which were on the 28th there.
        await DevFlowTime.SetZone(world.Routes.Door, Routes.User, "America/New_York", Ct);
        (recent, week) = await WhatHappened.For(world.Routes.Door, Routes.User, now, Ct);
        Assert.Empty(recent);
        Assert.Equal(2, week.Single(day => day.Day == new DateOnly(2026, 3, 28)).Cards);
        // A day earlier both are since yesterday, one line of one day there, in its offset.
        (recent, _) = await WhatHappened.For(world.Routes.Door, Routes.User, Utc("2026-03-29T12:00:00"), Ct);
        Assert.Equal(2, Assert.Single(recent).Count);
        Assert.Equal(TimeSpan.FromHours(-4), recent[0].At.Offset);
    }

    [Fact]
    public async Task Merged_cards_of_a_feature_are_one_line()
    {
        await using var world = await World.Start();
        var now = Utc("2026-12-27T09:00:00");
        var habits = await world.Project("habits");
        var platform = await world.Project("platform", repository: 9002);
        var around = await world.Feature(platform, 701, "Find your way around");
        var usage = await world.Feature(platform, 650, "Usage in plain words");

        // Three of a feature's cards today and one yesterday; one of another feature today; two of
        // habits' on their own today.
        await world.Card(platform, 702, "Settings", merged: Utc("2026-12-27T06:40:00"), feature: around, position: 1);
        await world.Card(platform, 703, "The menu", merged: Utc("2026-12-27T07:40:00"), feature: around, position: 2);
        await world.Card(platform, 704, "The phone", merged: Utc("2026-12-27T07:10:00"), feature: around, position: 3);
        await world.Card(platform, 705, "The number", merged: Utc("2026-12-26T15:00:00"), feature: around, position: 4);
        await world.Card(platform, 651, "Tokens", merged: Utc("2026-12-27T08:00:00"), feature: usage, position: 1);
        await world.Card(habits, 41, "Show the habits list", merged: Utc("2026-12-27T05:00:00"));
        await world.Card(habits, 42, "Mark a habit done", merged: Utc("2026-12-27T05:30:00"));
        // A card that was not merged is not among them.
        await world.Card(habits, 43, "Still building", merged: Utc("2026-12-27T05:45:00"), state: "building");

        var (recent, _) = await WhatHappened.For(world.Routes.Door, Routes.User, now, Ct);
        Assert.Equal(
            [
                (HappenedKinds.CardsMerged, 1, "Usage in plain words", "platform", Utc("2026-12-27T08:00:00"), $"/devflow/projects/{platform}/features/650"),
                (HappenedKinds.CardsMerged, 3, "Find your way around", "platform", Utc("2026-12-27T07:40:00"), $"/devflow/projects/{platform}/features/701"),
                (HappenedKinds.CardsMerged, 2, null, "habits", Utc("2026-12-27T05:30:00"), $"/devflow/projects/{habits}"),
                (HappenedKinds.CardsMerged, 1, "Find your way around", "platform", Utc("2026-12-26T15:00:00"), $"/devflow/projects/{platform}/features/701"),
            ],
            recent.Select(line => (line.Kind, line.Count, line.Title, line.Project, line.At, line.Path)).ToArray());
    }

    [Fact]
    public async Task A_landed_card_opened_again_counts_on_the_day_it_landed()
    {
        // The first card of a feature lands in its branch through the merge check, and its issue is
        // told; two days later its issue is opened again with no comment, and an hour on closed
        // again. Both reads change the card's reason, and with it its changed_at, while it stays
        // done with its pull request: it is still merged when it landed, and only then.
        await using var jobs = await Ending.Feature();
        await FeaturePage.Landed(jobs);
        var landed = await MergedAt(jobs, Ending.First);
        Assert.NotNull(landed);
        await jobs.Routes.App.Services.GetRequiredService<LandedCards>().TellPending(jobs.Project, Routes.User, Ct);
        jobs.Routes.Time.Advance(TimeSpan.FromDays(2));
        Merged.Issue(jobs, Ending.First, issue => issue with { Open = true });
        await jobs.Routes.Read(jobs.Project, Routes.User);
        var opened = await Built.Card(jobs, Ending.First);
        Assert.Equal(("done", SendingBack.OpenAgain), (opened.State, opened.Reason));
        jobs.Routes.Time.Advance(TimeSpan.FromHours(1));
        Merged.Issue(jobs, Ending.First, issue => issue with { Open = false });
        await jobs.Routes.Read(jobs.Project, Routes.User);
        Assert.Equal(landed, await MergedAt(jobs, Ending.First));

        var now = jobs.Routes.Time.GetUtcNow();
        var (recent, week) = await WhatHappened.For(jobs.Routes.Door, Routes.User, now, Ct);
        Assert.DoesNotContain(recent, line => line.Kind == HappenedKinds.CardsMerged);
        var day = DevFlowTime.DayOf(landed!.Value, DevFlowTime.DefaultZone);
        Assert.Equal(1, week.Single(each => each.Day == day).Cards);
        Assert.Equal(1, week.Sum(each => each.Cards));
    }

    [Fact]
    public async Task A_feature_merged_stays_merged_when_it_merged()
    {
        // A feature merged three hours ago whose row changed since, as when its parent is no longer
        // found and it is marked unlabelled, is in main at its merge.
        await using var world = await World.Start();
        var now = Utc("2026-12-27T09:00:00");
        var project = await world.Project("platform");
        await world.Feature(project, 701, "Find your way around", merged: Utc("2026-12-27T06:00:00"), changed: Utc("2026-12-27T08:30:00"));
        var (recent, _) = await WhatHappened.For(world.Routes.Door, Routes.User, now, Ct);
        var line = Assert.Single(recent);
        Assert.Equal((HappenedKinds.FeatureMerged, Utc("2026-12-27T06:00:00")), (line.Kind, line.At));
    }

    /// <summary>When the card numbered <paramref name="number"/> landed, read past row level
    /// security; null while it has not.</summary>
    private static async Task<DateTimeOffset?> MergedAt(Jobs.Jobs jobs, int number)
    {
        await using var admin = await jobs.Routes.Database.OpenAdmin(Ct);
        var at = await admin.QuerySingleAsync<DateTime?>(new CommandDefinition(
            "SELECT merged_at FROM cards WHERE project_id = @project AND number = @number",
            new { project = jobs.Project, number },
            cancellationToken: Ct));
        return at is { } value ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null;
    }

    [Fact]
    public async Task What_happened_is_every_kind_newest_first_and_five_at_most()
    {
        await using var world = await World.Start();
        var now = Utc("2027-01-15T08:00:00");
        var project = await world.Project("platform");
        var around = await world.Feature(project, 701, "Find your way around", merged: Utc("2027-01-15T07:30:00"));
        var usage = await world.Feature(project, 650, "Usage in plain words");
        await world.Card(project, 702, "Settings", merged: Utc("2027-01-15T06:00:00"), feature: around, position: 1);
        // Approved twice is one line, the newest; changes asked for are none.
        await world.Review(project, 701, "approve", Utc("2027-01-14T20:00:00"));
        await world.Review(project, 701, "approve", Utc("2027-01-15T07:00:00"));
        await world.Review(project, 650, "changes", Utc("2027-01-15T07:10:00"));
        await world.Card(project, 651, "Tokens", stopped: Utc("2027-01-15T07:20:00"), feature: usage, position: 1);
        // Before yesterday, none of them.
        await world.Card(project, 652, "Old stop", stopped: Utc("2027-01-13T07:20:00"), feature: usage, position: 2);
        await world.Review(project, 650, "approve", Utc("2027-01-13T07:00:00"));

        var (recent, _) = await WhatHappened.For(world.Routes.Door, Routes.User, now, Ct);
        Assert.Equal(
            [
                (HappenedKinds.FeatureMerged, "Find your way around", $"/devflow/projects/{project}/features/701"),
                (HappenedKinds.CardStopped, "Tokens", $"/devflow/projects/{project}/cards/651"),
                (HappenedKinds.FeatureApproved, "Find your way around", $"/devflow/projects/{project}/features/701"),
                (HappenedKinds.CardsMerged, "Find your way around", $"/devflow/projects/{project}/features/701"),
            ],
            recent.Select(line => (line.Kind, line.Title, line.Path)).ToArray());
        Assert.Equal(Utc("2027-01-15T07:00:00"), recent[2].At);

        // Five at most, the newest.
        await world.Card(project, 653, "One", stopped: Utc("2027-01-15T07:40:00"), feature: usage, position: 3);
        await world.Card(project, 654, "Two", stopped: Utc("2027-01-15T07:50:00"), feature: usage, position: 4);
        (recent, _) = await WhatHappened.For(world.Routes.Door, Routes.User, now, Ct);
        Assert.Equal(["Two", "One", "Find your way around", "Tokens", "Find your way around"], recent.Select(line => line.Title).ToArray());
        Assert.Equal(WhatHappened.Shown, recent.Count);

        // The display data sends both, as names, times and numbers, read now on the app's clock.
        Assert.Equal(now, world.Routes.Time.GetUtcNow());
        var shown = await world.Displayed();
        var first = shown["recent"]!.AsArray()[0]!.AsObject();
        Assert.Equal(["kind", "count", "title", "project", "at", "path"], first.Select(field => field.Key).ToArray());
        Assert.Equal("card_stopped", (string)first["kind"]!);
        Assert.Equal("2027-01-15T08:50:00+01:00", (string)first["at"]!);
        Assert.Equal(7, shown["week"]!.AsArray().Count);
        Assert.Equal("2027-01-15", (string)shown["week"]![6]!["day"]!);
        Assert.Equal(1, (int)shown["week"]![6]!["cards"]!);
    }

    [Fact]
    public async Task The_week_counts_cards_done_on_each_of_seven_days()
    {
        await using var world = await World.Start();
        var now = Utc("2026-12-27T09:00:00");
        var habits = await world.Project("habits");
        var platform = await world.Project("platform", repository: 9002);
        var around = await world.Feature(platform, 701, "Find your way around");
        // Today twice, of two projects; 23:30 UTC on the 26th is already the 27th in Stockholm.
        await world.Card(habits, 1, "One", merged: Utc("2026-12-26T23:30:00"));
        await world.Card(platform, 702, "Two", merged: Utc("2026-12-27T08:00:00"), feature: around, position: 1);
        // Three on the 24th, one on the 21st, the week's first day; one on the 20th, a day before it.
        await world.Card(habits, 2, "Three", merged: Utc("2026-12-24T10:00:00"));
        await world.Card(habits, 3, "Four", merged: Utc("2026-12-24T11:00:00"));
        await world.Card(platform, 703, "Five", merged: Utc("2026-12-24T12:00:00"), feature: around, position: 2);
        await world.Card(habits, 4, "Six", merged: Utc("2026-12-20T23:00:00"));
        await world.Card(habits, 5, "Seven", merged: Utc("2026-12-20T22:59:59"));

        var (_, week) = await WhatHappened.For(world.Routes.Door, Routes.User, now, Ct);
        Assert.Equal(
            [
                (new DateOnly(2026, 12, 21), 1),
                (new DateOnly(2026, 12, 22), 0),
                (new DateOnly(2026, 12, 23), 0),
                (new DateOnly(2026, 12, 24), 3),
                (new DateOnly(2026, 12, 25), 0),
                (new DateOnly(2026, 12, 26), 0),
                (new DateOnly(2026, 12, 27), 2),
            ],
            week.Select(day => (day.Day, day.Cards)).ToArray());

        // With nothing, seven days of none.
        await using var empty = await World.Start();
        (_, week) = await WhatHappened.For(empty.Routes.Door, Routes.User, now, Ct);
        Assert.Equal(7, week.Count);
        Assert.All(week, day => Assert.Equal(0, day.Cards));
        Assert.Equal(new DateOnly(2026, 12, 27), week[^1].Day);
    }

    [Fact]
    public async Task A_step_of_the_owners_counts_as_done_by_him_and_not_in_the_week()
    {
        await using var world = await World.Start();
        var now = Utc("2026-12-27T09:00:00");
        var project = await world.Project("platform");
        var around = await world.Feature(project, 701, "Find your way around");
        await world.Card(project, 702, "Settings", merged: Utc("2026-12-27T07:00:00"), feature: around, position: 1);
        // His step, closed today: an issue with the owner step label, no card any more, as a step
        // is once he did it; and a step still open, a card in owner_step.
        await world.ClosedStep(project, 703, "Rotate the keys", Utc("2026-12-27T08:00:00"), parent: 701);
        await world.Card(project, 704, "Tell the bank", merged: Utc("2026-12-27T08:30:00"), feature: around, position: 2, state: "owner_step", pullRequest: false);

        // The board has his step in Done, done by him.
        var facts = await world.Routes.Door.InUserTransaction(Routes.User, transaction => DevFlow.Boards.BoardStore.Facts(transaction, project, Ct), Ct);
        Assert.True(facts!.Entries.Single(entry => entry.Number == 703).IsDone);

        // Neither is a card done in the week, nor a line of what happened.
        var (recent, week) = await WhatHappened.For(world.Routes.Door, Routes.User, now, Ct);
        Assert.Equal(1, week[^1].Cards);
        Assert.Equal(1, week.Sum(day => day.Cards));
        var line = Assert.Single(recent);
        Assert.Equal((HappenedKinds.CardsMerged, 1), (line.Kind, line.Count));
    }

    /// <summary>What Dev flow stores of the history of a user's projects, staged past row level
    /// security.</summary>
    private sealed class World(Routes routes) : IAsyncDisposable
    {
        private readonly Dictionary<Guid, Guid> _workers = [];

        public Routes Routes { get; } = routes;

        public static async Task<World> Start() => new(await Routes.Start());

        public async Task<Guid> Project(string name, long repository = Reading.RepositoryId)
        {
            var project = await Reading.InsertProject(Routes.Door, Routes.User, repository, name);
            var worker = Guid.CreateVersion7();
            await Execute(
                """
                INSERT INTO workers (project_id, id, user_id, name, recipe_version, base_image, first_seen_at, last_seen_at)
                VALUES (@project, @worker, @user, 'history-worker', '1', 'base', now(), now())
                """,
                new { project, worker, user = Routes.User });
            _workers[project] = worker;
            return project;
        }

        /// <summary>A feature, building or merged at <paramref name="merged"/>.</summary>
        public async Task<Guid> Feature(Guid project, int number, string title, DateTimeOffset? merged = null, DateTimeOffset? changed = null)
        {
            var id = Guid.CreateVersion7();
            await Execute(
                """
                INSERT INTO features (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at,
                                      picked_body_sha256, picked_title, picked_body, merged_at)
                SELECT @id, @project, user_id, @number, @title, 'https://github.com/Adamniels/Personal-platform/issues/' || @number,
                       CASE WHEN @merged::timestamptz IS NULL THEN 'building' ELSE 'merged' END, 'none', now(),
                       coalesce(@changed::timestamptz, @merged::timestamptz, now() - interval '30 days'), now(), sha256('body'::bytea), @title, 'body',
                       @merged::timestamptz
                FROM projects WHERE id = @project
                """,
                new { id, project, number, title, merged, changed });
            return id;
        }

        /// <summary>A card, done at <paramref name="merged"/> with its pull request, or stopped at
        /// <paramref name="stopped"/>, or in <paramref name="state"/>.</summary>
        public Task Card(Guid project, int number, string title, DateTimeOffset? merged = null, DateTimeOffset? stopped = null, Guid? feature = null, int? position = null, string? state = null, bool pullRequest = true) => Execute(
            """
            INSERT INTO cards (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at, feature_id, position,
                               picked_body_sha256, picked_title, picked_body, pull_request_number, pull_request_url, stopped_at, merged_at)
            SELECT gen_random_uuid(), @project, user_id, @number, @title, 'https://github.com/Adamniels/Personal-platform/issues/' || @number,
                   @state, 'none', now(), coalesce(@merged::timestamptz, @stopped::timestamptz), now(), @feature, @position,
                   sha256('body'::bytea), @title, 'body',
                   CASE WHEN @pullRequest THEN @number + 1000 END,
                   CASE WHEN @pullRequest THEN 'https://github.com/Adamniels/Personal-platform/pull/' || (@number + 1000) END,
                   @stopped, CASE WHEN @state = 'done' THEN @merged::timestamptz END
            FROM projects WHERE id = @project
            """,
            new { project, number, title, merged, stopped, feature, position, state = state ?? (stopped is null ? "done" : "stopped"), pullRequest });

        /// <summary>A whole review of the feature numbered <paramref name="feature"/>, with its
        /// run.</summary>
        public async Task Review(Guid project, int feature, string verdict, DateTimeOffset at)
        {
            var run = Guid.CreateVersion7();
            await Execute(
                """
                INSERT INTO runs (id, project_id, user_id, feature_number, worker_id, kind, branch, base, started_at, finished_at, result, run_minutes, head_commit)
                SELECT @run, @project, user_id, @feature, @worker, 'feature_review', 'devflow/feature', 'main', @at, @at, 'succeeded', 90, @commit
                FROM projects WHERE id = @project
                """,
                new { run, project, feature, worker = _workers[project], at, commit = Commit });
            await Execute(
                """
                INSERT INTO feature_reviews (run_id, project_id, user_id, feature_number, reviewed_commit, verdict, summary, findings, for_owner, pull_request_number, reviewed_at)
                SELECT @run, @project, user_id, @feature, @commit, @verdict, 'Reviewed', '[]', '[]', 900, @at
                FROM projects WHERE id = @project
                """,
                new { run, project, feature, commit = Commit, verdict, at });
        }

        /// <summary>One of the owner's steps he closed at <paramref name="closed"/>, an issue with the
        /// owner step label under the feature numbered <paramref name="parent"/>.</summary>
        public Task ClosedStep(Guid project, int number, string title, DateTimeOffset closed, int parent) => Execute(
            """
            INSERT INTO project_issues (project_id, user_id, number, title, web_url, open, closed_at, parent_number, sub_issues, labels, assignees, read_at)
            SELECT @project, user_id, @number, @title, 'https://github.com/Adamniels/Personal-platform/issues/' || @number, false, @closed, @parent, 0,
                   ARRAY['owner-task'], ARRAY[]::text[], now()
            FROM projects WHERE id = @project
            """,
            new { project, number, title, closed, parent });

        public async Task<JsonObject> Displayed()
        {
            var response = await Routes.App.Get(Display, Contract.Token);
            Assert.Equal(StatusCodes.Status200OK, response.Response.StatusCode);
            return JsonNode.Parse(await Harness.Body(response))!.AsObject();
        }

        private async Task Execute(string sql, object parameters)
        {
            await using var admin = await Routes.Database.OpenAdmin(Ct);
            await admin.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: Ct));
        }

        public ValueTask DisposeAsync() => Routes.DisposeAsync();
    }
}