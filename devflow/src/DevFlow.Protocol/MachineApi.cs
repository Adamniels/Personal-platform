namespace DevFlow.Protocol;

/// <summary>
/// The machine API: where its routes are, and what the machine program sends and reads there, in
/// the JSON of <see cref="WorkerApi.Json"/>. The program calls <c>enroll</c> with a code and every
/// other route with its machine's key as <c>Authorization: Bearer dfm_…</c>. Here so the program,
/// <c>devflow-machine</c>, and Dev flow share one definition of it, as the worker does. See
/// "Machines" and "The machine program" in devflow/README.md.
/// </summary>
public static class MachineApi
{
    /// <summary>Where every machine route is.</summary>
    public const string Prefix = "/devflow/api/machine";

    /// <summary>A machine trades a code for its key, with an <see cref="EnrollRequest"/>, answered
    /// with an <see cref="EnrollAnswer"/>: the one machine route without a key.</summary>
    public const string EnrollPath = Prefix + "/enroll";

    /// <summary>A machine says what it is and runs, with a <see cref="MachineHelloRequest"/>,
    /// answered with a <see cref="MachineHelloAnswer"/>.</summary>
    public const string HelloPath = Prefix + "/hello";

    /// <summary>A machine reports what it runs and is told its slots, with a
    /// <see cref="MachineSyncRequest"/>, answered with a <see cref="MachineSyncAnswer"/>.</summary>
    public const string SyncPath = Prefix + "/sync";

    /// <summary>A machine asks for a new key for one of its slots, with an empty body, answered
    /// with a <see cref="SlotKeyAnswer"/>; the route's template.</summary>
    public const string SlotKeyRoute = Prefix + "/slots/{id:guid}/key";

    /// <summary>Where a machine asks for a new key for its slot <paramref name="slotId"/>.</summary>
    public static string SlotKeyPath(Guid slotId) => $"{Prefix}/slots/{slotId:D}/key";

    /// <summary>A machine asks, with its own key and an empty body, for the Tailscale key of the
    /// node beside the copy on one of its try slots, answered with a <see cref="TailscaleKeyAnswer"/>;
    /// the route's template.</summary>
    public const string SlotTailscaleRoute = Prefix + "/slots/{id:guid}/tailscale";

    /// <summary>Where a machine asks for the Tailscale key of its try slot <paramref name="slotId"/>.</summary>
    public static string SlotTailscalePath(Guid slotId) => $"{Prefix}/slots/{slotId:D}/tailscale";

    /// <summary>A machine reports that the Tailscale node beside a copy of a feature failed, with a
    /// <see cref="CopyNodeFailedRequest"/>; the route's template.</summary>
    public const string CopyNodeFailedRoute = Prefix + "/copies/{id:guid}/node-failed";

    /// <summary>Where a machine reports that the node of the copy <paramref name="copyId"/> failed.</summary>
    public static string CopyNodeFailedPath(Guid copyId) => $"{Prefix}/copies/{copyId:D}/node-failed";

    /// <summary>A machine fetches the recipe of one of its worker slots with its own key, as the
    /// worker's <see cref="WorkerApi.RecipePath"/> answers it, to build a worker's new image while
    /// the slot's old worker still holds a run and its key; the route's template.</summary>
    public const string SlotRecipeRoute = Prefix + "/slots/{id:guid}/recipe";

    /// <summary>Where a machine fetches the recipe of its slot <paramref name="slotId"/>.</summary>
    public static string SlotRecipePath(Guid slotId) => $"{Prefix}/slots/{slotId:D}/recipe";

    /// <summary>A machine reports that the image of a trial on one of its slots failed to build,
    /// with a <see cref="TrialBuildFailedRequest"/>; the route's template.</summary>
    public const string TrialBuildFailedRoute = Prefix + "/trials/{id:guid}/build-failed";

