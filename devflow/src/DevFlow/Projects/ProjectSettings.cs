using System.Text.Json;
using System.Text.Json.Serialization;

using Dapper;

using DevFlow.CodeHost;
using DevFlow.Merging;

using Npgsql;

using PlatformData;

namespace DevFlow.Projects;

/// <summary>
/// A project's settings, as the API answers them and picking cards reads them, with the preset they
/// match. Only the settings something reads; the design's others arrive with the parts that read
/// them. See "Cards" in
/// devflow/README.md and in devflow/docs/devflow-architecture.md.
/// </summary>
/// <param name="PickupLabel">A card is an open issue carrying it.</param>
/// <param name="HoldLabel">A card carrying it is held.</param>
/// <param name="AttentionLabel">What a card or an issue that needs the owner is marked
/// with.</param>
/// <param name="ReviewLabel">What marks a card, or a feature's parent and so every card of it, for
/// the owner's review, read on <c>sometimes</c>.</param>
/// <param name="OwnerTaskLabel">An issue carrying it is a step only the owner can do,
/// <c>owner_step</c>, never built or handed out, whoever put it on. Outside every preset.</param>
/// <param name="WaitsForOwner"><c>never</c>, <c>sometimes</c> or <c>always</c>: whether a card's
/// pull request waits for the owner, as the merge check reads it.</param>
/// <param name="WaitWhenMarked">On <c>sometimes</c>, whether a card marked with the review label
/// waits.</param>
/// <param name="WaitWhenPaths">On <c>sometimes</c>, whether a change touching a path on
/// <paramref name="WaitPaths"/> waits.</param>
/// <param name="WaitWhenDecision">On <c>sometimes</c>, whether a card whose agent marked a decision
/// for the owner waits.</param>
/// <param name="WaitPaths">The paths the owner wants to see, glob patterns as
/// <see cref="PathPatterns"/> reads them, in the order he gave them.</param>
/// <param name="TrustedLogins">The trusted accounts, the owner's linked login first, marked as his,
/// then the others; see <see cref="TrustedAccounts"/>.</param>
/// <param name="ModelReading">The model the reading job runs on, one of
/// <see cref="RunSettings.Models"/>.</param>
/// <param name="ModelBuilding">The model a build, a fix, a conflict and a feature's fix run
/// on.</param>
/// <param name="ModelReviewing">The model a card's review and a feature's run on.</param>
/// <param name="RunMinutes">The longest a run may take, in minutes.</param>
/// <param name="RunTurns">The most turns a run may take.</param>
/// <param name="RunBudgetUsd">The most a run may cost, in whole US dollars. Outside every
/// preset.</param>
/// <param name="FixRoundsCard">The fix rounds a card's reviews may start.</param>
/// <param name="FixRoundsFeature">The fix rounds a whole feature's reviews may start.</param>
/// <param name="Questions">Whether a card its reading found questions in waits for the owner's
/// answers, <c>needs_answers</c>, rather than going on the reader's recommendations.</param>
/// <param name="DailyTokenBudget">The tokens the project's runs may use in a day in the user's zone
/// before it starts nothing new until midnight, a whole number of millions; null for off, the
/// default. Outside every preset. See <see cref="Usage.DailyBudget"/>.</param>
/// <param name="RunsOn">What its runs log in with, one of <see cref="Projects.RunsOn.Values"/>, the
/// subscription by default. Outside every preset.</param>
/// <param name="ApiDailyUsd">Its daily cap on the API key, in whole US dollars, required on the key
/// and null on the subscription alone. Outside every preset. See <see cref="Usage.ApiCap"/>.</param>
/// <param name="AgentsChangeCi">Whether agents may push changes to the project's
/// <c>.github/workflows/</c>, off by default: "Agents may change CI". Outside every preset, so
/// turning it on is a choice of its own. Nothing reads it yet; the push key and the worker that will
/// are a later slice.</param>
/// <param name="CheckMinutes">The longest the project's check may take, in minutes,
/// <see cref="RunSettings.CheckMinutesRange"/>: "Longest check, minutes". Outside every
/// preset.</param>
/// <param name="RerunFailedCi">Whether CI that failed on the head of a card's or a feature's pull
/// request is run again once before it waits for the owner, on by default: "Run failed CI again
/// once". Outside every preset. Read with the run settings by <see cref="Merging.CiReruns"/>, which
/// also needs the installation to have granted the app Actions, <see cref="ActionsGrant"/>.</param>
/// <param name="WorkerMemoryGb">The memory each of its workers is given, its setup worker's too, in
/// whole gigabytes, <see cref="WorkerMemory"/>. Outside every preset, and saved from the Workers
/// card through its own route, <see cref="ProjectSettingsStore.SaveMemory"/>: the settings route
/// answers it but never changes it.</param>
public sealed record ProjectSettings(
    string PickupLabel,
    string HoldLabel,
    string AttentionLabel,
    string ReviewLabel,
    string OwnerTaskLabel,
    string WaitsForOwner,
    bool WaitWhenMarked,
    bool WaitWhenPaths,
    bool WaitWhenDecision,
    IReadOnlyList<string> WaitPaths,
    IReadOnlyList<TrustedLogin> TrustedLogins,
    string ModelReading,
    string ModelBuilding,
    string ModelReviewing,
    int RunMinutes,
    int RunTurns,
    int RunBudgetUsd,
    int FixRoundsCard,
    int FixRoundsFeature,
    bool Questions,
    long? DailyTokenBudget,
    string RunsOn,
    int? ApiDailyUsd = null,
    bool AgentsChangeCi = false,
    int CheckMinutes = 30,
    bool RerunFailedCi = true,
    int WorkerMemoryGb = WorkerMemory.Default)
{
    /// <summary>The preset these settings match, or <c>custom</c>, never stored; see
    /// <see cref="Presets"/>.</summary>
    public string Preset => Presets.Of(this);

    /// <summary>Whether the project's installation has granted what <see cref="AgentsChangeCi"/>
    /// needs, one of <see cref="Projects.CiGrant.Values"/>: read from the code host by the settings
    /// routes as they answer, never stored, and <see cref="Projects.CiGrant.Unread"/> until it is
    /// read. Not a setting: no preset, and no save, reads it.</summary>
    public string CiGrant { get; init; } = Projects.CiGrant.Unread;

    /// <summary>Whether the project's installation has granted what <see cref="RerunFailedCi"/>
    /// needs, Actions to write, one of <see cref="Projects.CiGrant.Values"/>: read from the code host
    /// by the settings routes as they answer, as <see cref="CiGrant"/> is, never stored, and
    /// <see cref="Projects.CiGrant.Unread"/> until it is read. Not a setting either.</summary>
    public string ActionsGrant { get; init; } = Projects.CiGrant.Unread;

    /// <summary>The most characters a label has, the most GitHub takes.</summary>
    public const int LongestLabel = 50;

    /// <summary>The values <see cref="WaitsForOwner"/> takes.</summary>
    public static readonly IReadOnlyList<string> WaitsValues = ["never", "sometimes", "always"];

    /// <summary>A new project's, as the table's defaults make them.</summary>
    public static ProjectSettings Defaults { get; } = new(
        "devflow", "devflow-hold", "devflow-attention", "devflow-review", "owner-task", "always", true, true, true, [], [],
        RunSettings.Defaults.ModelReading, RunSettings.Defaults.ModelBuilding, RunSettings.Defaults.ModelReviewing,
        RunSettings.Defaults.Minutes, RunSettings.Defaults.Turns, RunSettings.Defaults.BudgetUsd, RunSettings.Defaults.FixRoundsCard, RunSettings.Defaults.FixRoundsFeature, true, null, Projects.RunsOn.Subscription);
}

