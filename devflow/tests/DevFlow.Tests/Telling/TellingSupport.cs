using System.Collections.Concurrent;

using Dapper;

using DevFlow.Reading;
using DevFlow.Settings;
using DevFlow.Telling;
using DevFlow.Tests.GitHub;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

using PlatformData;
using PlatformData.Testing;

namespace DevFlow.Tests.Telling;

/// <summary>Items of the list of what waits, each as the list gives it, for the tests to put in a
/// user's list.</summary>
internal static class Waiting
{
    public static readonly Guid Project = Guid.Parse("0190a8f0-0000-7000-8000-0000000000f1");

    public static readonly DateTimeOffset At = new(2027, 1, 2, 9, 0, 0, TimeSpan.Zero);

    private static readonly Uri Issue = new("https://github.com/Adamniels/trailnotes/issues/7");

    public static WaitingList Empty { get; } = new(0, false, [], [], [], [], [], [], [], [], [], [], [], [], [], [], []);

    public static StoppedCard StoppedCard(int number = 7, string title = "Export a hike as a GPX file", bool byOwner = false, Guid? project = null) =>
        new(project ?? Project, "trailnotes", "Adamniels", number, title, Issue, byOwner ? "Stopped by you" : "It reached the most turns a run may take", At, null, byOwner, null);

    public static WaitingList Stopped(params StoppedCard[] cards) => Empty with { StoppedCards = cards };

    public static CardItem Card(bool canMerge, string? reason = null) => new(
        Project, "trailnotes", "Adamniels", 7, "Export a hike as a GPX file", Issue, 70, new Uri("https://github.com/Adamniels/trailnotes/pull/70"),
        new string('a', 40), "main", "Adds the export.", [], 0, new CardCheck("bash check.sh", 0, new string('a', 40)), canMerge, At, null, null, reason,
        canMerge, null);

    public static StoppedFeature StoppedFeature(string state, int number = 3) =>
        new(Project, "trailnotes", "Adamniels", number, "Routes", Issue, state, "Stopped by you", At);
}

/// <summary>
/// A migrated database of its own and the door to it, a project for each of two users so
/// <c>poll_targets</c> names them, the list of what waits for each as the test sets it, and the
/// loop over the adapter to a stand in for the notification service, on a clock the test moves.
/// </summary>
internal sealed class Telling : IAsyncDisposable
{
    public static readonly Guid Alice = Guid.Parse("0190a8f0-0000-7000-8000-00000000a11c");
    public static readonly Guid Bob = Guid.Parse("0190a8f0-0000-7000-8000-000000000b0b");

    private readonly ConcurrentDictionary<Guid, WaitingList> _lists = new();
    private readonly ILoggerFactory _logging;

    private Telling(TestDatabase database, UserDb door, FakeTimeProvider time)
    {
        Database = database;
        Door = door;
        Time = time;
        _logging = LoggerFactory.Create(builder => builder.AddProvider(Logs).SetMinimumLevel(LogLevel.Trace));
        Adapter = new NotificationsAdapter(new HttpClient(Service), new Uri("http://127.0.0.1:8086"), NotificationsAdapterTests.Key, time);
        Teller = new Teller(door, Read, Adapter, time, _logging.CreateLogger<Teller>());
    }

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public TestDatabase Database { get; }

    public UserDb Door { get; }

    public FakeTimeProvider Time { get; }

    public ServiceStandIn Service { get; } = new();

    public NotificationsAdapter Adapter { get; }

    public Teller Teller { get; }

    public CapturingLogs Logs { get; } = new();

    /// <summary>How many times a user's list was read.</summary>
    public int Reads { get; private set; }

    /// <summary>The loop's warnings, each as it was logged.</summary>
    public IReadOnlyList<string> Warnings => [.. Logs.Lines.Where(line => line.StartsWith("Warning ", StringComparison.Ordinal))];

    public static async Task<Telling> Start()
    {
        var database = await Databases.DevFlow.Migrated(Ct);
        var door = await UserDb.Open(DevFlowSettings.Service, database.App(), DevFlowSettings.AppDatabaseUrl, Ct);
        var telling = new Telling(database, door, new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero)));
        await DevFlow.Tests.Reading.Reading.InsertProject(door, Alice, repository: 9001, name: "trailnotes");
        await DevFlow.Tests.Reading.Reading.InsertProject(door, Bob, repository: 9002, name: "ledgerline");
        return telling;
    }

    /// <summary>What waits for <paramref name="user"/> from now on.</summary>
    public void Set(Guid user, WaitingList list) => _lists[user] = list;

    /// <summary>One look at every user, after the clock has moved <paramref name="after"/>.</summary>
    public async Task Look(TimeSpan? after = null)
    {
        Time.Advance(after ?? TimeSpan.Zero);
        await Teller.Look(Ct);
    }

    /// <summary>The notifications the service was sent, every attempt, in order.</summary>
    public IReadOnlyList<ServiceStandIn.Sent> Sends =>
        [.. Service.Requests.Where(sent => sent.Request.RequestUri!.AbsolutePath == "/notifications/api/source/notifications")];

    /// <summary>What was told to <paramref name="user"/>, read through the door as them.</summary>
    public Task<IReadOnlyList<ToldRow>> Told(Guid user) =>
        Door.InUserTransaction(user, async transaction => (IReadOnlyList<ToldRow>)[.. await transaction.Connection!.QueryAsync<ToldRow>(new CommandDefinition(
            """
            SELECT user_id AS UserId, item_key AS Key, item_group AS "Group", notification_id AS Id, told_at IS NOT NULL AS IsTold
            FROM told_items ORDER BY item_key, item_group
            """,
            transaction: transaction,
            cancellationToken: Ct))], Ct);

    private Task<WaitingList> Read(Guid user, CancellationToken ct)
    {
        Reads++;
        return Task.FromResult(_lists.GetValueOrDefault(user, Waiting.Empty));
    }

    public async ValueTask DisposeAsync()
    {
        Teller.Dispose();
        _logging.Dispose();
        Service.Dispose();
        await Door.DisposeAsync();
        await Database.DisposeAsync();
    }

    internal sealed record ToldRow(Guid UserId, string Key, string Group, string Id, bool IsTold);
}