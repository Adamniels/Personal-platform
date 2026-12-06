using Dapper;

using DevFlow.Projects;
using DevFlow.Settings;
using DevFlow.Tests.Reading;

using PlatformData;
using PlatformData.Testing;

namespace DevFlow.Tests.Projects;

/// <summary>
/// A project's setting whether its failed CI is run again once, <c>rerun_failed_ci</c>: on for a new
/// project and, by its migration, for every project there was, and read with the run settings.
/// Showing and saving it is a later slice. Against a real Postgres. See "Failed CI is run again
/// once" in devflow/README.md.
/// </summary>
public sealed class RerunSettingTests
{
    /// <summary>The last migration before the setting.</summary>
    private const int Before = 84;

    private static readonly Guid User = Guid.Parse("0190a8f0-0000-7000-8000-0000000a11ce");

    private static readonly Guid Existing = Guid.Parse("0190a8f0-0000-7000-8000-00000000c001");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ItIsOnByDefaultAndReadWithTheRunSettings()
    {
        // A new project has it on, and handing out work reads it with the rest of a run's settings.
        await using (var routes = await Routes.Start())
        {
            var project = await routes.Project(Routes.User);
            var run = await routes.Door.InUserTransaction(Routes.User, transaction => RunSettings.Read(transaction, project, Ct), Ct);
            Assert.True(run!.RerunFailedCi);

            await using (var admin = await routes.Database.OpenAdmin(Ct))
            {
                await admin.ExecuteAsync(new CommandDefinition(
                    "UPDATE project_settings SET rerun_failed_ci = false WHERE project_id = @project", new { project }, cancellationToken: Ct));
            }

            run = await routes.Door.InUserTransaction(Routes.User, transaction => RunSettings.Read(transaction, project, Ct), Ct);
            Assert.False(run!.RerunFailedCi);
        }

        // And the migration sets every project there was on.
        await using var database = await Databases.DevFlow.Empty(Ct);
        var all = Migrator.Embedded(typeof(Commands).Assembly);
        await using (var owner = await database.OpenOwner(Ct))
        {
            await Migrator.Run(owner, DevFlowSettings.Service, [.. all.Where(migration => migration.Version <= Before)], Ct);
        }

        await using (var admin = await database.OpenAdmin(Ct))
        {
            await admin.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO projects (id, user_id, code_host, installation_id, repository_id, owner, name, created_at)
                VALUES (@existing, @user, 'github', 1, 101, 'Adamniels', 'fodr', now())
                """,
                new { existing = Existing, user = User },
                cancellationToken: Ct));
        }

        await using (var owner = await database.OpenOwner(Ct))
        {
            Assert.NotEmpty(await Migrator.Run(owner, DevFlowSettings.Service, all, Ct));
        }

        await using var check = await database.OpenAdmin(Ct);
        Assert.True(await check.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT rerun_failed_ci FROM project_settings WHERE project_id = @existing", new { existing = Existing }, cancellationToken: Ct)));
    }
}