/// <summary>What <c>PUT /devflow/api/projects/{id}/settings</c> takes: all twenty-six, every
/// time, the trusted accounts as plain logins. The daily budget may be null, for off, but is never
/// left out: one left out is refused as the request's shape, so a client that does not know it never
/// switches a budget off by saving; and so are <c>agents_change_ci</c> and <c>rerun_failed_ci</c>,
/// so one never switches either by saving, and <c>owner_task_label</c> and <c>check_minutes</c>, so
/// one never puts their default back. The two switches are taken as any JSON value, so a value that
/// is not a boolean is refused naming it rather than as the request's shape. Memory per worker is not among them: a body that holds it is
/// read without it, see <see cref="WorkerMemory"/>.</summary>
public sealed record SettingsRequest(
    string? PickupLabel,
    string? HoldLabel,
    string? AttentionLabel,
    string? ReviewLabel,
    [property: JsonRequired] string? OwnerTaskLabel,
    string? WaitsForOwner,
    bool? WaitWhenMarked,
    bool? WaitWhenPaths,
    bool? WaitWhenDecision,
    IReadOnlyList<string?>? WaitPaths,
    IReadOnlyList<string?>? TrustedLogins,
    string? ModelReading,
    string? ModelBuilding,
    string? ModelReviewing,
    int? RunMinutes,
    int? RunTurns,
    decimal? RunBudgetUsd,
    int? FixRoundsCard,
    int? FixRoundsFeature,
    bool? Questions,
    [property: JsonRequired] long? DailyTokenBudget,
    string? RunsOn,
    decimal? ApiDailyUsd = null,
    [property: JsonRequired] JsonElement? AgentsChangeCi = null,
    [property: JsonRequired] int? CheckMinutes = null,
    [property: JsonRequired] JsonElement? RerunFailedCi = null)
{
    /// <summary>
    /// The settings, with the trusted accounts to store, or what is wrong with each field, by its
    /// name on the wire. A label is written, at most <see cref="ProjectSettings.LongestLabel"/>
    /// characters, with no space at either end and no comma, since GitHub's list of issues by label
    /// takes a comma separated list; and the five are different names, whatever their case, as
    /// GitHub's label names are. <c>waits_for_owner</c> is <c>never</c>, <c>sometimes</c> or
    /// <c>always</c>, exactly, and <c>sometimes</c> has at least one of its three conditions
    /// ticked. <c>wait_paths</c> is at most <see cref="PathPatterns.Most"/> patterns, each as
    /// <see cref="PathPatterns.Problem"/> has it; a pattern given twice is kept once.
    /// <c>trusted_logins</c> is a list of GitHub logins, each of GitHub's shape, that holds
    /// <paramref name="mine"/>, the owner's linked login, whatever its case, when he has one; a
    /// login given twice is kept once. Each model is one of <see cref="RunSettings.Models"/>, exactly;
    /// <c>run_minutes</c>, <c>run_turns</c>, <c>run_budget_usd</c>, <c>fix_rounds_card</c>,
    /// <c>fix_rounds_feature</c> and <c>check_minutes</c> are within <see cref="RunSettings"/>'s ranges. The spend is taken
    /// as any number, so that one with a fraction is refused naming it rather than as the request's
    /// shape, and must be whole. <c>questions</c> is given.
    /// <c>daily_token_budget</c> is null or as <see cref="Usage.DailyBudget.Holds"/> has it.
    /// <c>runs_on</c> is one of <see cref="Projects.RunsOn.Values"/>, exactly, and
    /// <c>api_daily_usd</c> as <see cref="Usage.ApiCap.ProblemOf"/> has it for that one, taken as any
    /// number so one with a fraction is refused naming it; whether an API key is given for one on
    /// the key is the store's, under the key's lock, see
    /// <see cref="ProjectSettingsStore.Save"/>. <c>agents_change_ci</c> and <c>rerun_failed_ci</c>
    /// are each <c>true</c> or <c>false</c>, and nothing else.
    /// </summary>
    public (ProjectSettings? Settings, TrustedAccounts? Trusted, Dictionary<string, string[]> Errors) Check(string? mine)
    {
        var errors = new Dictionary<string, string[]>();
        var labels = new (string Field, string? Value)[] { ("pickup_label", PickupLabel), ("hold_label", HoldLabel), ("attention_label", AttentionLabel), ("review_label", ReviewLabel), ("owner_task_label", OwnerTaskLabel) };
        var seen = new List<string>();
        foreach (var (field, value) in labels)
        {
            if (Label(value) is { } wrong)
            {
                errors[field] = [wrong];
            }
            else if (seen.Contains(value!, StringComparer.OrdinalIgnoreCase))
            {
                errors[field] = ["must be a different label from the other four"];
            }
            else
            {
                seen.Add(value!);
            }
        }

        var conditions = new (string Field, bool? Value)[] { ("wait_when_marked", WaitWhenMarked), ("wait_when_paths", WaitWhenPaths), ("wait_when_decision", WaitWhenDecision) };
        foreach (var (field, _) in conditions.Append((Field: "questions", Value: Questions)).Where(condition => condition.Value is null))
        {
            errors[field] = ["is missing"];
        }

        if (WaitsForOwner is null || !ProjectSettings.WaitsValues.Contains(WaitsForOwner, StringComparer.Ordinal))
        {
            errors["waits_for_owner"] = ["must be never, sometimes or always"];
        }
        else if (WaitsForOwner == "sometimes" && conditions.All(condition => condition.Value == false))
        {
            errors["waits_for_owner"] = ["must have at least one condition ticked on sometimes, which otherwise waits for nothing"];
        }

        if (Paths(WaitPaths) is { } wrongPaths)
        {
            errors["wait_paths"] = [wrongPaths];
        }

        if (Logins(TrustedLogins, mine) is { } wrongLogins)
        {
            errors["trusted_logins"] = [wrongLogins];
        }

        foreach (var (field, value) in new (string, string?)[] { ("model_reading", ModelReading), ("model_building", ModelBuilding), ("model_reviewing", ModelReviewing) })
        {
            if (value is null || !RunSettings.Models.Contains(value, StringComparer.Ordinal))
            {
                errors[field] = [$"must be {string.Join(", ", RunSettings.Models.SkipLast(1))} or {RunSettings.Models[^1]}"];
            }
        }

        foreach (var (field, value, range) in new (string, int?, RunSettings.Range)[]
        {
            ("run_minutes", RunMinutes, RunSettings.MinutesRange),
            ("run_turns", RunTurns, RunSettings.TurnsRange),
            ("fix_rounds_card", FixRoundsCard, RunSettings.RoundsRange),
            ("fix_rounds_feature", FixRoundsFeature, RunSettings.RoundsRange),
            ("check_minutes", CheckMinutes, RunSettings.CheckMinutesRange),
        })
        {
            if (value is not { } number || !range.Holds(number))
            {
                errors[field] = [value is null ? "is missing" : range.Problem];
            }
        }

        if (RunSettings.BudgetUsdRange.ProblemOf(RunBudgetUsd) is { } wrongSpend)
        {
            errors["run_budget_usd"] = [wrongSpend];
        }

        if (!Usage.DailyBudget.Holds(DailyTokenBudget))
        {
            errors["daily_token_budget"] = [Usage.DailyBudget.Problem];
        }

        if (RunsOn is null || !Projects.RunsOn.Values.Contains(RunsOn, StringComparer.Ordinal))
        {
            errors["runs_on"] = [$"must be {string.Join(", ", Projects.RunsOn.Values.SkipLast(1))} or {Projects.RunsOn.Values[^1]}"];
        }
        else if (Usage.ApiCap.ProblemOf(RunsOn, ApiDailyUsd) is { } wrongCap)
        {
            errors["api_daily_usd"] = [wrongCap];
        }

        foreach (var (field, value) in new (string, JsonElement?)[] { ("agents_change_ci", AgentsChangeCi), ("rerun_failed_ci", RerunFailedCi) })
        {
            if (value is not { ValueKind: JsonValueKind.True or JsonValueKind.False })
            {
                errors[field] = ["must be true or false"];
            }
        }

        if (errors.Count > 0)
        {
            return (null, null, errors);
        }

        var trusted = TrustedAccounts.Of(mine, TrustedLogins!.Select(login => login!));
        var paths = WaitPaths!.Select(pattern => pattern!).Distinct(StringComparer.Ordinal).ToList();
        return (
            new ProjectSettings(
                PickupLabel!, HoldLabel!, AttentionLabel!, ReviewLabel!, OwnerTaskLabel!, WaitsForOwner!, WaitWhenMarked!.Value, WaitWhenPaths!.Value, WaitWhenDecision!.Value, paths, trusted.Listed,
                ModelReading!, ModelBuilding!, ModelReviewing!, RunMinutes!.Value, RunTurns!.Value, (int)RunBudgetUsd!.Value, FixRoundsCard!.Value, FixRoundsFeature!.Value, Questions!.Value,
                DailyTokenBudget, RunsOn!, ApiDailyUsd is { } cap ? (int)cap : null, AgentsChangeCi: AgentsChangeCi!.Value.GetBoolean(), CheckMinutes: CheckMinutes!.Value,
                RerunFailedCi: RerunFailedCi!.Value.GetBoolean()),
            trusted,
            errors);
    }

    /// <summary>What is wrong with the list of paths, or null when nothing is: missing, longer than
    /// <see cref="PathPatterns.Most"/>, or the first pattern that breaks a rule.</summary>
    private static string? Paths(IReadOnlyList<string?>? patterns)
    {
        if (patterns is null)
        {
            return "is missing";
        }

        if (patterns.Count > PathPatterns.Most)
        {
            return $"must hold at most {PathPatterns.Most} patterns";
        }

        return patterns.Select(PathPatterns.Problem).FirstOrDefault(problem => problem is not null);
    }

    /// <summary>Why a list holding a login that is not GitHub's shape is refused.</summary>
    public static readonly string NotALogin =
        $"must hold GitHub logins only, each 1 to {TrustedAccounts.LongestLogin} letters, digits and single hyphens, with no hyphen at either end";

    /// <summary>What is wrong with the trusted accounts, or null when nothing is: a login that is
    /// not GitHub's shape, else the owner's own left out.</summary>
    private static string? Logins(IReadOnlyList<string?>? logins, string? mine)
    {
        if (logins is null)
        {
            return "is missing";
        }

        if (logins.Any(login => login is null || !TrustedAccounts.IsLogin(login)))
        {
            return NotALogin;
        }

        return mine is not null && !logins.Contains(mine, StringComparer.OrdinalIgnoreCase)
            ? $"must hold your own login, {mine}, which cannot be removed"
            : null;
    }

    /// <summary>What is wrong with a label, or null when nothing is.</summary>
    private static string? Label(string? value) => value switch
    {
        null => "is missing",
        _ when string.IsNullOrWhiteSpace(value) => "must be a label's name, not empty",
        { Length: > ProjectSettings.LongestLabel } => $"must be at most {ProjectSettings.LongestLabel} characters, as GitHub's labels are",
        _ when value.Trim().Length != value.Length => "must not start or end with a space",
        _ when value.Contains(',', StringComparison.Ordinal) => "must not hold a comma",
        _ when value.Any(char.IsControl) => "must not hold a control character",
        _ => null,
    };
}

