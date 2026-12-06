using System.Globalization;

using Dapper;

using DevFlow.Protocol;

using Npgsql;

namespace DevFlow.Projects;

/// <summary>
/// A project's models and limits, as handing out work and judging a verdict read them, fresh each
/// time, so a change takes effect at the next decision; a run under way keeps what its job carried.
/// The values are Claude Code's aliases, which follow the newest model of each family. See
/// "Settings" and "Jobs" in devflow/README.md.
/// </summary>
/// <param name="ModelReading">The reading job's model.</param>
/// <param name="ModelBuilding">The model of a build, a fix, a conflict and a feature's fix.</param>
/// <param name="ModelReviewing">The model of a card's review and a feature's.</param>
/// <param name="Minutes">The longest a run may take.</param>
/// <param name="Turns">The most turns a run may take.</param>
/// <param name="BudgetUsd">The most a run may cost, in whole US dollars, which Claude Code enforces
/// as <c>--max-budget-usd</c>; on the subscription it is Claude Code's estimate.</param>
/// <param name="FixRoundsCard">The fix rounds a card's reviews may start.</param>
/// <param name="FixRoundsFeature">The fix rounds a whole feature's reviews may start.</param>
/// <param name="RunsOn">What the project's runs log in with, one of <see cref="Projects.RunsOn.Values"/>,
/// so a job carries the credential the project runs on as it was when the job was handed out.</param>
/// <param name="AgentsChangeCi">Whether agents may push changes to the project's
/// <c>.github/workflows/</c>, "Agents may change CI", read here so handing out a job reads it fresh
/// with the rest; nothing reads it yet, see <see cref="ProjectSettings.AgentsChangeCi"/>.</param>
/// <param name="CheckMinutes">The longest the project's check may take, which every job carries and
/// the worker ends a check at; a check, a trial and a recheck run for it alone, so it is their
/// run's minutes too.</param>
/// <param name="RerunFailedCi">Whether CI that failed on the head of a card's pull request or a
/// feature's is run again once before it waits for the owner, <c>rerun_failed_ci</c>, on by default
/// and outside every preset, read by <see cref="Merging.CiReruns"/>. See "Failed CI is run again
/// once" in devflow/README.md.</param>
public sealed record RunSettings(string ModelReading, string ModelBuilding, string ModelReviewing, int Minutes, int Turns, int BudgetUsd, int FixRoundsCard, int FixRoundsFeature, string RunsOn, bool AgentsChangeCi, int CheckMinutes, bool RerunFailedCi = true)
{
    /// <summary>The models a setting takes, Claude Code's aliases.</summary>
    public static readonly IReadOnlyList<string> Models = ["opus", "sonnet", "haiku"];

    /// <summary>What <see cref="Minutes"/> takes.</summary>
    public static readonly Range MinutesRange = new(10, 240);

    /// <summary>What <see cref="Turns"/> takes.</summary>
    public static readonly Range TurnsRange = new(20, 1000);

    /// <summary>What <see cref="BudgetUsd"/> takes.</summary>
    public static readonly Range BudgetUsdRange = new(1, 100);

    /// <summary>What <see cref="CheckMinutes"/> takes.</summary>
    public static readonly Range CheckMinutesRange = new(5, 120);

    /// <summary>What <see cref="FixRoundsCard"/> and <see cref="FixRoundsFeature"/> take.</summary>
    public static readonly Range RoundsRange = new(0, 10);

    /// <summary>A new project's, as the table's defaults make them.</summary>
    public static RunSettings Defaults { get; } = new("opus", "opus", "opus", 90, 200, 25, 3, 3, Projects.RunsOn.Subscription, AgentsChangeCi: false, CheckMinutes: 30);

    /// <summary>The model a job of <paramref name="kind"/> runs on.</summary>
    public string ModelFor(string kind) => kind switch
    {
        Job.Build or Job.Fix or Job.Conflict or Job.FeatureFix or Job.Setup => ModelBuilding,
        Job.Review or Job.FeatureReview => ModelReviewing,
        Job.Read => ModelReading,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No job of this kind runs a model"),
    };

    /// <summary>The limits a job carries: the project's minutes, turns and spend, and its check
    /// minutes.</summary>
    public JobLimits Limits => new(Turns, BudgetUsd, Minutes, CheckMinutes);

    /// <summary>The limits a job that runs only the check carries, a check, a trial or a recheck: no
    /// turns or spend, since it runs no agent, and the check's minutes as the run's.</summary>
    public JobLimits CheckLimits => new(0, 0m, CheckMinutes, CheckMinutes);

    /// <summary>The project's models and limits inside <paramref name="transaction"/>, which runs as
    /// the project's user; null when the user has no such project.</summary>
    public static async Task<RunSettings?> Read(NpgsqlTransaction transaction, Guid projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return await transaction.Connection!.QuerySingleOrDefaultAsync<RunSettings>(new CommandDefinition(
            """
            SELECT model_reading AS ModelReading, model_building AS ModelBuilding, model_reviewing AS ModelReviewing,
                   run_minutes AS Minutes, run_turns AS Turns, run_budget_usd AS BudgetUsd, fix_rounds_card AS FixRoundsCard, fix_rounds_feature AS FixRoundsFeature,
                   runs_on AS RunsOn, agents_change_ci AS AgentsChangeCi, check_minutes AS CheckMinutes, rerun_failed_ci AS RerunFailedCi
            FROM project_settings WHERE project_id = @projectId
            """,
            new { projectId },
            transaction,
            cancellationToken: cancellationToken));
    }

    /// <summary>A whole number setting's range, both ends included.</summary>
    public sealed record Range(int Least, int Most)
    {
        public bool Holds(int value) => value >= Least && value <= Most;

        /// <summary>Why a value outside it is refused.</summary>
        public string Problem => string.Create(CultureInfo.InvariantCulture, $"must be from {Least} to {Most}");

        /// <summary>Why <paramref name="value"/>, which may have a fraction, is refused, or null when
        /// it is a whole number in the range.</summary>
        public string? ProblemOf(decimal? value) => value switch
        {
            null => "is missing",
            { } number when decimal.IsInteger(number) && number >= Least && number <= Most => null,
            _ => string.Create(CultureInfo.InvariantCulture, $"must be a whole number from {Least} to {Most}"),
        };
    }
}