    /// <summary>Where a machine reports that the image of the trial <paramref name="trialId"/>
    /// failed to build.</summary>
    public static string TrialBuildFailedPath(Guid trialId) => $"{Prefix}/trials/{trialId:D}/build-failed";

    /// <summary>A machine reports that the image of a copy of a feature on its try slot failed to
    /// build, with a <see cref="TrialBuildFailedRequest"/>; the route's template.</summary>
    public const string CopyBuildFailedRoute = Prefix + "/copies/{id:guid}/build-failed";

    /// <summary>Where a machine reports that the image of the copy <paramref name="copyId"/> failed
    /// to build.</summary>
    public static string CopyBuildFailedPath(Guid copyId) => $"{Prefix}/copies/{copyId:D}/build-failed";

    /// <summary>Where a machine fetches the base image's build context, a gzipped tarball of
    /// <see cref="BaseContextDockerfile"/> and what it copies, to build
    /// <see cref="MachineSyncAnswer.BaseImage"/> itself when it lacks it.</summary>
    public const string BaseContextPath = Prefix + "/base-context";

    /// <summary>The header the base context is answered with, naming the image it builds,
    /// <c>DEVFLOW_WORKER_IMAGE</c>.</summary>
    public const string BaseImageHeader = "X-Devflow-Base-Image";

    /// <summary>The Dockerfile in the base context, at its path in the repository, which the
    /// machine builds with <c>-f</c>.</summary>
    public const string BaseContextDockerfile = "devflow/worker.Dockerfile";

    /// <summary>Where the install script and the program are downloaded, without a user or a key,
    /// since a machine has none before it is enrolled and neither file holds a secret; outside
    /// <see cref="Prefix"/>, so no machine route is ever open without a key.</summary>
    public const string DownloadPrefix = "/devflow/machine";

    /// <summary>The install script, devflow/machine/install.sh, which "Add a machine"'s commands
    /// pipe to <c>sh</c>.</summary>
    public const string InstallScriptPath = DownloadPrefix + "/install.sh";

    /// <summary>The runtimes the program is published for, a Mac and arm64 and x64 Linux, as its
    /// project's <c>RuntimeIdentifiers</c> lists them.</summary>
    public static readonly IReadOnlyList<string> ProgramRuntimes = ["osx-arm64", "linux-arm64", "linux-x64"];

    /// <summary>The file name the program for <paramref name="runtime"/> is served under.</summary>
    public static string ProgramFile(string runtime) => "devflow-machine-" + runtime;

    /// <summary>Where the program for <paramref name="runtime"/> is downloaded.</summary>
    public static string ProgramPath(string runtime) => $"{DownloadPrefix}/{ProgramFile(runtime)}";

    /// <summary>The header the program is answered with, its SHA-256 in lowercase hex, which what
    /// was downloaded is checked against before it runs.</summary>
    public const string ProgramSha256Header = "X-Devflow-Sha256";
}

/// <summary>What a machine reports when a trial's image failed to build. Nullable so Dev flow can
/// answer it missing with <c>422</c> naming it.</summary>
/// <param name="Output">The build's last lines, or why the recipe was refused.</param>
public sealed record TrialBuildFailedRequest(string? Output)
{
    /// <summary>The most characters the output has: a build's last 200 lines are rarely more, and a
    /// longer one keeps its end.</summary>
    public const int MostOutput = 100_000;

    /// <summary>The lines of a build's end a trial keeps, as many as a check's.</summary>
    public const int Lines = 200;
}

/// <summary>What asking for a try slot's Tailscale key answers, with <c>Cache-Control: no-store</c>.</summary>
/// <param name="Key">The secret of the owner's OAuth client with <c>?ephemeral=false&amp;preauthorized=true</c>
/// added, which the program hands the node through the <c>docker</c> process's environment alone, as
/// <c>TS_AUTHKEY</c>, and writes to no file, argument, label or log.</param>
/// <param name="Url">Where the copy's project answers inside its container, its commit's
/// <c>url</c>, which the node serves on 443.</param>
public sealed record TailscaleKeyAnswer(string Key, string Url);