/// <summary>
/// What <c>PUT /devflow/api/projects/{id}/run-settings</c> takes: the three models and the three
/// budgets alone, every time, checked by the same rules as <see cref="SettingsRequest"/>, so an agent
/// token at <c>everything</c> can change what a run costs and never what protects the owner, the
/// trusted accounts, the paths that wait for him, the labels and every other setting. The daily
/// budget and the API key's cap may be null, for off, but are never left out, which is refused as the
/// request's shape, so a client that does not know one never switches it off. See "Agents" in
/// devflow/README.md.
/// </summary>
public sealed record RunSettingsRequest(
    string? ModelReading,
    string? ModelBuilding,
    string? ModelReviewing,
    decimal? RunBudgetUsd,
    [property: JsonRequired] long? DailyTokenBudget,
    [property: JsonRequired] decimal? ApiDailyUsd)
{
    /// <summary>The change, or what is wrong with each field, by its name on the wire, by
    /// <see cref="SettingsRequest.Check(string?)"/>'s rules for these fields. <c>api_daily_usd</c>
    /// is checked against the project's stored <c>runs_on</c> by the store, under the row's lock,
    /// see <see cref="ProjectSettingsStore.SaveRun"/>.</summary>
    public (RunSettingsChange? Change, Dictionary<string, string[]> Errors) Check()
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var (field, value) in new (string, string?)[] { ("model_reading", ModelReading), ("model_building", ModelBuilding), ("model_reviewing", ModelReviewing) })
        {
            if (value is null || !RunSettings.Models.Contains(value, StringComparer.Ordinal))
            {
                errors[field] = [$"must be {string.Join(", ", RunSettings.Models.SkipLast(1))} or {RunSettings.Models[^1]}"];
            }
        }

        if (RunSettings.BudgetUsdRange.ProblemOf(RunBudgetUsd) is { } wrongSpend)
        {
            errors["run_budget_usd"] = [wrongSpend];
        }

        if (!Usage.DailyBudget.Holds(DailyTokenBudget))
        {
            errors["daily_token_budget"] = [Usage.DailyBudget.Problem];
        }

        return errors.Count > 0
            ? (null, errors)
            : (new RunSettingsChange(ModelReading!, ModelBuilding!, ModelReviewing!, (int)RunBudgetUsd!.Value, DailyTokenBudget, ApiDailyUsd), errors);
    }
}

