using System.Net;
using System.Security.Cryptography;
using System.Text;

using DevFlow.Protocol;

using Microsoft.Extensions.Time.Testing;

using static DevFlow.Machine.Tests.Reconciling;
using static DevFlow.Machine.Tests.Support;

namespace DevFlow.Machine.Tests;

/// <summary>
/// The base image built on each machine: when <c>docker image inspect</c> says the machine lacks
/// <see cref="MachineSyncAnswer.BaseImage"/>, the program downloads its build context from Dev
/// flow, checks it against its <c>ETag</c>, builds it once from standard input and then starts the
/// workers that waited for it; a failed build is reported on every slot and tried again after ten
/// minutes, or at once for another base image; and a base image of an older release goes once no
/// container uses it. Over the fake <c>docker</c>, with Dev flow's routes in memory. See "The base
/// image" in devflow/README.md.
/// </summary>
public sealed class BaseImageTests : IDisposable
{
    private const string Url = "http://host.docker.internal:9080";

    private readonly FakeDocker _docker = new();
    private readonly RecipeServer _recipes = new();
    private readonly ContextServer _devFlow;
    private readonly HttpClient _http;
    private readonly FakeSlotKeys _keys = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));
    private readonly StringBuilder _log;
    private readonly Reconciler _reconciler;

    public BaseImageTests()
    {
        _devFlow = new ContextServer(_recipes);
        _http = MachineClient.CreateHttpClient(new Uri("http://127.0.0.1:9080"), "dfm_the_machines_own_key", _devFlow);
        var client = new MachineClient(_http);
        _reconciler = new Reconciler(new DockerWorkerHost(_docker.Cli, client, Url), _keys, client, _time, new MachineLog(Writer(out _log), _time));
    }

    public void Dispose()
    {
        _http.Dispose();
        _devFlow.Dispose();
        _recipes.Dispose();
        _docker.Dispose();
    }

    private IEnumerable<string[]> Calls(string command) => _docker.Calls.Where(call => call[0] == command);

    /// <summary>The base image's builds, each <c>docker build -f devflow/worker.Dockerfile</c>.</summary>
    private IEnumerable<string[]> BaseBuilds() => Calls("build").Where(call => call.Contains("-f"));

    private Task Reconcile(params MachineSlot[] slots) => Reconcile(Base, slots);

    private async Task Reconcile(string baseImage, params MachineSlot[] slots) =>
        await _reconciler.Reconcile(new MachineSyncAnswer(baseImage, slots), await new DockerWorkerHost(_docker.Cli, new MachineClient(_http), Url).Workers(Ct), Ct);

    private MachineSlotReport Reported(MachineSlot slot) => Assert.Single(_reconciler.Report(), report => report.SlotId == slot.Id);

    [Fact]
    public async Task AMissingBaseImageIsBuilt()
    {
        var worker = Worker(1);
        var setup = SetupSlot();

        await Reconcile(worker, setup);

        // Asked for, inspected, then downloaded with the machine's key and built from standard
        // input under the name sync answered, with the Dockerfile in the context.
        Assert.Contains(_docker.Calls, call => call is ["image", "inspect", _, _, Base]);
        Assert.Equal([MachineApi.BaseContextPath], _devFlow.Fetched);
        Assert.Equal(["Bearer dfm_the_machines_own_key"], _devFlow.Keys);
        var build = Assert.Single(BaseBuilds());
        Assert.Equal(["build", "-f", MachineApi.BaseContextDockerfile, "-t", Base, "-"], build);
        Assert.Equal(_devFlow.Context, _docker.BuildBytes(Base));

        // Then the workers that waited for it start, the worker slot's recipe built FROM it.
        Assert.Equal(["devflow-fodr-1", "devflow-fodr-setup"], Calls("run").Select(run => run[Array.IndexOf(run, "--name") + 1]).Order(StringComparer.Ordinal));
        Assert.Contains(Calls("build"), call => call.Contains($"DEVFLOW_BASE={Base}"));
        Assert.Equal(SlotStates.Starting, Reported(worker).State);
        Assert.Equal(SlotStates.Starting, Reported(setup).State);
        Assert.Contains($"Built the base image {Base}", _log.ToString(), StringComparison.Ordinal);

        // Once: there now, it is not built again.
        await Reconcile(worker, Worker(2));
        Assert.Single(BaseBuilds());
        Assert.Single(_devFlow.Fetched);
    }

    [Fact]
    public async Task TheSlotsWaitWhileItBuilds()
    {
        var worker = Worker(1);
        MachineSlotReport? during = null;
        _devFlow.WhileFetched = () => during = Reported(worker);

        await Reconcile(worker);

        Assert.Equal(new MachineSlotReport(worker.Id, SlotStates.Waiting, Reconciler.WaitingForBaseImage), during);
    }

    [Fact]
    public async Task AContextThatIsNotItsShaIsNotBuilt()
    {
        var worker = Worker(1);
        _devFlow.ETag = "\"" + new string('0', 64) + "\"";

        await Reconcile(worker);

        Assert.Empty(BaseBuilds());
        Assert.Empty(Calls("run"));
        var reported = Reported(worker);
        Assert.Equal(SlotStates.Failed, reported.State);
        Assert.StartsWith("The base image's build context did not match its SHA-256", reported.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AContextForAnotherImageIsNotBuilt()
    {
        // Dev flow released again between the sync and the download: the next sync names the new.
        var worker = Worker(1);
        _devFlow.Image = OldBase;

        await Reconcile(worker);

        Assert.Empty(BaseBuilds());
        Assert.Equal(new MachineSlotReport(worker.Id, SlotStates.Waiting, Reconciler.WaitingForBaseImage), Reported(worker));
    }

    [Fact]
    public async Task WithNoPackedContextTheSlotsWait()
    {
        // The dev stack's Dev flow, whose base image is built where it runs.
        var worker = Worker(1);
        _devFlow.Status = HttpStatusCode.NotFound;

        await Reconcile(worker);

        Assert.Empty(BaseBuilds());
        Assert.Equal(new MachineSlotReport(worker.Id, SlotStates.Waiting, Reconciler.WaitingForBaseImage), Reported(worker));
    }

    [Fact]
    public async Task AFailedBuildIsReportedAndTriedAgain()
    {
        var worker = Worker(1);
        var setup = SetupSlot();
        var lines = Enumerable.Range(1, 30).Select(line => $"#14 {line}.0 E: fetch {line}").ToList();
        _docker.Fails("build", string.Join('\n', lines));

        await Reconcile(worker, setup);

        // Every slot says so, with the build's last 20 lines.
        var problem = "The base image failed to build:\n" + string.Join('\n', lines.TakeLast(20));
        Assert.True(problem.Length <= SlotStates.MostProblem, "the test's lines fit a problem whole");
        Assert.Equal(new MachineSlotReport(worker.Id, SlotStates.Failed, problem), Reported(worker));
        Assert.Equal(new MachineSlotReport(setup.Id, SlotStates.Failed, problem), Reported(setup));
        Assert.Empty(Calls("run"));
        Assert.Single(BaseBuilds());

        // Not again at the next syncs, nor nine minutes on.
        await Reconcile(worker, setup);
        _time.Advance(TimeSpan.FromMinutes(9));
        await Reconcile(worker, setup);
        Assert.Single(BaseBuilds());
        Assert.Equal(problem, Reported(worker).Problem);

        // Ten minutes after it failed, tried again, and built.
        _docker.Succeeds("build");
        _time.Advance(TimeSpan.FromMinutes(1));
        await Reconcile(worker, setup);
        Assert.Equal(2, BaseBuilds().Count());
        Assert.Equal(2, Calls("run").Count());
    }

    [Fact]
    public async Task AFailedBuildIsTriedAgainAtOnceForAnotherBaseImage()
    {
        var worker = Worker(1);
        _docker.Fails("build", "ERROR: failed to solve: process did not complete successfully");
        _devFlow.Image = OldBase;

        await Reconcile(OldBase, worker);
        Assert.Single(BaseBuilds());

        // A new release: its base image is built at once.
        _docker.Succeeds("build");
        _devFlow.Image = Base;
        await Reconcile(Base, worker);

        Assert.Equal(2, BaseBuilds().Count());
        Assert.Equal(Base, BaseBuilds().Last()[4]);
        Assert.Single(Calls("run"));
    }

    [Fact]
    public async Task TryAgainBuildsAFailedBaseImageAtOnce()
    {
        var worker = Worker(1);
        _docker.Fails("build", "ERROR: failed to solve");

        await Reconcile(worker);
        _docker.Succeeds("build");
        await Reconcile(worker with { Retry = true });

        Assert.Equal(2, BaseBuilds().Count());
    }

    [Fact]
    public async Task OldBaseImagesAreRemoved()
    {
        const string Older = "platform-hosted/devflow-worker:2026.11.15";
        var worker = Worker(1);
        var setup = SetupSlot();
        _docker.HasImage(Base).HasImage(OldBase).HasImage(Older).HasImage("platform-hosted/devflow-workers:2026.11.15").HasImage("postgres:18");
        // The worker of slot 1 still runs on the base before, holding a run; the owner's own
        // container runs Older.
        _docker.Containers(FakeDocker.Container("devflow-fodr-1", "running", "devflow-fodr:0123456789ab-aaaaaaaaaaaa",
            ("devflow.managed", "true"), ("devflow.slot", worker.Id.ToString()), ("devflow.recipe_version", Recipe),
            ("devflow.base_image", OldBase), ("devflow.memory_gb", "2")));
        _docker.ImagesInUse("devflow-fodr:0123456789ab-aaaaaaaaaaaa", Older);

        await Reconcile(worker with { Busy = true }, setup);

        // Neither base a container uses goes, nor the current, nor another repository's.
        Assert.DoesNotContain(Calls("image"), call => call[1] == "rm");

        // Once its run ends it is replaced, and the base it ran on goes; Older, the owner's
        // container's, stays.
        _docker.Containers();
        _docker.ImagesInUse(Older);
        await Reconcile(worker, setup);

        var removed = Calls("image").Where(call => call[1] == "rm").Select(call => call[^1]).ToList();
        Assert.Contains(OldBase, removed);
        Assert.DoesNotContain(Older, removed);
        Assert.DoesNotContain(Base, removed);
        Assert.DoesNotContain("platform-hosted/devflow-workers:2026.11.15", removed);
        Assert.DoesNotContain("postgres:18", removed);
    }

    [Fact]
    public async Task OnlyTheCurrentBaseImagesRepositoryIsCleaned()
    {
        // Nothing else of the same repository is in use: every other tag of it goes, at the
        // first reconcile that finds the current one there.
        var setup = SetupSlot();
        _docker.HasImage(Base).HasImage(OldBase).HasImage("other/devflow-worker:2026.11.22");

        await Reconcile(setup);

        var removed = Calls("image").Where(call => call[1] == "rm").Select(call => call[^1]).ToList();
        Assert.Equal([OldBase], removed);
        Assert.Contains($"Removed the old base image {OldBase}", _log.ToString(), StringComparison.Ordinal);

        // And not asked again while nothing changes.
        var calls = _docker.Calls.Count(call => call is ["image", "ls", ..]);
        await Reconcile(setup);
        Assert.Equal(calls, _docker.Calls.Count(call => call is ["image", "ls", ..]));
    }
}

/// <summary>
/// Dev flow's base context route in memory, before the recipe routes of
/// <see cref="RecipeServer"/>: a context of its own, answered with the image's name, its
/// <c>ETag</c> and the status a test sets.
/// </summary>
internal sealed class ContextServer(RecipeServer recipes) : DelegatingHandler(recipes)
{
    private readonly List<string> _fetched = [];
    private readonly List<string> _keys = [];

    /// <summary>The context it answers, bytes of no meaning to the fake <c>docker</c>.</summary>
    public byte[] Context { get; } = RandomNumberGenerator.GetBytes(2048);

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    /// <summary>The image it says the context builds.</summary>
    public string Image { get; set; } = Reconciling.Base;

    /// <summary>The <c>ETag</c> it answers; the context's SHA-256, by default.</summary>
    public string? ETag { get; set; }

    /// <summary>Called as it answers, as a test reads how a slot stands meanwhile.</summary>
    public Action WhileFetched { get; set; } = () => { };

    public IReadOnlyList<string> Fetched
    {
        get
        {
            lock (_fetched)
            {
                return [.. _fetched];
            }
        }
    }

    public IReadOnlyList<string> Keys
    {
        get
        {
            lock (_fetched)
            {
                return [.. _keys];
            }
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.AbsolutePath != MachineApi.BaseContextPath)
        {
            return base.SendAsync(request, cancellationToken);
        }

        Assert.Equal(HttpMethod.Get, request.Method);
        lock (_fetched)
        {
            _fetched.Add(request.RequestUri.AbsolutePath);
            _keys.Add(request.Headers.Authorization?.ToString() ?? "");
        }

        WhileFetched();
        var response = new HttpResponseMessage(Status);
        if (Status == HttpStatusCode.OK)
        {
            response.Content = new ByteArrayContent(Context);
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/gzip");
            response.Headers.Add(MachineApi.BaseImageHeader, Image);
            response.Headers.TryAddWithoutValidation("ETag", ETag ?? $"\"{Convert.ToHexStringLower(SHA256.HashData(Context))}\"");
        }
        else
        {
            response.Content = new StringContent("""{"title":"No base context","status":404}""", Encoding.UTF8, "application/problem+json");
        }

        return Task.FromResult(response);
    }
}