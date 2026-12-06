using System.Net;
using System.Text;
using System.Text.Json.Nodes;

using DevFlow.Protocol;

using static DevFlow.Machine.Tests.Reconciling;
using static DevFlow.Machine.Tests.Support;

namespace DevFlow.Machine.Tests;

/// <summary>
/// The worker host over Docker, against the fake <c>docker</c> and a recipe route of its own: a
/// worker slot's recipe fetched with its key and built FROM the base image once per version and
/// base, or ahead of a replacement with the machine's key, the worker started with its labels, its
/// memory and its key in the environment alone, a container in the way that is not the program's
/// left alone, and a project's images no container uses removed. See "The machine program" in
/// devflow/README.md.
/// </summary>
public sealed class DockerWorkerHostTests : IDisposable
{
    private const string Url = "http://host.docker.internal:9080";
    /// <summary>The first 12 of the recipe's version, then the first 12 of the SHA-256 of
    /// <see cref="Reconciling.Base"/>'s name.</summary>
    private const string Tag = "devflow-fodr:0123456789ab-9ed505509bcb";
    private const string Dockerfile = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get install -y ripgrep\n";

    private readonly FakeDocker _docker = new();
    private readonly RecipeServer _recipes = new();
    private readonly HttpClient _http;
    private readonly DockerWorkerHost _host;
    private int _building;

    public DockerWorkerHostTests()
    {
        _http = MachineClient.CreateHttpClient(new Uri("http://127.0.0.1:9080"), "dfm_the_machines_own_key", _recipes);
        _host = new DockerWorkerHost(_docker.Cli, new MachineClient(_http), Url);
        _docker.HasImage(Base);
    }

    public void Dispose()
    {
        _http.Dispose();
        _recipes.Dispose();
        _docker.Dispose();
    }

    private Task<StartOutcome> Start(MachineSlot slot, string key) => _host.Start(slot, Base, key, () => _building++, Ct);

    private IEnumerable<string[]> Calls(string command) => _docker.Calls.Where(call => call[0] == command);

    [Fact]
    public async Task TheRecipeIsBuiltFromTheBase()
    {
        var first = Worker(1);
        var second = Worker(2);

        Assert.IsType<StartOutcome.Started>(await Start(first, "dfw_first"));
        Assert.IsType<StartOutcome.Started>(await Start(second, "dfw_second"));

        // Fetched with each slot's own key, never the machine's.
        Assert.Equal(["Bearer dfw_first", "Bearer dfw_second"], _recipes.Keys);
        // Built once, from standard input with no context, FROM the base at the header's version.
        var build = Assert.Single(Calls("build"));
        Assert.Equal(
            ["build", "--build-arg", $"DEVFLOW_BASE={Base}", "--build-arg", $"DEVFLOW_RECIPE_VERSION={Recipe}", "-t", Tag, "-"],
            build);
        Assert.Equal(Dockerfile, _docker.BuildInput);
        Assert.Equal(1, _building);
        // Both run the image it built.
        Assert.All(Calls("run"), run => Assert.Equal(Tag, run[^1]));
        Assert.Equal(2, Calls("run").Count());
    }