/// <summary>The models and budgets <see cref="RunSettingsRequest"/> checked; the API key's cap still
/// to be checked against the stored <c>runs_on</c>.</summary>
public sealed record RunSettingsChange(string ModelReading, string ModelBuilding, string ModelReviewing, int RunBudgetUsd, long? DailyTokenBudget, decimal? ApiDailyUsd);

/// <summary>What saving a project's settings came to.</summary>
public enum SaveOutcome
{
    /// <summary>Saved.</summary>
    Saved,

    /// <summary>The user has no such project.</summary>
    NoProject,

    /// <summary>The settings use the API key, and the user has given none.</summary>
    NoApiKey,
}

/// <summary>A project's memory per worker: each of its workers is given it, its setup worker's too,
/// in whole gigabytes. A setting of the project, edited in the Workers card rather than on the
/// settings page, since it is about where the project runs. See "Workers" in
/// devflow/README.md.</summary>
public static class WorkerMemory
{
    /// <summary>A new project's, and every project's from before the setting.</summary>
    public const int Default = 2;

    /// <summary>What it takes, whole gigabytes.</summary>
    public static readonly RunSettings.Range Range = new(1, 16);
}

/// <summary>What <c>PUT /devflow/api/projects/{id}/worker-memory</c> takes, as any number so one
/// with a fraction is refused naming it rather than as the request's shape.</summary>
public sealed record WorkerMemoryRequest(decimal? WorkerMemoryGb);

