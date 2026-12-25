using Dapper;

using DevFlow.Acting;
using DevFlow.Api;
using DevFlow.CodeHost;
using DevFlow.Link;
using DevFlow.Reading;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Boards;

/// <summary>What <c>POST /devflow/api/projects/{id}/board/{number}/{action}</c> takes.</summary>
/// <param name="Priority">For <c>priority</c> alone: <c>high</c>, <c>normal</c> or <c>low</c>.</param>
public sealed record BoardActionRequest(string? Priority);

/// <summary>
/// Acting on the board, as the caller on the code host and never as the app: each action the board
/// offers, merging and sending back aside, is a label put on or taken off a card's issue or a
/// feature's parent, or the owner's step closed, with his linked token, so it is recorded on GitHub
/// as his and a label he puts on counts as a trusted account's by the existing rule. Checked against
/// <see cref="BoardActions.For(BoardEntry, bool)"/> on what is stored, so the route never does what
/// the board would not offer. Under the origin check, and each action at its own literal route
/// naming the level an agent token needs for it, <see cref="LevelOf(string)"/>, so a label an agent
/// puts on is written as the owner's too. See "Acting from the page" and "Agents" in
/// devflow/README.md.
/// </summary>
public static class BoardActing
{
    /// <summary>The actions this route takes; merging and sending back keep their own routes.</summary>
    public static IReadOnlyList<string> Actions { get; } =
    [
        BoardActions.Start, BoardActions.BackToBacklog, BoardActions.Hold, BoardActions.Release,
        BoardActions.Review, BoardActions.Unreview, BoardActions.Priority, BoardActions.Done,
    ];

    /// <summary>What <c>priority</c> takes.</summary>
    public static IReadOnlyList<string> Priorities { get; } = ["high", "normal", "low"];

    public static IEndpointRouteBuilder MapBoardActions(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapPost("/devflow/api/projects/{id:guid}/board/{number:int}/{action}", Act)
            .RequireAuthorization(PlatformAuthPolicies.Api)
            .WithName("actOnBoard")
            .WithSummary("Act on a card or a lane of the board, as the caller")
            .WithDescription("Writes action on GitHub as the caller's linked GitHub account and never as the app, on number, a lane's parent or a card: start puts the pick-up label on, back_to_backlog takes it off, hold and release put the hold label on and take it off, review and unreview the review label, priority, with priority high, normal or low, puts priority: high or priority: low on and takes the other off, normal both off, and done closes the issue as completed. In order: 404 for a project or issue the caller does not have on the board, or an action that is none of these; 422 when priority is missing or none of the three; 409 when the board, on what is stored now, does not offer the action for number; 409 when GitHub is not linked or the link has expired, and 503 when its renewal got no answer; then GitHub is asked. A label already on, or already off, is success. 204 once written, as soon as GitHub has: the project read that shows it is asked for and not waited for, so it may not be stored yet. 409 when GitHub refuses, with its status and words; 503 when GitHub did not answer, after the project is read again. Without a valid token, 401 with an empty body; a change from another origin, 403.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // Each action again as a literal route of its own, which routing prefers to the one above,
        // so each names the level an agent token needs for it: the route above is then reached only
        // by a word that is no action, and answers 404. The same route in the schema, so left out
        // of it.
        foreach (var action in Actions)
        {
            routes.MapPost($"/devflow/api/projects/{{id:guid}}/board/{{number:int}}/{action}", ActAs(action))
                .RequireAuthorization(PlatformAuthPolicies.ApiAt(LevelOf(action)))
                .ExcludeFromDescription();
        }

        return routes;
    }

    /// <summary>
    /// The lowest level of an agent token each action takes, by the owner's table in the feature
    /// "Access for Claude and other agents", #656: holding, releasing, marking for review and
    /// prioritising are <c>change</c>; starting, sending back to the backlog and marking done are
    /// <c>everything</c>. See "Agents" in devflow/README.md.
    /// </summary>
    public static Level LevelOf(string action) => action switch
    {
        BoardActions.Hold or BoardActions.Release or BoardActions.Review or BoardActions.Unreview or BoardActions.Priority => Level.Change,
        BoardActions.Start or BoardActions.BackToBacklog or BoardActions.Done => Level.Everything,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "not one of the board's actions here"),
    };

    /// <summary>
    /// The actions at <c>everything</c> an agent token is still refused, with <c>403</c>, whatever
    /// its level: they are opened by the next card of #656, which empties this.
    /// </summary>
    public static IReadOnlySet<string> NotYetForAgents { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        BoardActions.Start, BoardActions.BackToBacklog, BoardActions.Done,
    };