    [Fact]
    public async Task AWorkerIsStartedLabelledWithItsKeyInTheEnvironment()
    {
        var slot = Worker(1) with { MemoryGb = 4 };
        const string Key = "dfw_5hA2xQz0w8T1pLmNcVbXyR3sD4fG6hJ7kL9mN0oP1qR";

        Assert.IsType<StartOutcome.Started>(await Start(slot, Key));

        var run = Assert.Single(Calls("run"));
        Assert.Equal(
            [
                "run", "-d", "--name", "devflow-fodr-1",
                "--label", "devflow.managed=true",
                "--label", $"devflow.slot={slot.Id}",
                "--label", $"devflow.recipe_version={Recipe}",
                "--label", $"devflow.base_image={Base}",
                "--label", "devflow.memory_gb=4",
                "--restart", "unless-stopped",
                "--memory", "4g",
                "--shm-size", "1g",
                "--add-host", "host.docker.internal:host-gateway",
                "-e", $"DEVFLOW_URL={Url}",
                "-e", "DEVFLOW_PROJECT_KEY",
                Tag,
            ],
            run);
        // The key reached docker through its environment, and is in no argument of any call and
        // no file.
        Assert.Equal([("devflow-fodr-1", Key)], _docker.RunKeys);
        Assert.DoesNotContain(_docker.Calls.SelectMany(call => call), argument => argument.Contains(Key, StringComparison.Ordinal));
        Assert.DoesNotContain(_docker.Files, file => file.Text.Contains(Key, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AWorkerStartsWithShmForChromium()
    {
        // Docker's default /dev/shm is 64 MB, which Chromium in a project's e2e tests can fill.
        Assert.IsType<StartOutcome.Started>(await Start(Worker(1), "dfw_worker"));
        Assert.IsType<StartOutcome.Started>(await Start(SetupSlot(), "dfw_setup"));

        var runs = Calls("run").ToList();
        Assert.Equal(2, runs.Count);
        Assert.All(runs, run =>
        {
            var at = Array.IndexOf(run, "--shm-size");
            Assert.True(at > 0, "docker run has no --shm-size");
            Assert.Equal("1g", run[at + 1]);
        });
    }

    [Fact]
    public async Task TheCacheIsEmptiedOnRebuild()
    {
        // A check's cache, DEVFLOW_CACHE_DIR, is in the worker container's own filesystem, so it
        // lives as long as the container and no longer: no volume, mount or tmpfs could carry it to
        // another container, and the base image declares no volume Docker would make one of.
        var slot = Worker(1);
        Assert.IsType<StartOutcome.Started>(await Start(slot, "dfw_first"));

        // Rebuilt or replaced, the worker's container is removed and a new one run from the image,
        // never the old one started again.
        await _host.Remove(new HostedWorker(slot.Id, "devflow-fodr-1", "running", Recipe, Base, slot.MemoryGb), Ct);
        Assert.IsType<StartOutcome.Started>(await Start(slot, "dfw_second"));

        Assert.Equal(["run", "rm", "run"], _docker.Calls.Select(call => call[0]).Where(command => command is "run" or "rm" or "start" or "restart" or "commit" or "create"));
        Assert.Equal(["rm", "-f", "devflow-fodr-1"], Assert.Single(Calls("rm")));
        Assert.All(Calls("run"), run => Assert.DoesNotContain(run, argument =>
            argument is "-v" or "--volume" or "--mount" or "--tmpfs" or "--volumes-from"
            || argument.StartsWith("--volume=", StringComparison.Ordinal)
            || argument.StartsWith("--mount=", StringComparison.Ordinal)
            || argument.StartsWith("--tmpfs=", StringComparison.Ordinal)
            || argument.StartsWith("--volumes-from=", StringComparison.Ordinal)));
        var image = await File.ReadAllLinesAsync(DevFlow.Tests.Repository.Path("devflow", "worker.Dockerfile"), Ct);
        Assert.DoesNotContain(image, line => line.TrimStart().StartsWith("VOLUME", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ANameInTheWayIsReportedNotRemoved()
    {
        _docker.Named("devflow-fodr-1", ("com.docker.compose.project", "fodr"));

        var outcome = await Start(Worker(1), "dfw_key");

        Assert.Equal(new StartOutcome.Problem(SlotStates.Failed, "A container named devflow-fodr-1 that Dev flow did not start is in the way"), outcome);
        Assert.Empty(Calls("rm"));
        Assert.Empty(Calls("run"));

        // One the program started, though it lost its slot's label, is its own to replace.
        _docker.Named("devflow-fodr-1", ("devflow.managed", "true"));

        Assert.IsType<StartOutcome.Started>(await Start(Worker(1), "dfw_key"));
        Assert.Equal(["rm", "-f", "devflow-fodr-1"], Assert.Single(Calls("rm")));
        Assert.Single(Calls("run"));
    }

    [Fact]
    public async Task AnotherSlotsWorkerUnderTheNameIsInTheWay()
    {
        // Two projects of the same name, such as alice/fodr and bob/fodr, on one machine: the
        // other's worker is the program's, but its slot's to remove by the reconcile rules, never
        // this one's, even while it holds a run.
        var other = Guid.CreateVersion7();
        _docker.Named("devflow-fodr-1", ("devflow.managed", "true"), ("devflow.slot", other.ToString()));

        var outcome = await Start(Worker(1), "dfw_key");

        Assert.Equal(new StartOutcome.Problem(SlotStates.Failed, "A container named devflow-fodr-1 that Dev flow started for another slot is in the way"), outcome);
        Assert.Empty(Calls("rm"));
        Assert.Empty(Calls("run"));
        Assert.Equal(0, _building);

        // One left by this slot's own last worker is replaced.
        var slot = Worker(1);
        _docker.Named("devflow-fodr-1", ("devflow.managed", "true"), ("devflow.slot", slot.Id.ToString()));

        Assert.IsType<StartOutcome.Started>(await Start(slot, "dfw_key"));
        Assert.Equal(["rm", "-f", "devflow-fodr-1"], Assert.Single(Calls("rm")));
        Assert.Single(Calls("run"));
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, "Line 3 of .devflow/Dockerfile is COPY . /app.")]
    [InlineData(HttpStatusCode.NotFound, "This repository has no .devflow/Dockerfile")]
    public async Task ARefusedRecipeIsTheSlotsProblem(HttpStatusCode status, string detail)
    {
        _recipes.Status = status;
        _recipes.Detail = detail;

        Assert.Equal(new StartOutcome.Problem(SlotStates.Failed, detail), await Start(Worker(1), "dfw_key"));
        Assert.Empty(Calls("build"));
        Assert.Empty(Calls("run"));
    }

    [Fact]
    public async Task DevFlowAwayForTheRecipeIsAWait()
    {
        _recipes.Status = HttpStatusCode.ServiceUnavailable;
        _recipes.Detail = "Try again in a moment.";

        var outcome = Assert.IsType<StartOutcome.Problem>(await Start(Worker(1), "dfw_key"));

        Assert.Equal(SlotStates.Waiting, outcome.State);
        Assert.Contains("503", outcome.Text, StringComparison.Ordinal);
        Assert.Empty(Calls("run"));
    }

    [Fact]
    public async Task AFailedBuildIsTheSlotsProblemWithItsLastLines()
    {
        // BuildKit's progress, then its error: 24 lines, of which the last 20 are kept.
        var lines = Enumerable.Range(1, 22).Select(line => $"#5 {line}.0 step {line}").Append("#5 ERROR: process did not complete").Append("ERROR: failed to build: exit code: 100").ToList();
        _docker.Fails("build", string.Join('\n', lines));

        var outcome = await Start(Worker(1), "dfw_key");

        Assert.Equal(new StartOutcome.Problem(SlotStates.Failed, string.Join('\n', lines.TakeLast(20))), outcome);
        Assert.Empty(Calls("run"));

        // Longer than a problem holds, its end is kept, where the error is.
        var long_ = Enumerable.Range(1, 20).Select(line => $"#5 {line}.0 {new string('x', 40)}").Append("ERROR: failed to build").ToList();
        _docker.Fails("build", string.Join('\n', long_));

        var cut = Assert.IsType<StartOutcome.Problem>(await Start(Worker(1), "dfw_key"));

        Assert.Equal(SlotStates.MostProblem, cut.Text.Length);
        Assert.EndsWith("\nERROR: failed to build", cut.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABuildAheadFetchesTheRecipeWithTheMachinesKey()
    {
        var slot = Worker(1, busy: true);

        Assert.Null(await _host.Build(slot, Base, () => _building++, Ct));

        // The machine's own key, at the slot's machine route: no slot key is minted, so the busy
        // worker keeps its own.
        Assert.Equal([MachineApi.SlotRecipePath(slot.Id)], _recipes.Paths);
        Assert.Equal(["Bearer dfm_the_machines_own_key"], _recipes.Keys);
        Assert.Equal(
            ["build", "--build-arg", $"DEVFLOW_BASE={Base}", "--build-arg", $"DEVFLOW_RECIPE_VERSION={Recipe}", "-t", Tag, "-"],
            Assert.Single(Calls("build")));
        Assert.Equal(1, _building);
        Assert.Empty(Calls("run"));

        // Built, the start that follows builds nothing.
        Assert.IsType<StartOutcome.Started>(await Start(slot, "dfw_new"));
        Assert.Single(Calls("build"));
        Assert.Equal(Tag, Assert.Single(Calls("run"))[^1]);

        // A new base is a new image, even of the same recipe.
        const string NewBase = "platform-hosted/devflow-worker:2026.12.06";
        _docker.HasImage(NewBase);
        Assert.Null(await _host.Build(slot, NewBase, () => _building++, Ct));
        var rebuilt = Calls("build").Last();
        Assert.Equal($"DEVFLOW_BASE={NewBase}", rebuilt[2]);
        Assert.NotEqual(Tag, rebuilt[^2]);
        Assert.StartsWith("devflow-fodr:0123456789ab-", rebuilt[^2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABuildAheadThatFailsIsTheSlotsProblem()
    {
        _docker.Fails("build", "#5 [2/2] RUN apt-get install -y ripgrep\nERROR: failed to build: exit code: 100");

        var problem = await _host.Build(Worker(1), Base, () => _building++, Ct);

        Assert.Equal(new StartOutcome.Problem(SlotStates.Failed, "#5 [2/2] RUN apt-get install -y ripgrep\nERROR: failed to build: exit code: 100"), problem);

        // A refused recipe too, and Dev flow away is a wait.
        _recipes.Status = HttpStatusCode.UnprocessableEntity;
        _recipes.Detail = "Line 3 of .devflow/Dockerfile is COPY . /app.";
        Assert.Equal(new StartOutcome.Problem(SlotStates.Failed, _recipes.Detail), await _host.Build(Worker(1), Base, () => _building++, Ct));
        _recipes.Status = HttpStatusCode.ServiceUnavailable;
        Assert.Equal(SlotStates.Waiting, (await _host.Build(Worker(1), Base, () => _building++, Ct))?.State);
    }

    [Fact]
    public async Task ASetupSlotBuildsNothingAhead()
    {
        Assert.Null(await _host.Build(SetupSlot(), Base, () => _building++, Ct));

        Assert.Empty(_recipes.Keys);
        Assert.Empty(_docker.Calls);
    }

    [Fact]
    public async Task OldImagesOfAProjectAreRemoved()
    {
        const string Old = "devflow-fodr:fedcba987654-9ed505509bcb";
        const string OldBase = "devflow-fodr:0123456789ab-ceae12d75a08";
        const string Another = "devflow-fodr-web:fedcba987654-9ed505509bcb";
        _docker.HasImage(Tag).HasImage(Old).HasImage(OldBase).HasImage(Another);
        // The worker just started runs Tag; a container of the owner's runs OldBase.
        _docker.ImagesInUse(Tag, OldBase, "postgres:18");

        await _host.RemoveUnusedImages("fodr", Ct);

        // Only the project's own tag that no container uses, never another project's, and never
        // the base image.
        Assert.Equal([["image", "rm", Old]], Calls("image").Where(call => call[1] == "rm"));
        Assert.False(await _docker.Cli.ImageExists(Old, Ct));
        Assert.True(await _docker.Cli.ImageExists(Tag, Ct));
        Assert.True(await _docker.Cli.ImageExists(OldBase, Ct));
        Assert.True(await _docker.Cli.ImageExists(Another, Ct));
        Assert.True(await _docker.Cli.ImageExists(Base, Ct));

        // Docker failing is the host failing, with why.
        _docker.HasImage(Old).Fails("image-rm", "Error response from daemon: conflict: unable to remove repository reference");
        var failed = await Assert.ThrowsAsync<HostFailedException>(() => _host.RemoveUnusedImages("fodr", Ct));
        Assert.Contains("conflict", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItListsAndRemovesItsOwn()
    {
        var slot = Guid.CreateVersion7();
        _docker.Containers(
            FakeDocker.Container("devflow-fodr-1", "exited", Tag,
                ("devflow.managed", "true"), ("devflow.slot", slot.ToString()), ("devflow.recipe_version", Recipe), ("devflow.base_image", Base), ("devflow.memory_gb", "4")),
            FakeDocker.Container("devflow-fodr-2", "running", Tag,
                ("devflow.managed", "true"), ("devflow.slot", slot.ToString()), ("devflow.recipe_version", Recipe), ("devflow.base_image", Base), ("devflow.memory_gb", "lots")));

        var workers = await _host.Workers(Ct);
        var worker = workers[0];
        Assert.Equal(new HostedWorker(slot, "devflow-fodr-1", "exited", Recipe, Base, 4), worker);
        // A memory label that is no number is none, so the worker is not its slot's.
        Assert.Null(workers[1].MemoryGb);
        Assert.True(await _host.HasBaseImage(Base, Ct));
        Assert.False(await _host.HasBaseImage("platform-hosted/devflow-worker:2026.12.01", Ct));

        await _host.Remove(worker, Ct);
        Assert.Equal(["rm", "-f", "devflow-fodr-1"], Assert.Single(Calls("rm")));

        // Docker failing is the host failing, with why.
        _docker.Fails("rm", "Error response from daemon: cannot remove container: permission denied");
        var failed = await Assert.ThrowsAsync<HostFailedException>(() => _host.Remove(worker, Ct));
        Assert.Contains("permission denied", failed.Message, StringComparison.Ordinal);
    }
}

/// <summary>
/// The recipe route, answering as Dev flow does: the recipe as text with its version in
/// <see cref="WorkerApi.RecipeVersionHeader"/>, or a problem with its detail. Records the
/// <c>Authorization</c> each request carried.
/// </summary>
internal sealed class RecipeServer : HttpMessageHandler
{
    private readonly List<string> _keys = [];
    private readonly List<string> _paths = [];

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public string Recipe { get; set; } = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get install -y ripgrep\n";

    public string Version { get; set; } = Reconciling.Recipe;

    public string Detail { get; set; } = "";

    /// <summary>The path of each request, in order.</summary>
    public IReadOnlyList<string> Paths
    {
        get
        {
            lock (_keys)
            {
                return [.. _paths];
            }
        }
    }

    /// <summary>The <c>Authorization</c> of each request, in order.</summary>
    public IReadOnlyList<string> Keys
    {
        get
        {
            lock (_keys)
            {
                return [.. _keys];
            }
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.Equal(HttpMethod.Get, request.Method);
        // The worker's route with a slot's key, or the machine's for one of its slots.
        var path = request.RequestUri!.AbsolutePath;
        Assert.True(
            path == WorkerApi.RecipePath || (path.StartsWith(MachineApi.Prefix + "/slots/", StringComparison.Ordinal) && path.EndsWith("/recipe", StringComparison.Ordinal)),
            path);
        lock (_keys)
        {
            _paths.Add(path);
            _keys.Add(request.Headers.Authorization?.ToString() ?? "");
        }

        var response = new HttpResponseMessage(Status);
        if (Status == HttpStatusCode.OK)
        {
            response.Content = new StringContent(Recipe, Encoding.UTF8, "text/plain");
            response.Headers.Add(WorkerApi.RecipeVersionHeader, Version);
        }
        else
        {
            response.Content = new StringContent(
                new JsonObject { ["title"] = "No recipe", ["status"] = (int)Status, ["detail"] = Detail }.ToJsonString(),
                Encoding.UTF8,
                "application/problem+json");
        }

        return Task.FromResult(response);
    }
}