/// <summary>What <c>PUT /devflow/api/projects/{id}/worker-memory</c> answers: the memory per worker
/// as saved.</summary>
public sealed record WorkerMemoryAnswer(int WorkerMemoryGb);

/// <summary>A project's settings in the database, through the door as the project's user.</summary>
public sealed class ProjectSettingsStore(UserDb database)
{
    /// <summary>The project's settings, or null when the user has no such project.</summary>
    public async Task<ProjectSettings?> Get(Guid userId, Guid projectId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => Read(transaction, projectId, cancellationToken), cancellationToken);

    /// <summary>The project's settings inside <paramref name="transaction"/>, the trusted accounts
    /// with the owner's linked login as it is now, whatever the link's state; or null when the user
    /// has no such project.</summary>
    public static async Task<ProjectSettings?> Read(NpgsqlTransaction transaction, Guid projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(
            """
            SELECT s.pickup_label AS PickupLabel, s.hold_label AS HoldLabel, s.attention_label AS AttentionLabel,
                   s.review_label AS ReviewLabel, s.owner_task_label AS OwnerTaskLabel, s.waits_for_owner AS WaitsForOwner, s.wait_when_marked AS WaitWhenMarked,
                   s.wait_when_paths AS WaitWhenPaths, s.wait_when_decision AS WaitWhenDecision, s.wait_paths AS WaitPaths,
                   s.trusted_logins AS TrustedLogins, a.login AS Mine, s.model_reading AS ModelReading,
                   s.model_building AS ModelBuilding, s.model_reviewing AS ModelReviewing, s.run_minutes AS RunMinutes,
                   s.run_turns AS RunTurns, s.run_budget_usd AS RunBudgetUsd, s.fix_rounds_card AS FixRoundsCard, s.fix_rounds_feature AS FixRoundsFeature,
                   s.questions AS Questions, s.daily_token_budget AS DailyTokenBudget, s.runs_on AS RunsOn,
                   s.api_daily_usd AS ApiDailyUsd, s.worker_memory_gb AS WorkerMemoryGb, s.agents_change_ci AS AgentsChangeCi,
                   s.check_minutes AS CheckMinutes, s.rerun_failed_ci AS RerunFailedCi
            FROM project_settings s
            LEFT JOIN github_accounts a ON a.user_id = s.user_id
            WHERE s.project_id = @projectId
            """,
            new { projectId },
            transaction,
            cancellationToken: cancellationToken));
        return row is null
            ? null
            : new ProjectSettings(
                row.PickupLabel, row.HoldLabel, row.AttentionLabel, row.ReviewLabel, row.OwnerTaskLabel, row.WaitsForOwner, row.WaitWhenMarked, row.WaitWhenPaths,
                row.WaitWhenDecision, row.WaitPaths, TrustedAccounts.Of(row.Mine, row.TrustedLogins).Listed, row.ModelReading, row.ModelBuilding,
                row.ModelReviewing, row.RunMinutes, row.RunTurns, row.RunBudgetUsd, row.FixRoundsCard, row.FixRoundsFeature, row.Questions, row.DailyTokenBudget, row.RunsOn, row.ApiDailyUsd, row.AgentsChangeCi,
                row.CheckMinutes, row.RerunFailedCi, row.WorkerMemoryGb);
    }

    /// <summary>The repository of the project, through the installation it is reached by, or null
    /// when the user has no such project.</summary>
    public async Task<Repository?> RepositoryOf(Guid userId, Guid projectId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<Repository?>(new CommandDefinition(
            "SELECT installation_id AS Installation, repository_id AS Id, owner AS Owner, name AS Name FROM projects WHERE id = @projectId",
            new { projectId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>The owner's linked login, whatever the link's state, or null without one.</summary>
    public async Task<string?> Mine(Guid userId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "SELECT login FROM github_accounts WHERE user_id = @userId",
            new { userId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>Replaces the project's settings with <paramref name="settings"/>, and its trusted
    /// accounts with <paramref name="trusted"/>'s others, never the owner's own; and, the first time
    /// it is saved while the setup's settings step waits, after the setup's pull request,
    /// <see cref="Setup.SetupStore.SettingsDueSql"/>, marks them accepted at <paramref name="now"/>,
    /// which does the step, whether the owner pressed "Accept" on a proposal or saved the panel. A
    /// save before then is kept but does not do it. See "Setting up a project" in
    /// devflow/README.md. Settings that use the API key are saved only while the user has one,
    /// read with a share lock on its row, so removing the key, which takes that row for update
    /// before it looks for projects on it, never passes a save that moves a project onto it. Memory
    /// per worker is left as it is, and answered as stored with
    /// <see cref="SaveOutcome.Saved"/>.</summary>
    public async Task<(SaveOutcome Outcome, int WorkerMemoryGb)> Save(Guid userId, Guid projectId, ProjectSettings settings, TrustedAccounts trusted, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(trusted);
        return await database.InUserTransaction(userId, async transaction =>
        {
            if (RunsOn.NeedsApiKey(settings.RunsOn) && !await ApiKeyHeld(transaction, userId, cancellationToken))
            {
                return (SaveOutcome.NoApiKey, 0);
            }

            return await Update(transaction, projectId, settings, trusted, now, cancellationToken) is { } memory ? (SaveOutcome.Saved, memory) : (SaveOutcome.NoProject, 0);
        }, cancellationToken);
    }

    /// <summary>
    /// Sets the project's three models and three budgets to <paramref name="change"/>, and nothing
    /// else: the trusted accounts, the paths, the labels and every other setting stay as stored, and
    /// it does not do the setup's settings step. The API key's cap is checked against the project's
    /// <c>runs_on</c> as stored, read with the row locked for update, so a full save that moves the
    /// project between the subscription and the key is never passed. Saved with no problem; not
    /// saved with none when the user has no such project; not saved with what is wrong with
    /// <c>api_daily_usd</c> otherwise.
    /// </summary>
    public async Task<(bool Saved, string? CapProblem)> SaveRun(Guid userId, Guid projectId, RunSettingsChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        return await database.InUserTransaction(userId, async transaction =>
        {
            var runsOn = await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                "SELECT runs_on FROM project_settings WHERE project_id = @projectId FOR UPDATE",
                new { projectId },
                transaction,
                cancellationToken: cancellationToken));
            if (runsOn is null)
            {
                return (false, (string?)null);
            }

            if (Usage.ApiCap.ProblemOf(runsOn, change.ApiDailyUsd) is { } wrong)
            {
                return (false, wrong);
            }

            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                UPDATE project_settings
                SET model_reading = @ModelReading, model_building = @ModelBuilding, model_reviewing = @ModelReviewing,
                    run_budget_usd = @RunBudgetUsd, daily_token_budget = @DailyTokenBudget, api_daily_usd = @apiDailyUsd
                WHERE project_id = @projectId
                """,
                new
                {
                    projectId,
                    change.ModelReading,
                    change.ModelBuilding,
                    change.ModelReviewing,
                    change.RunBudgetUsd,
                    change.DailyTokenBudget,
                    apiDailyUsd = change.ApiDailyUsd is { } cap ? (int?)cap : null,
                },
                transaction,
                cancellationToken: cancellationToken));
            return (true, (string?)null);
        }, cancellationToken);
    }

    /// <summary>Sets the project's memory per worker, already checked against
    /// <see cref="WorkerMemory.Range"/>; false when the user has no such project. It touches no
    /// other setting, and does not do the setup's settings step.</summary>
    public async Task<bool> SaveMemory(Guid userId, Guid projectId, int workerMemoryGb, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "UPDATE project_settings SET worker_memory_gb = @workerMemoryGb WHERE project_id = @projectId",
            new { projectId, workerMemoryGb },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken) > 0;

    /// <summary>Whether the user has an API key, its row held with a share lock until the
    /// transaction ends.</summary>
    private static async Task<bool> ApiKeyHeld(NpgsqlTransaction transaction, Guid userId, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            "SELECT user_id FROM api_keys WHERE user_id = @userId FOR SHARE",
            new { userId },
            transaction,
            cancellationToken: cancellationToken)) is not null;

    /// <summary>Writes every setting but memory per worker, and answers that as stored; null when
    /// the user has no such project.</summary>
    private static Task<int?> Update(NpgsqlTransaction transaction, Guid projectId, ProjectSettings settings, TrustedAccounts trusted, DateTimeOffset now, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
            $"""
            UPDATE project_settings
            SET pickup_label = @PickupLabel, hold_label = @HoldLabel, attention_label = @AttentionLabel, review_label = @ReviewLabel,
                owner_task_label = @OwnerTaskLabel,
                waits_for_owner = @WaitsForOwner, wait_when_marked = @WaitWhenMarked, wait_when_paths = @WaitWhenPaths,
                wait_when_decision = @WaitWhenDecision, wait_paths = @waitPaths, trusted_logins = @trustedLogins,
                model_reading = @ModelReading, model_building = @ModelBuilding, model_reviewing = @ModelReviewing,
                run_minutes = @RunMinutes, run_turns = @RunTurns, run_budget_usd = @RunBudgetUsd, fix_rounds_card = @FixRoundsCard, fix_rounds_feature = @FixRoundsFeature,
                questions = @Questions, daily_token_budget = @DailyTokenBudget, runs_on = @RunsOn, api_daily_usd = @ApiDailyUsd,
                agents_change_ci = @AgentsChangeCi, check_minutes = @CheckMinutes, rerun_failed_ci = @RerunFailedCi,
                accepted_at = coalesce(accepted_at, CASE WHEN EXISTS (SELECT 1 FROM projects p WHERE p.id = @projectId AND {Setup.SetupStore.SettingsDueSql}) THEN @now END)
            WHERE project_id = @projectId
            RETURNING worker_memory_gb
            """,
            new
            {
                projectId,
                settings.PickupLabel,
                settings.HoldLabel,
                settings.AttentionLabel,
                settings.ReviewLabel,
                settings.OwnerTaskLabel,
                settings.WaitsForOwner,
                settings.WaitWhenMarked,
                settings.WaitWhenPaths,
                settings.WaitWhenDecision,
                waitPaths = settings.WaitPaths.ToArray(),
                trustedLogins = trusted.Others.ToArray(),
                settings.ModelReading,
                settings.ModelBuilding,
                settings.ModelReviewing,
                settings.RunMinutes,
                settings.RunTurns,
                settings.RunBudgetUsd,
                settings.FixRoundsCard,
                settings.FixRoundsFeature,
                settings.Questions,
                settings.DailyTokenBudget,
                settings.RunsOn,
                settings.ApiDailyUsd,
                settings.AgentsChangeCi,
                settings.CheckMinutes,
                settings.RerunFailedCi,
                now,
            },
            transaction,
            cancellationToken: cancellationToken));

    /// <summary>Takes the project's settings as accepted, as they are, when they are not yet: for the
    /// fake worker only, which stands in for the owner's first save so a test of anything after
    /// setting up never meets the settings step. See <see cref="Jobs.FakeWorkerRun"/>.</summary>
    internal static async Task AcceptAsTheyAre(UserDb database, Guid userId, Guid projectId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "UPDATE project_settings SET accepted_at = @now WHERE project_id = @projectId AND accepted_at IS NULL",
            new { projectId, now },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);

    /// <summary>A row as read; with init properties, since Dapper maps an array column only to a
    /// property, as <see cref="Cards.CardStore"/>'s rows do.</summary>
    private sealed class Row
    {
        public string PickupLabel { get; init; } = "";
        public string HoldLabel { get; init; } = "";
        public string AttentionLabel { get; init; } = "";
        public string ReviewLabel { get; init; } = "";
        public string OwnerTaskLabel { get; init; } = "";
        public string WaitsForOwner { get; init; } = "";
        public bool WaitWhenMarked { get; init; }
        public bool WaitWhenPaths { get; init; }
        public bool WaitWhenDecision { get; init; }
        public string[] WaitPaths { get; init; } = [];
        public string[] TrustedLogins { get; init; } = [];
        public string? Mine { get; init; }
        public string ModelReading { get; init; } = "";
        public string ModelBuilding { get; init; } = "";
        public string ModelReviewing { get; init; } = "";
        public int RunMinutes { get; init; }
        public int RunTurns { get; init; }
        public int RunBudgetUsd { get; init; }
        public int FixRoundsCard { get; init; }
        public int FixRoundsFeature { get; init; }
        public bool Questions { get; init; }
        public long? DailyTokenBudget { get; init; }
        public string RunsOn { get; init; } = "";
        public int? ApiDailyUsd { get; init; }
        public int WorkerMemoryGb { get; init; }
        public bool AgentsChangeCi { get; init; }
        public int CheckMinutes { get; init; }
        public bool RerunFailedCi { get; init; }
    }
}