using Notifications.Settings;

using PlatformData.Testing;

namespace Notifications.Tests;

/// <summary>
/// The notification service's databases for the tests that need one, from <c>PlatformData.Testing</c>: a test takes
/// its own with <c>Databases.Notifications.Empty</c>, with no migration applied, or
/// <c>Databases.Notifications.Migrated</c>, a copy of a template every migration in notifications/migrations/ has
/// run on, owned by notifications_owner and dropped when the test ends. A test that needs no database does
/// not take one. See "Running its tests" in libs/dotnet/PlatformData/README.md.
///
/// Two connection strings, both from the environment, both required: unset is a failure, never a
/// skip, so a run that lost one cannot pass by testing nothing.
/// <list type="bullet">
/// <item><c>NOTIFICATIONS_TEST_ADMIN_DATABASE_URL</c>, the superuser, for making and dropping databases
/// and for acting as notifications_owner, whose password tests do not hold. Only tests hold it.</item>
/// <item><c>NOTIFICATIONS_APP_DATABASE_URL</c>, notifications_app's own, the one the service serves with, pointed at
/// each test's database, so a test checks what the running service is.</item>
/// </list>
/// From notifications/:
/// <code>
/// NOTIFICATIONS_TEST_ADMIN_DATABASE_URL="postgres://postgres:$(grep '^POSTGRES_PASSWORD=' ../infra/.env | cut -d= -f2-)@127.0.0.1:5432/postgres" \
/// NOTIFICATIONS_APP_DATABASE_URL="postgres://notifications_app:$(grep '^NOTIFICATIONS_APP_PASSWORD=' ../infra/.env | cut -d= -f2-)@127.0.0.1:5432/notifications" \
/// dotnet test
/// </code>
/// </summary>
internal static class Databases
{
    /// <summary>The run's one Postgres for the service, which holds its template.</summary>
    public static TestPostgres Notifications { get; } = new(NotificationsSettings.Service, NotificationsSettings.AppDatabaseUrl, typeof(Commands).Assembly);
}

/// <summary>
/// Drops the run's template once every test has run. An assembly fixture, created for every run,
/// that does nothing until then, so a run of tests that need no database needs no database.
/// </summary>
internal sealed class Templates : IAsyncDisposable
{
    public async ValueTask DisposeAsync() => await Databases.Notifications.DropTemplate();
}