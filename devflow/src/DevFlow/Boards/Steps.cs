using Dapper;

using DevFlow.Api;
using DevFlow.Projects;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

using Npgsql;

using PlatformAuth;

using PlatformData;

namespace DevFlow.Boards;

/// <summary>The feature a step is under, by its number and title.</summary>
public sealed record StepFeature(int Number, string Title);

/// <summary>
/// What <c>GET /devflow/api/projects/{id}/steps/{number}</c> answers: one of the owner's own steps
/// as its page shows it, read from what Dev flow stored, never from GitHub. Its title and its text
/// came from GitHub and are shown as text. See "Your step" in devflow/README.md.
/// </summary>
/// <param name="ProjectId">The project it is a step of.</param>
/// <param name="ProjectName">The project's repository's name.</param>
/// <param name="Owner">The repository's owner.</param>
/// <param name="Number">The step's issue number.</param>
/// <param name="Title">Its title as last read.</param>
/// <param name="WebUrl">Where its issue is on GitHub.</param>
/// <param name="Feature">The feature it is a step of, null for one on its own.</param>
/// <param name="Waits">What it waits for before it can be done, in the words the list says, by
/// <see cref="OwnerSteps.Of"/>; null when it can be done now, and once it is done.</param>
/// <param name="Done">Whether its issue is closed, so it is done.</param>
/// <param name="Text">What its issue says, the first <see cref="Cards.CardStore.MostStepText"/>
/// characters of it, as of its last read; null for a step that is an issue and no card, whose text
/// Dev flow does not keep, once it is done, and while <paramref name="NotTrusted"/> names
/// someone.</param>
/// <param name="NotTrusted">The first of the accounts that wrote it, its author and then each
/// editor, that is not a trusted account of the project now, judged as a card's are; null while
/// every one is, and when there is no text.</param>
public sealed record StepView(
    Guid ProjectId,
    string ProjectName,
    string Owner,
    int Number,
    string Title,
    Uri WebUrl,
    StepFeature? Feature,
    string? Waits,
    bool Done,
    string? Text,
    string? NotTrusted);

/// <summary>
/// One of the owner's own steps, its page's reads: the step as the board and the list of what needs
/// him place it, by <see cref="BoardStore.Facts"/> and <see cref="OwnerSteps.Of"/>, with the text
/// its card keeps, <c>cards.step_text</c>, shown only while every account that wrote it is trusted
/// now. Marking it done is the board's <c>done</c>, <see cref="BoardActing"/>.
/// </summary>
public static class Steps
{
    /// <summary>
    /// The step <paramref name="number"/> of the project, or null when the user has no such
    /// project, or the issue is none of the owner's steps: neither one open, a card in
    /// <c>owner_step</c> or an open issue carrying the owner step label, nor a closed issue that
    /// carries it.
    /// </summary>
    public static async Task<StepView?> Of(UserDb database, Guid userId, Guid projectId, int number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return await database.InUserTransaction(userId, transaction => Of(transaction, projectId, number, cancellationToken), cancellationToken);
    }

    private static async Task<StepView?> Of(NpgsqlTransaction transaction, Guid projectId, int number, CancellationToken cancellationToken)
    {
        if (await BoardStore.Facts(transaction, projectId, cancellationToken) is not { } facts
            || facts.Entries.FirstOrDefault(entry => entry.Number == number) is not { } step
            || !(step.IsOwnerStep || (step.IsDone && step.OwnerStepLabelled)))
        {
            return null;
        }

        var project = await transaction.Connection!.QuerySingleAsync<(string Owner, string Name)>(new CommandDefinition(
            "SELECT owner, name FROM projects WHERE id = @projectId",
            new { projectId },
            transaction,
            cancellationToken: cancellationToken));
        var featureNumber = step.Feature ?? (step.Parent is { } parent && facts.Features.Any(each => each.Number == parent) ? parent : null);
        var feature = facts.Features.FirstOrDefault(each => each.Number == featureNumber) is { } found ? new StepFeature(found.Number, found.Title) : null;
        var done = step.IsDone;
        var waits = done ? null : OwnerSteps.Of(facts.Features, facts.Entries).GetValueOrDefault(number);

        string? text = null;
        string? notTrusted = null;
        if (!done)
        {
            var kept = await transaction.Connection!.QuerySingleOrDefaultAsync<Kept>(new CommandDefinition(
                "SELECT step_text AS Text, step_writers AS Writers FROM cards WHERE project_id = @projectId AND number = @number AND state = @state AND step_text IS NOT NULL",
                new { projectId, number, state = Cards.CardStore.OwnerStep },
                transaction,
                cancellationToken: cancellationToken));
            if (kept is not null)
            {
                var trusted = Trusted(await ProjectSettingsStore.Read(transaction, projectId, cancellationToken));
                notTrusted = kept.Writers.FirstOrDefault(login => !trusted.Trusts(login));
                text = notTrusted is null ? kept.Text : null;
            }
        }

        return new StepView(projectId, project.Name, project.Owner, number, step.Title, new Uri(step.WebUrl), feature, waits, done, text, notTrusted);
    }

    /// <summary>The project's trusted accounts now, as picking judges a card's; nobody without its
    /// settings.</summary>
    private static TrustedAccounts Trusted(ProjectSettings? settings) => settings is null
        ? TrustedAccounts.Of(null, [])
        : TrustedAccounts.Of(
            settings.TrustedLogins.FirstOrDefault(login => login.Mine)?.Login,
            settings.TrustedLogins.Where(login => !login.Mine).Select(login => login.Login));

    public static IEndpointRouteBuilder MapSteps(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/devflow/api/projects/{id:guid}/steps/{number:int}", async Task<Results<Ok<StepView>, ProblemHttpResult>> (Guid id, int number, HttpContext context, [FromServices] UserDb database) =>
                await Of(database, context.UserId(), id, number, context.RequestAborted) is { } step
                    ? TypedResults.Ok(step)
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No such step", detail: "You have no step with that number in that project."))
            .RequireAuthorization(PlatformAuthPolicies.ApiAtRead)
            .WithName("getStep")
            .WithSummary("One of the caller's own steps, with what to do")
            .WithDescription("One of the caller's own steps as the board and GET /devflow/api/waiting place it: a card in owner_step, an open issue carrying the owner step label, or such an issue closed, which is done. Its project_id, project_name and owner, its number, title and web_url, its feature, number and title, null for one on its own, waits, what it waits for in words, null when it can be done now and once it is done, done, whether its issue is closed, text, what its issue says, at most 20,000 characters, as of its last read, null for an issue that is no card, once it is done, and while not_trusted names someone, and not_trusted, the first of its author and its editors that is not a trusted account of the project now, null while all are. Read from what Dev flow stored, never from GitHub; text and title are to be shown as text. Marking it done is actOnBoard's done. 404 for a project the caller does not have, or an issue that is none of the caller's steps. Without a valid token, 401 with an empty body.")
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    /// <summary>A step's kept text, set by property: Dapper reads <c>text[]</c> as an array no
    /// constructor parameter matches.</summary>
    private sealed class Kept
    {
        public string Text { get; init; } = "";

        public string[] Writers { get; init; } = [];
    }
}