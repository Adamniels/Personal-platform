using Dapper;

using Microsoft.AspNetCore.Http.HttpResults;

using Notifications.Api;

using PlatformData;

namespace Notifications.Sources;

/// <summary>A source's display name and its whole list of groups, in the order they are shown.</summary>
/// <param name="Name">Shown above its groups, such as "Dev flow" or "Platform". Two sources may
/// share one, and their groups are then shown together under it.</param>
public sealed record GroupsInput(string? Name, IReadOnlyList<GroupInput?>? Groups);

/// <summary>One group a source's notifications belong to, which the owner turns on or off.</summary>
/// <param name="Key">What the source names it by when it sends, <c>[a-z0-9-]{1,40}</c>.</param>
/// <param name="Name">What the owner sees, such as "Something stopped".</param>
/// <param name="Description">A sentence under it, saying what it tells.</param>
/// <param name="OnByDefault">Whether it is on until the owner chooses.</param>
public sealed record GroupInput(string? Key, string? Name, string? Description, bool? OnByDefault);

/// <summary>
/// <c>PUT /notifications/api/source/groups</c>: a source says its groups, as it starts, and may
/// say them again at any time. See "How a feature sends a notification" in
/// notifications/README.md.
/// </summary>
public static class GroupEndpoints
{
    public static IEndpointRouteBuilder MapGroups(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        routes.MapPut($"{SourceAuthentication.RoutePrefix}/groups", Say)
            .SourceRoute("sayGroups", "A source says its groups",
                "The source's display name and its whole list of groups, in the order they are shown, at most 20. A name, a description, a default and the order change; a new group is added; one left out is no longer offered, and what the owner chose for it is kept. Sent when the source starts, and safe to send again. 204, or 422 naming each field that breaks a rule.",
                StatusCodes.Status204NoContent,
                StatusCodes.Status422UnprocessableEntity);
        return routes;
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Say(GroupsInput input, HttpContext context, UserDb db, CancellationToken cancellationToken)
    {
        var broken = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Rules.Text(input.Name, Rules.NameLength) is { } name)
        {
            broken["name"] = name;
        }

        var groups = input.Groups ?? [];
        if (input.Groups is null)
        {
            broken["groups"] = "is required";
        }
        else if (groups.Count > Rules.GroupsPerSource)
        {
            broken["groups"] = $"must be at most {Rules.GroupsPerSource}";
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < groups.Count; i++)
        {
            var field = $"groups[{i}]";
            if (groups[i] is not { } group)
            {
                broken[field] = "is required";
                continue;
            }

            if (Rules.GroupKey(group.Key) is { } key)
            {
                broken[$"{field}.key"] = key;
            }
            else if (!keys.Add(group.Key!))
            {
                broken[$"{field}.key"] = "is another group's too";
            }

            if (Rules.Text(group.Name, Rules.NameLength) is { } groupName)
            {
                broken[$"{field}.name"] = groupName;
            }

            if (Rules.Text(group.Description, Rules.DescriptionLength) is { } description)
            {
                broken[$"{field}.description"] = description;
            }

            if (group.OnByDefault is null)
            {
                broken[$"{field}.on_by_default"] = "is required";
            }
        }

        if (broken.Count > 0)
        {
            return Problems.Invalid(broken);
        }

        var source = context.Source().Name;
        var rows = groups.Select((group, position) => new
        {
            source,
            key = group!.Key,
            sourceName = input.Name,
            name = group.Name,
            description = group.Description,
            onByDefault = group.OnByDefault!.Value,
            position,
        }).ToArray();
        // No user: the list is the source's own and holds nothing about a person. One source's
        // lists are said one at a time, so two at once end as one of them, never a mix.
        await db.WithoutUser(async transaction =>
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_xact_lock(hashtextextended('notifications.groups.' || @source, 0))",
                new { source }, transaction, cancellationToken: cancellationToken));
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "DELETE FROM groups WHERE source = @source AND NOT (key = ANY(@keys))",
                new { source, keys = rows.Select(row => row.key).ToArray() }, transaction, cancellationToken: cancellationToken));
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO groups (source, key, source_name, name, description, on_by_default, position)
                VALUES (@source, @key, @sourceName, @name, @description, @onByDefault, @position)
                ON CONFLICT (source, key) DO UPDATE SET
                    source_name = EXCLUDED.source_name, name = EXCLUDED.name, description = EXCLUDED.description,
                    on_by_default = EXCLUDED.on_by_default, position = EXCLUDED.position
                """,
                rows, transaction, cancellationToken: cancellationToken));
            return 0;
        }, cancellationToken);
        return TypedResults.NoContent();
    }
}