/// <summary>What a machine reports when the Tailscale node beside a copy failed: it exited, or had
/// no name within its time. Nullable so Dev flow can answer it missing with <c>422</c>.</summary>
/// <param name="Reason">What it came to, in words, 1 to 500 characters, its last lines with the
/// key scrubbed from them.</param>
public sealed record CopyNodeFailedRequest(string? Reason)
{
    /// <summary>The most characters a reason has, as a copy's problem.</summary>
    public const int MostReason = 500;
}

/// <summary>What asking for a slot's key answers, the one time the key is ever sent.</summary>
/// <param name="Key">The slot's new key, <c>dfw_</c> and 43 characters, which the program hands
/// the worker it starts in the slot through its environment, and writes to no file. It replaces
/// the slot's last key at once.</param>
public sealed record SlotKeyAnswer(string Key);

/// <summary>
/// What the machine program sends to enrol. Each field is nullable so Dev flow can answer one that
/// is missing with <c>422</c> naming it, or, for the code, <c>401</c>, rather than a body it cannot
/// read.
/// </summary>
/// <param name="Code">The code "Add a machine" showed, <c>dfe_</c> and 22 characters.</param>
/// <param name="Name">The machine's name, such as its hostname, 1 to 255 characters.</param>
/// <param name="Os"><c>macos</c> or <c>linux</c>.</param>
/// <param name="Arch"><c>arm64</c> or <c>x64</c>.</param>
public sealed record EnrollRequest(string? Code, string? Name, string? Os, string? Arch);

/// <summary>What enrolling answers, the one time the key is ever sent.</summary>
/// <param name="MachineId">The machine's id.</param>
/// <param name="Key">The machine's key, <c>dfm_</c> and 43 characters, which the program keeps in
/// a file only its user can read.</param>
public sealed record EnrollAnswer(Guid MachineId, string Key);

/// <summary>What the machine program reports of itself, each time it says hello. Every field is
/// required, and nullable for the same reason as <see cref="EnrollRequest"/>'s.</summary>
/// <param name="Name">The machine's name, 1 to 255 characters.</param>
/// <param name="Os"><c>macos</c> or <c>linux</c>.</param>
/// <param name="Arch"><c>arm64</c> or <c>x64</c>.</param>
/// <param name="ProgramVersion">The program's version, its release, 1 to 255 characters.</param>
/// <param name="Docker"><c>running</c>, or why Docker is not, 1 to 255 characters.</param>
/// <param name="DockerMemoryBytes">The memory Docker has, its <c>MemTotal</c> in bytes, more than
/// zero; null when Docker is not running and so cannot say. The one field that may be
/// missing.</param>
/// <param name="UpdateProblem">Why the program could not update itself to Dev flow's release when
/// it last tried, 1 to <see cref="MostUpdateProblem"/> characters; null when it did not fail, as
/// every hello of a program on Dev flow's release says. May be left out.</param>
public sealed record MachineHelloRequest(string? Name, string? Os, string? Arch, string? ProgramVersion, string? Docker, long? DockerMemoryBytes = null, string? UpdateProblem = null)
{
    /// <summary>The most characters an update's problem has.</summary>
    public const int MostUpdateProblem = 500;
}

/// <summary>What <c>hello</c> answers.</summary>
/// <param name="Release">Dev flow's release, which the program compares with its own version, and
/// updates itself to when they differ.</param>
public sealed record MachineHelloAnswer(string Release);

