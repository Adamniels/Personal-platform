using Notifications.Settings;

using PlatformData;

namespace Notifications.Tests;

/// <summary>
/// What the notification service checks before it serves: its database, opened at startup, so a database it cannot
/// reach stops it there rather than at its first query. See "The door" in notifications/README.md.
/// </summary>
public sealed class StartupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnUnreachableDatabaseStopsStartup()
    {
        // Nothing listens on port 1, so the connection is refused at once.
        var environment = new Dictionary<string, string>(Harness.MinimalEnvironment)
        {
            ["NOTIFICATIONS_APP_DATABASE_URL"] = "postgres://notifications_app:secret-a1b2c3@127.0.0.1:1/notifications",
        };
        await using var stderr = new StringWriter { NewLine = "\n" };

        var code = await Commands.Run([], name => environment.GetValueOrDefault(name), TextWriter.Null, stderr, Ct);

        Assert.Equal(1, code);
        Assert.StartsWith("notifications: NOTIFICATIONS_APP_DATABASE_URL: could not connect to the database as notifications_app", stderr.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret-a1b2c3", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingSourceKeyStopsStartupNamingIt()
    {
        var environment = new Dictionary<string, string>(Harness.MinimalEnvironment);
        environment.Remove("NOTIFICATIONS_KEY_RELEASE");
        await using var stderr = new StringWriter { NewLine = "\n" };

        var code = await Commands.Run([], name => environment.GetValueOrDefault(name), TextWriter.Null, stderr, Ct);

        Assert.Equal(1, code);
        Assert.StartsWith("notifications: NOTIFICATIONS_KEY_RELEASE: is not set", stderr.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Harness.DevflowKey, stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWrongPasswordStopsStartup()
    {
        // notifications_app's real address, on the database notifications.sh made, with a password it is not.
        var app = DatabaseUrl.Parse(Environment.GetEnvironmentVariable(Databases.Notifications.AppVariable)
            ?? throw new InvalidOperationException($"{Databases.Notifications.AppVariable} is not set, see tests/Notifications.Tests/Harness/TestDatabase.cs"));
        app.Password = "not-the-password-a1b2c3";

        var refused = await Assert.ThrowsAsync<StartupException>(() => UserDb.Open(NotificationsSettings.Service, app, NotificationsSettings.AppDatabaseUrl, Ct));

        Assert.StartsWith("NOTIFICATIONS_APP_DATABASE_URL: could not connect to the database as notifications_app", refused.Message, StringComparison.Ordinal);
        Assert.Contains("password authentication failed", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("not-the-password-a1b2c3", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItServesOrMigratesAndRefusesAnythingElse()
    {
        await using var stderr = new StringWriter { NewLine = "\n" };

        var code = await Commands.Run(["serve"], _ => null, TextWriter.Null, stderr, Ct);

        Assert.Equal(2, code);
        Assert.Equal("notifications: usage: notifications [migrate]\n", stderr.ToString());
    }
}