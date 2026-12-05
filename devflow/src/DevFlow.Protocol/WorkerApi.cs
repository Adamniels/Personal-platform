using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevFlow.Protocol;

/// <summary>
/// The worker API: where its routes are, and how their JSON is written, snake case as all of Dev
/// flow's is. A worker calls them with its project's key as <c>Authorization: Bearer dfw_…</c>.
/// See "Workers" and "The worker" in devflow/README.md.
/// </summary>
public static class WorkerApi
{
    /// <summary>Where every worker route is.</summary>
    public const string Prefix = "/devflow/api/worker";

    /// <summary>
    /// What a worker reports in <c>hello</c> for a version its image did not set. A worker started
    /// from the base image itself, as a setup run's is, reports it as its recipe version: it was
    /// built from no recipe, and is handed only a setup's jobs while its project needs one. See
    /// "Setting up a project" in devflow/README.md.
    /// </summary>
    public const string NoVersion = "unset";

    /// <summary>The project's recipe, its <c>.devflow/Dockerfile</c>, as text, which the machine
    /// program fetches with a slot's key to build the slot's worker.</summary>
    public const string RecipePath = Prefix + "/recipe";

    /// <summary>The recipe at <paramref name="commit"/>, a full commit id, rather than the default
    /// branch's: what a trial's worker is built from. See "Trying a recipe" in
    /// devflow/README.md.</summary>
    public static string RecipeAt(string commit) => $"{RecipePath}?commit={Uri.EscapeDataString(commit)}";

    /// <summary>Whether <paramref name="text"/> is a full commit id, 40 or 64 lowercase hex
    /// digits, the only way a recipe's commit is named.</summary>
    public static bool IsCommitId(string? text) =>
        text is { Length: 40 or 64 } && text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>The header the recipe's answer carries the commit it was read at in, the version
    /// the worker built from it reports.</summary>
    public const string RecipeVersionHeader = "X-Devflow-Recipe-Version";

    /// <summary>A worker introduces itself, with a <see cref="HelloRequest"/>.</summary>
    public const string HelloPath = Prefix + "/hello";

    /// <summary>A worker asks for work, with a <see cref="NextJobRequest"/>.</summary>
    public const string NextJobPath = Prefix + "/jobs/next";

    /// <summary>A fresh push key for the job, with a <see cref="PushKeyRequest"/>.</summary>
    public const string PushKeyRoute = Prefix + "/jobs/{id:guid}/push-key";

    /// <summary>The job has moved on, with a <see cref="ProgressRequest"/>.</summary>
    public const string ProgressRoute = Prefix + "/jobs/{id:guid}/progress";

    /// <summary>The job has ended, with a <see cref="ResultRequest"/>.</summary>
    public const string ResultRoute = Prefix + "/jobs/{id:guid}/result";

    /// <summary>The job's log lines so far and its heartbeat, with a <see cref="LogRequest"/>,
    /// answered with a <see cref="LogAnswer"/>.</summary>
    public const string LogRoute = Prefix + "/jobs/{id:guid}/log";

    public static string PushKeyPath(Guid jobId) => JobPath(jobId, "push-key");

    public static string ProgressPath(Guid jobId) => JobPath(jobId, "progress");

    public static string ResultPath(Guid jobId) => JobPath(jobId, "result");

    public static string LogPath(Guid jobId) => JobPath(jobId, "log");

    private static string JobPath(Guid jobId, string what) => $"{Prefix}/jobs/{jobId:D}/{what}";

    /// <summary>The JSON the worker writes and reads: snake case, numbers as numbers only, the
    /// options Dev flow serves with.</summary>
    public static JsonSerializerOptions Json { get; } = CreateJson();

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            NumberHandling = JsonNumberHandling.Strict,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}