/// <summary>
/// What the machine program reports each time it syncs: every container of its own it runs, those
/// it labelled with their slot, or that Docker could not list them. Each field is nullable so Dev
/// flow can answer one that is missing with <c>422</c> naming it.
/// </summary>
/// <param name="Listed">Whether Docker listed the containers this time. False while it cannot, such
/// as before Docker has started, and then <paramref name="Containers"/> is empty and Dev flow
/// deletes no slot, since its container may still be there. Required, so a sync that does not say
/// is refused rather than read as a machine running nothing.</param>
/// <param name="Containers">The containers, empty when it runs none or Docker could not list them;
/// at most <see cref="MostContainers"/>.</param>
/// <param name="Slots">How each slot stands on the machine, as the program last reconciled it, at
/// most <see cref="MostContainers"/>; a slot it says nothing of keeps what it last said. Null or
/// left out is none, as from a program from before it reconciled.</param>
public sealed record MachineSyncRequest(bool? Listed, IReadOnlyList<MachineContainer>? Containers, IReadOnlyList<MachineSlotReport>? Slots = null)
{
    /// <summary>The most containers one sync reports: eight workers of a project on a machine
    /// leave room for many projects. The most slots it reports, too.</summary>
    public const int MostContainers = 256;
}

/// <summary>How one slot stands on its machine, as the machine program reports it in
/// <c>sync</c>.</summary>
/// <param name="SlotId">The slot.</param>
/// <param name="State">One of <see cref="SlotStates"/>.</param>
/// <param name="Problem">What is wrong, for the owner to read, 1 to
/// <see cref="SlotStates.MostProblem"/> characters; null when nothing is.</param>
/// <param name="Address">For a try slot, the address of the Tailscale node beside its copy, as the
/// node answers its name: <c>https://</c> and a host ending in <c>.ts.net</c>; null for any other
/// slot and before the node has a name, and then left out.</param>
public sealed record MachineSlotReport(
    Guid? SlotId,
    string? State,
    string? Problem,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Address = null);

/// <summary>The states a slot is reported in, as the Workers card shows them. See "The machine
/// program" in devflow/README.md.</summary>
public static class SlotStates
{
    /// <summary>Its worker is being started: a key minted and the container run, not yet seen
    /// running.</summary>
    public const string Starting = "starting";

    /// <summary>Its project's recipe is being built into the image its worker runs.</summary>
    public const string Building = "building";

    /// <summary>Its worker is on an old recipe, base image or memory, and the image of the new one
    /// is being built while the old worker still runs, so the swap waits only for its run.</summary>
    public const string Rebuilding = "rebuilding";

    /// <summary>Its worker is on an old recipe, base image or memory and holds a run: it finishes
    /// that run, and is then removed and started again on the new one.</summary>
    public const string Replacing = "replacing";

    /// <summary>Its worker's container runs.</summary>
    public const string Running = "running";

    /// <summary>It waits for something outside it, such as the base image, and starts once that is
    /// there.</summary>
    public const string Waiting = "waiting";

    /// <summary>Starting its worker failed, for the reason in the problem.</summary>
    public const string Failed = "failed";

    /// <summary>Every state, in the order above.</summary>
    public static readonly IReadOnlyList<string> All = [Starting, Building, Rebuilding, Replacing, Running, Waiting, Failed];

    /// <summary>The most characters a problem has.</summary>
    public const int MostProblem = 500;
}

/// <summary>One container the machine program runs, as it reports it.</summary>
/// <param name="SlotId">The slot it was started for, from its <c>devflow.slot</c> label.</param>
/// <param name="State">Docker's state of it, such as <c>running</c> or <c>exited</c>, 1 to 255
/// characters.</param>
/// <param name="RecipeVersion">The recipe version it was built from, null for a setup worker,
/// which runs the base image itself.</param>
/// <param name="BaseImage">The base image it runs on, 1 to 255 characters.</param>
public sealed record MachineContainer(Guid? SlotId, string? State, string? RecipeVersion, string? BaseImage);

/// <summary>What <c>sync</c> answers: the machine's slots, as Dev flow wants them now.</summary>
/// <param name="BaseImage">The base image every worker runs on, <c>DEVFLOW_WORKER_IMAGE</c>.</param>
/// <param name="Slots">Every slot on the machine, wanted or not.</param>
public sealed record MachineSyncAnswer(string BaseImage, IReadOnlyList<MachineSlot> Slots);