    private static Func<Guid, int, BoardActionRequest?, HttpContext, UserDb, UserTokens, ICodeHost, ProjectRefresher, TimeProvider, Task<Results<NoContent, ProblemHttpResult>>> ActAs(string action) =>
        (Guid id, int number, BoardActionRequest? request, HttpContext context,
            [FromServices] UserDb database, [FromServices] UserTokens tokens, [FromServices] ICodeHost host,
            [FromServices] ProjectRefresher refresher, [FromServices] TimeProvider time) =>
        {
            if (NotYetForAgents.Contains(action) && context.Features.Get<IPlatformToken>() is { Claims.IsAgent: true })
            {
                return Task.FromResult<Results<NoContent, ProblemHttpResult>>(TypedResults.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Not open to agents yet",
                    detail: $"An agent's key cannot {action} a card yet; the owner does it from the board."));
            }

            return Act(id, number, action, request, context, database, tokens, host, refresher, time);
        };

    /// <summary>The title of the answer when the board does not offer the action.</summary>
    public static string NotOffered(int number) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"This is not offered for #{number}");

    private static async Task<Results<NoContent, ProblemHttpResult>> Act(
        Guid id,
        int number,
        string action,
        BoardActionRequest? request,
        HttpContext context,
        [FromServices] UserDb database,
        [FromServices] UserTokens tokens,
        [FromServices] ICodeHost host,
        [FromServices] ProjectRefresher refresher,
        [FromServices] TimeProvider time)
    {
        var userId = context.UserId();
        var cancellationToken = context.RequestAborted;
        if (!Actions.Contains(action, StringComparer.Ordinal))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such action", detail: $"The board's actions here are {string.Join(", ", Actions)}.");
        }

        if (await Find(database, userId, id, number, time.GetUtcNow(), cancellationToken) is not { } target)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such issue", detail: "You have no card or lane with that number on that project's board.");
        }

        var priority = request?.Priority;
        if (action == BoardActions.Priority && (priority is null || !Priorities.Contains(priority, StringComparer.Ordinal)))
        {
            return ActionEndpoints.Invalid("priority", $"must be one of {string.Join(", ", Priorities)}");
        }

        if (!target.Offered.Contains(action, StringComparer.Ordinal))
        {
            return ActionEndpoints.Conflict(NotOffered(number), "The board, as Dev flow last read it, does not offer it. Read the board again.");
        }

        var userToken = await tokens.For(userId, cancellationToken);
        if (userToken is not UserToken.Usable { Token: var access })
        {
            return ActionEndpoints.TokenProblem(userToken, context, time);
        }

        var wrote = false;
        foreach (var write in Writes(action, priority, target))
        {
            switch (await Apply(host, userId, access, target.Repository, number, write, cancellationToken))
            {
                case Outcome.Done:
                    wrote = true;
                    break;
                case Outcome.Refused { Status: var status, Message: var message }:
                    // A priority's first write may have landed, so what GitHub has is read.
                    if (wrote)
                    {
                        await ActionEndpoints.ReadAgain(refresher, target.ProjectId, userId, time, cancellationToken);
                    }

                    return ActionEndpoints.Conflict("GitHub refused the change", ActionEndpoints.HostSaid(status, message));
                case Outcome.Unavailable { RetryAt: var retryAt }:
                    // It may have been written before the answer was lost, so the project is read again.
                    await ActionEndpoints.ReadAgain(refresher, target.ProjectId, userId, time, cancellationToken);
                    return ActionEndpoints.Unavailable(context, time, retryAt, "It is not known whether the change was made; the project was read again.");
            }
        }

        // Done on GitHub: the read is asked for and goes on without this answer.
        ActionEndpoints.ReadSoon(refresher, target.ProjectId, userId);
        return TypedResults.NoContent();
    }

    /// <summary>
    /// What <paramref name="action"/> writes, in order, by the table in "Acting from the page" in
    /// devflow/README.md. A priority takes the other label off before it puts its own on, so a
    /// refusal between the two leaves it normal, never carrying both.
    /// </summary>
    internal static IReadOnlyList<BoardWrite> Writes(string action, string? priority, BoardTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return action switch
        {
            BoardActions.Start => [new BoardWrite.Put(target.PickupLabel)],
            BoardActions.BackToBacklog => [new BoardWrite.TakeOff(target.PickupLabel)],
            BoardActions.Hold => [new BoardWrite.Put(target.HoldLabel)],
            BoardActions.Release => [new BoardWrite.TakeOff(target.HoldLabel)],
            BoardActions.Review => [new BoardWrite.Put(target.ReviewLabel)],
            BoardActions.Unreview => [new BoardWrite.TakeOff(target.ReviewLabel)],
            BoardActions.Priority => priority switch
            {
                "high" => [new BoardWrite.TakeOff(Cards.CardPicker.LowPriority), new BoardWrite.Put(Cards.CardPicker.HighPriority)],
                "low" => [new BoardWrite.TakeOff(Cards.CardPicker.HighPriority), new BoardWrite.Put(Cards.CardPicker.LowPriority)],
                _ => [new BoardWrite.TakeOff(Cards.CardPicker.HighPriority), new BoardWrite.TakeOff(Cards.CardPicker.LowPriority)],
            },
            BoardActions.Done => [new BoardWrite.Close()],
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "not one of the board's actions here"),
        };
    }

    /// <summary>One write, as the caller: a label on is on, and a label off is off, whether it was
    /// before or not, since GitHub answers <c>404</c> for a label the issue does not carry, as
    /// "Drop" takes it.</summary>
    private static async Task<Outcome> Apply(ICodeHost host, Guid userId, UserAccessToken access, Repository repository, int number, BoardWrite write, CancellationToken cancellationToken) => write switch
    {
        BoardWrite.Put { Label: var label } => await host.Label(userId, access, repository, number, label, cancellationToken) switch
        {
            LabelResult.Added => new Outcome.Done(),
            LabelResult.Refused { Status: var status, Message: var message } => new Outcome.Refused(status, message),
            LabelResult.Unavailable { RetryAt: var retryAt } => new Outcome.Unavailable(retryAt),
            _ => throw new InvalidOperationException("a label result that is not one of the three"),
        },
        BoardWrite.TakeOff { Label: var label } => await host.Unlabel(userId, access, repository, number, label, cancellationToken) switch
        {
            UnlabelResult.Removed or UnlabelResult.Refused { Status: StatusCodes.Status404NotFound } => new Outcome.Done(),
            UnlabelResult.Refused { Status: var status, Message: var message } => new Outcome.Refused(status, message),
            UnlabelResult.Unavailable { RetryAt: var retryAt } => new Outcome.Unavailable(retryAt),
            _ => throw new InvalidOperationException("an unlabel result that is not one of the three"),
        },
        BoardWrite.Close => await host.Close(userId, access, repository, number, cancellationToken) switch
        {
            CloseResult.Closed => new Outcome.Done(),
            CloseResult.Refused { Status: var status, Message: var message } => new Outcome.Refused(status, message),
            CloseResult.Unavailable { RetryAt: var retryAt } => new Outcome.Unavailable(retryAt),
            _ => throw new InvalidOperationException("a close result that is not one of the three"),
        },
        _ => throw new InvalidOperationException("a board write that is not one of the three"),
    };

    /// <summary>
    /// The card or lane with the number on the caller's board, as stored now, with what it offers,
    /// and its project's repository and labels; null when the caller has no such project, or no
    /// lane or card with that number on its board. A lane is found by its parent's number before a
    /// card is.
    /// </summary>
    internal static async Task<BoardTarget?> Find(UserDb database, Guid userId, Guid projectId, int number, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await BoardStore.Read(database, userId, projectId, now, cancellationToken) is not { } board)
        {
            return null;
        }

        var offered = board.Lanes.FirstOrDefault(lane => lane.Number == number)?.Actions
            ?? board.Lanes.SelectMany(lane => lane.Cards).FirstOrDefault(card => card.Number == number)?.Actions;
        if (offered is null)
        {
            return null;
        }

        var project = await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<ProjectRow>(new CommandDefinition(
            """
            SELECT p.installation_id AS Installation, p.repository_id AS RepositoryId, p.owner AS Owner, p.name AS Name,
                   s.pickup_label AS PickupLabel, s.hold_label AS HoldLabel, s.review_label AS ReviewLabel
            FROM projects p JOIN project_settings s ON s.project_id = p.id
            WHERE p.id = @projectId
            """,
            new { projectId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return project is null
            ? null
            : new BoardTarget(projectId, new Repository(project.Installation, project.RepositoryId, project.Owner, project.Name), offered, project.PickupLabel, project.HoldLabel, project.ReviewLabel);
    }

    private sealed record ProjectRow(long Installation, long RepositoryId, string Owner, string Name, string PickupLabel, string HoldLabel, string ReviewLabel);

    /// <summary>What a write answered, whichever it was.</summary>
    private abstract record Outcome
    {
        public sealed record Done : Outcome;

        public sealed record Refused(int Status, string? Message) : Outcome;

        public sealed record Unavailable(DateTimeOffset? RetryAt) : Outcome;
    }
}

/// <summary>A card or lane the caller acts on, as stored, with what acting needs.</summary>
/// <param name="Offered">What the board offers for it now.</param>
internal sealed record BoardTarget(Guid ProjectId, Repository Repository, IReadOnlyList<string> Offered, string PickupLabel, string HoldLabel, string ReviewLabel);

/// <summary>One write an action makes on its issue, as the caller. A closed set.</summary>
internal abstract record BoardWrite
{
    private BoardWrite()
    {
    }

    /// <summary>The label put on.</summary>
    public sealed record Put(string Label) : BoardWrite;

    /// <summary>The label taken off.</summary>
    public sealed record TakeOff(string Label) : BoardWrite;

    /// <summary>The issue closed, as completed.</summary>
    public sealed record Close : BoardWrite;
}