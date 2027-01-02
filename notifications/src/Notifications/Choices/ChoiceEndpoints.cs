using System.Globalization;

using Dapper;

using Microsoft.AspNetCore.Http.HttpResults;

using Notifications.Api;
using Notifications.Sources;

using Npgsql;

using PlatformData;

namespace Notifications.Choices;

/// <summary>A group as the owner chooses it: whether he is told about it.</summary>
/// <param name="Source">The source's own name, such as <c>devflow</c>, which the choice is
/// made under with <see cref="Key"/>.</param>
/// <param name="Key">The group's key within its source.</param>
/// <param name="Name">What the source calls it, such as "Something stopped".</param>
/// <param name="Description">The sentence under it, saying what it tells.</param>
/// <param name="On">Whether he is told: his choice, or the source's default until he chooses.</param>
public sealed record ChosenGroup(string Source, string Key, string Name, string Description, bool On);

/// <summary>One part of the page: the groups of every source of one display name.</summary>
/// <param name="Name">The display name, such as "Dev flow" or "Platform".</param>
/// <param name="Groups">Each source's groups in its own order, one source after another.</param>
public sealed record GroupPart(string Name, ChosenGroup[] Groups);

/// <summary>Every group on offer, one part per display name, in alphabetical order.</summary>
public sealed record GroupChoices(GroupPart[] Sources);

/// <summary>A choice: whether the owner is told about a group.</summary>
public sealed record ChoiceInput(bool? On);

/// <summary>
/// <c>/notifications/api/groups</c>: the groups the sources offer, each with whether the owner is
/// told about it, and his choice for one. A choice is the user's own, through the door, and for
/// every device; a group he has not chosen follows its source's default, as it changes. See "What
/// you are told about" in notifications/README.md.
/// </summary>
public static class ChoiceEndpoints
{
    // A group as chosen. The columns are in the order of ChosenGroup's parameters, which Dapper
    // matches them by, with the display name last for the parts.
    private const string Select = """
        SELECT g.source AS Source, g.key AS Key, g.name AS Name, g.description AS Description,
               coalesce(c."on", g.on_by_default) AS On, g.source_name AS SourceName
        FROM groups g
        LEFT JOIN group_choices c ON c.source = g.source AND c.group_key = g.key
        """;

    private sealed record Row(string Source, string Key, string Name, string Description, bool On, string SourceName);

    // Alphabetical as a person reads it, then exactly, so the order never depends on the machine.
    private static readonly StringComparer Alphabetical = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);

    public static IEndpointRouteBuilder MapChoices(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var groups = routes.MapGroup("/notifications/api/groups");

        groups.MapGet("", List)
            .UserRoute("listGroupChoices", "The groups the user may be told about",
                "One part per source's display name, in alphabetical order, each with its sources' groups in each source's own order, and whether the user is told about each: his choice, or the source's default until he chooses. A group its source no longer offers is not there; his choice for it is kept.");

        groups.MapPut("/{source}/{key}", Choose)
            .UserRoute("chooseGroup", "Choose whether to be told about a group",
                "For every device of the user's. From then on the group no longer follows its source's default. The group as now shown; 404 for a group no source offers, 422 without on.",
                StatusCodes.Status404NotFound, StatusCodes.Status422UnprocessableEntity);

        return routes;
    }

    private static async Task<Ok<GroupChoices>> List(HttpContext context, UserDb db, CancellationToken cancellationToken)
    {
        var rows = await db.InUserTransaction(context.UserId(), transaction => transaction.Connection!.QueryAsync<Row>(new CommandDefinition(
            $"{Select} ORDER BY g.source, g.position", transaction: transaction, cancellationToken: cancellationToken)), cancellationToken);
        var parts = rows
            .GroupBy(row => row.SourceName, StringComparer.Ordinal)
            .OrderBy(part => part.Key, Alphabetical)
            .ThenBy(part => part.Key, StringComparer.Ordinal)
            .Select(part => new GroupPart(part.Key, [.. part.Select(Chosen)]))
            .ToArray();
        return TypedResults.Ok(new GroupChoices(parts));
    }

    private static async Task<Results<Ok<ChosenGroup>, ProblemHttpResult>> Choose(
        string source, string key, ChoiceInput input, HttpContext context, UserDb db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (input.On is not { } on)
        {
            return Problems.Invalid(new Dictionary<string, string>(StringComparer.Ordinal) { ["on"] = "is required" });
        }

        // A name no source could have is no group, without asking the database.
        if (!Rules.Key().IsMatch(source) || !Rules.Key().IsMatch(key))
        {
            return Problems.NotFound("the group");
        }

        var user = context.UserId();
        var now = time.GetUtcNow();
        var chosen = await db.InUserTransaction(user, async transaction =>
        {
            // Only a group on offer is chosen. One its source leaves out later keeps the choice.
            var inserted = await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO group_choices (user_id, source, group_key, "on", chosen_at)
                SELECT @user, g.source, g.key, @on, @now FROM groups g WHERE g.source = @source AND g.key = @key
                ON CONFLICT (user_id, source, group_key) DO UPDATE SET "on" = EXCLUDED."on", chosen_at = EXCLUDED.chosen_at
                """,
                new { user, source, key, on, now }, transaction, cancellationToken: cancellationToken));
            return inserted == 0 ? null : await Read(transaction, source, key, cancellationToken);
        }, cancellationToken);
        return chosen is null ? Problems.NotFound("the group") : TypedResults.Ok(chosen);
    }

    private static async Task<ChosenGroup?> Read(NpgsqlTransaction transaction, string source, string key, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            $"{Select} WHERE g.source = @source AND g.key = @key", new { source, key }, transaction, cancellationToken: cancellationToken));
        return row is null ? null : Chosen(row);
    }

    private static ChosenGroup Chosen(Row row) => new(row.Source, row.Key, row.Name, row.Description, row.On);
}