/// <summary>One slot on the machine, the place of one worker of a project.</summary>
/// <param name="Id">The slot's id, which the program labels its container with and asks for its
/// key by.</param>
/// <param name="ProjectId">Its project.</param>
/// <param name="ProjectName">The project's name as containers are named,
/// <see cref="ContainerNames.Project"/>.</param>
/// <param name="Kind"><c>worker</c>, built from the project's recipe, <c>setup</c>, the base
/// image itself, which sets the project up, <c>trial</c>, built from the recipe at a trial's
/// commit, which runs that commit's one check, or <c>try</c>, built from the recipe at a copy's
/// commit, which runs that copy of a feature.</param>
/// <param name="Number">Its number among the project's slots of its kind on the machine, from
/// 1.</param>
/// <param name="Wanted">Whether a worker should run in it. A slot not wanted is kept until the
/// machine reports its container gone.</param>
/// <param name="MemoryGb">The memory its worker is given, in whole gigabytes, the project's
/// setting.</param>
/// <param name="RecipeVersion">The version of the project's recipe its worker is built from, as
/// Dev flow last read it; for a trial slot, the commit of the trial it is for; for a try slot, the
/// commit of its copy; null for a setup slot, for a project whose recipe is not read, and for a trial slot no trial wants.</param>
/// <param name="Busy">Whether a worker of the slot holds a run in progress, handed out and not
/// ended or found lost, so the program waits for it before replacing or removing it.</param>
/// <param name="Retry">Whether the owner pressed "Try again" on the slot since the last
/// <c>sync</c>, answered once: the program then tries again a build or a start that failed, at
/// once.</param>
/// <param name="Trial">For a trial slot, the trial it is for, which the program reports a build
/// that failed for; null for any other slot.</param>
/// <param name="Copy">For a try slot, the copy of a feature it is for, which the program reports a
/// build that failed for; null for any other slot.</param>
public sealed record MachineSlot(Guid Id, Guid ProjectId, string ProjectName, string Kind, int Number, bool Wanted, int MemoryGb, string? RecipeVersion, bool Busy, bool Retry = false, Guid? Trial = null, Guid? Copy = null);
/// <summary>
/// The address of a copy of a feature, the Tailscale node's beside it: shown and opened only when it
/// is <c>https</c> and its host ends in <c>.ts.net</c>, with no user, port, path, query or fragment,
/// so it is never another port of the platform's own name, whose cookies a browser would send it.
/// See "Trying a feature" in devflow/README.md.
/// </summary>
public static class TryAddress
{
    /// <summary>The ending every address's host has.</summary>
    public const string Domain = ".ts.net";

    /// <summary>Whether <paramref name="address"/> is a copy's address, at most 200 characters.</summary>
    public static bool IsOne(string? address) =>
        address is { Length: > 0 and <= 200 }
        && Uri.TryCreate(address, UriKind.Absolute, out var parsed)
        && parsed.Scheme == "https" && parsed.UserInfo.Length == 0 && parsed.IsDefaultPort
        && address == $"https://{parsed.Host}"
        && parsed.Host.Length > Domain.Length && parsed.Host.EndsWith(Domain, StringComparison.Ordinal);

    /// <summary>The address of a node whose name is <paramref name="dnsName"/>, as
    /// <c>tailscale status --json</c> answers it in <c>Self.DNSName</c>, such as
    /// <c>try-2.tail1234.ts.net.</c> once the name <c>try</c> was taken and got a number at its end;
    /// null for a name that makes no address.</summary>
    public static string? Of(string? dnsName)
    {
        if (dnsName is null)
        {
            return null;
        }

        var address = "https://" + dnsName.Trim().TrimEnd('.').ToLowerInvariant();
        return IsOne(address) ? address : null;
    }
}