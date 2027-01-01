using System.Text;

using Dapper;

using DevFlow.Copies;
using DevFlow.Tailscale;
using DevFlow.Tests.Reading;

using Microsoft.Extensions.DependencyInjection;

using static DevFlow.Machine.Tests.Support;

using MachineRoutes = DevFlow.Tests.Machines.Machines;
using Slots = DevFlow.Tests.Machines.Slots;

// The tests below are named as the card that asked for them names them, #726, rather than in Dev
// flow's own PascalCase, so the card's acceptance finds them by name.
#pragma warning disable CA1707

namespace DevFlow.Machine.Tests;

/// <summary>
/// The Tailscale node beside a copy of a feature, as the machine program runs it against Dev flow in
/// process and the fake docker: once the copy's container runs, the node is started in its network
/// and nothing else, with the owner's key in the environment alone; the name it answers is reported
/// as the copy's address, which its job waits for; a node that fails, or has no name within two
/// minutes, fails the copy in words; and the node goes with its copy, its state's volume kept for
/// the next. Dev flow's side is <c>DevFlow.Tests.Copies.CopyAddressTests</c>. See "Trying a
/// feature" in devflow/README.md.
/// </summary>
public sealed class TailscaleNodeTests
{
    private const string Image = "platform-hosted/devflow-worker:2026.11.29";
    private const string Commit = "1234567890abcdef1234567890abcdef12345678";
    private const string Next = "abcdefabcdefabcdefabcdefabcdefabcdefabcd";
    private const string Name = "devflow-personal-platform-try";
    private const string Node = "devflow-personal-platform-try-tailscale";
    private const string Recipe = "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN echo the feature\n";
    private const string Secret = "tskey-client-kTest1CNTRL-e2eOnlyNotARealSecret0123456789";
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task The_node_shares_the_copys_network_and_nothing_else()
    {
        await using var world = await World.Start();
        await world.UpToTheNode();

        var node = Assert.Single(world.Docker.Calls, call => call[0] == "run" && call.Contains(Node));
        Assert.Equal(["run", "-d", "--name", Node], node[..4]);
        Assert.Equal($"container:{Name}", node[node.IndexOf("--network") + 1]);
        Assert.Single(node, argument => argument == "--network");

        // No port of the machine's, and no file of it: its state's volume alone.
        Assert.DoesNotContain(node, argument => argument is "-p" or "--publish" or "--publish-all" or "-P" or "--mount" or "-v" or "--privileged" or "--cap-add" or "--device");
        Assert.Equal(["devflow-try-tailscale:/var/lib/tailscale"], node.Where((_, index) => index > 0 && node[index - 1] == "--volume"));

        // In userspace, as try, tagged tag:try, with 256 MB, Dev flow's labels and the pinned image.
        Assert.Contains("TS_USERSPACE=true", node);
        Assert.Contains("TS_HOSTNAME=try", node);
        Assert.Contains("TS_EXTRA_ARGS=--advertise-tags=tag:try", node);
        Assert.Equal("256m", node[node.IndexOf("--memory") + 1]);
        Assert.Contains("devflow.managed=true", node);
        Assert.Contains($"devflow.node_for={world.Copy.Slot}", node);
        Assert.Contains(TailscaleNode.Image, node);
        Assert.Matches(@"^tailscale/tailscale:v\d+\.\d*[02468]\.\d+@sha256:[0-9a-f]{64}$", TailscaleNode.Image);
        Assert.Contains(world.Docker.Calls, call => call is ["pull", ..] && call[^1] == TailscaleNode.Image);

        // It serves the copy's url on the loopback on 443, and never by funnel.
        var serve = node.Single(argument => argument.StartsWith("DEVFLOW_SERVE_CONFIG=", StringComparison.Ordinal));
        Assert.Contains("\"Proxy\":\"http://127.0.0.1:8000\"", serve, StringComparison.Ordinal);
        Assert.Contains("\"443\":{\"HTTPS\":true}", serve, StringComparison.Ordinal);
        Assert.Contains("\"AllowFunnel\":{\"${TS_CERT_DOMAIN}:443\":false}", serve, StringComparison.Ordinal);

        // And the copy's own container publishes no port either, so the node is the only way in.
        var copy = Assert.Single(world.Docker.Calls, call => call[0] == "run" && call.Contains(Name));
        Assert.DoesNotContain(copy, argument => argument is "-p" or "--publish" or "--publish-all" or "-P" or "--network");
        await world.Stop();
    }

    [Fact]
    public async Task The_key_is_given_in_the_environment_alone()
    {
        await using var world = await World.Start();
        await world.UpToTheNode();

        // The node's docker process read it, with what makes the node stay and need no approval.
        Assert.Equal(Secret + "?ephemeral=false&preauthorized=true", Assert.Single(world.Docker.NodeKeys, started => started.Name == Node).Key);
        Assert.Contains("-e", world.Docker.Calls.Single(call => call[0] == "run" && call.Contains(Node)));
        Assert.Contains(TailscaleNode.KeyVariable, world.Docker.Calls.Single(call => call[0] == "run" && call.Contains(Node)));

        // In no argument, label, file or log line, as a worker's key; and the copy's own container
        // never gets it.
        Assert.DoesNotContain(world.Docker.Calls, call => call.Any(argument => argument.Contains("tskey", StringComparison.Ordinal)));
        Assert.DoesNotContain(world.Docker.Files, file => file.Text.Contains("tskey", StringComparison.Ordinal));
        Assert.Equal("", Assert.Single(world.Docker.NodeKeys, started => started.Name == Name).Key);
        await world.Stop();
        Assert.DoesNotContain("tskey", world.Output.ToString(), StringComparison.Ordinal);
        Assert.Empty(world.Error.ToString());
    }

    [Fact]
    public async Task The_address_is_the_one_the_node_answers()
    {
        await using var world = await World.Start();
        await world.UpToTheNode();

        // Before its daemon runs, it has no name, and the copy waits.
        world.Docker.Nodes(FakeDocker.Container(Node, "running", TailscaleNode.Image, ("devflow.managed", "true"), ("devflow.node_for", world.Copy.Slot.ToString())));
        world.Docker.Exec(Node, """{"BackendState":"Starting","Self":{"DNSName":""}}""");
        await world.Settle();
        Assert.Null(await world.Origin());

        // The name try was taken, so Tailscale gave it a number at its end: that is the address.
        world.Docker.Exec(Node, """{"BackendState":"Running","Self":{"DNSName":"try-2.tail1234.ts.net.","HostName":"try"}}""");
        await world.Until(async () => await world.Origin() is not null);
        Assert.Equal("https://try-2.tail1234.ts.net", await world.Origin());
        Assert.Contains(world.Docker.Calls, call => call is ["exec", Node, "tailscale", "--socket=/tmp/tailscaled.sock", "status", "--json"]);
        await world.Stop();
        Assert.Contains("has its address, https://try-2.tail1234.ts.net", world.Output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_node_is_kept_between_copies()
    {
        await using var world = await World.Start();
        await world.UpToTheNode();
        world.Docker.Nodes(FakeDocker.Container(Node, "running", TailscaleNode.Image, ("devflow.managed", "true"), ("devflow.node_for", world.Copy.Slot.ToString())));
        world.Docker.Exec(Node, """{"BackendState":"Running","Self":{"DNSName":"try.tail1234.ts.net."}}""");
        await world.Until(async () => await world.Origin() is not null);

        // Closed, the node goes with its copy's container, first, and its state's volume stays.
        Assert.True(await world.Store.Close(Routes.User, Ct));
        await world.Until(() => world.Docker.Calls.Any(call => call is ["rm", "-f", Name]));
        Assert.Contains(world.Docker.Calls, call => call is ["rm", "-f", Node]);
        Assert.Contains(world.Docker.Calls, call => call is ["rm", "-f", Name]);
        var calls = world.Docker.Calls.ToList();
        Assert.True(calls.FindIndex(call => call is ["rm", "-f", Node]) < calls.FindIndex(call => call is ["rm", "-f", Name]));
        Assert.DoesNotContain(world.Docker.Calls, call => call[0] == "volume" || (call.Contains("devflow-try-tailscale") && call[0] != "run"));

        // The next copy's node uses the same volume again, so its name and certificate stay.
        world.Docker.Containers();
        world.Docker.Nodes();
        await world.Settle();
        var next = await world.Ask(Next, 11);
        world.Docker.Containers(World.Running(next.Slot, Next));
        await world.Until(() => world.Docker.Calls.Count(call => call[0] == "run" && call.Contains(Node)) == 2);
        var volumes = world.Docker.Calls.Where(call => call[0] == "run" && call.Contains(Node)).Select(call => call[call.IndexOf("--volume") + 1]).ToList();
        Assert.Equal(["devflow-try-tailscale:/var/lib/tailscale", "devflow-try-tailscale:/var/lib/tailscale"], volumes);
        await world.Stop();
    }

    [Fact]
    public async Task The_node_is_started_again_when_the_copys_container_starts_again()
    {
        await using var world = await World.Start();
        await world.UpToTheNode();
        world.Docker.Nodes(FakeDocker.Container(Node, "running", TailscaleNode.Image, ("devflow.managed", "true"), ("devflow.node_for", world.Copy.Slot.ToString())));
        world.Docker.Exec(Node, """{"BackendState":"Running","Self":{"DNSName":"try.tail1234.ts.net."}}""");
        world.Docker.Started(Name, "2026-12-27T09:00:00.123456789Z");
        world.Docker.Started(Node, "2026-12-27T09:00:01.5Z");
        await world.Until(async () => await world.Origin() is not null);

        // The node joined the copy's container as it then ran: while that runs on, it stays. A
        // reconcile that listed the nodes just before the fake listed this one may have started it
        // once more, so its starts are counted once any reconcile under way has ended.
        await world.Settle();
        var runs = NodeRuns(world);
        await world.Settle();
        Assert.Equal(runs, NodeRuns(world));
        Assert.DoesNotContain(world.Docker.Calls, call => call is ["rm", "-f", Node]);

        // The copy's process exited and Docker started its container again, within a reconcile, so
        // it is listed running all along: but it has a network of its own now, which the node is
        // not in. The node goes and is started again in the new one, its copy and volume kept.
        world.Docker.Started(Name, "2026-12-27T09:30:00.000000001Z");
        await world.Until(() => NodeRuns(world) > runs);
        Assert.Contains(world.Docker.Calls, call => call is ["rm", "-f", Node]);
        Assert.DoesNotContain(world.Docker.Calls, call => call is ["rm", "-f", Name]);
        world.Docker.Started(Node, "2026-12-27T09:30:02Z");

        // And then it stays, the copy's address as it was.
        await world.Settle();
        runs = NodeRuns(world);
        await world.Settle();
        Assert.Equal(runs, NodeRuns(world));
        Assert.Null((await world.Store.Read(Routes.User, Ct))!.Problem);
        Assert.Equal("https://try.tail1234.ts.net", await world.Origin());
        await world.Stop();
        Assert.Contains("its copy's container started again", world.Output.ToString(), StringComparison.Ordinal);
    }

    private static int NodeRuns(World world) => world.Docker.Calls.Count(call => call[0] == "run" && call.Contains(Node));

    [Fact]
    public async Task A_key_Tailscale_refuses_fails_the_copy_in_words()
    {
        await using var world = await World.Start();
        await world.UpToTheNode();

        // Tailscale refused the key: the node's start exits, and Docker keeps restarting it.
        world.Docker.Nodes(FakeDocker.Container(Node, "restarting", TailscaleNode.Image, ("devflow.managed", "true"), ("devflow.node_for", world.Copy.Slot.ToString())));
        world.Docker.Logs(Node, $"boot: 2026/12/27 09:00:01 Starting tailscaled\nboot: 2026/12/27 09:00:03 failed to auth tailscale: tailscale up failed: backend error: requested tags [tag:try] are invalid or not permitted (key {Secret}?ephemeral=false&preauthorized=true)\n");
        await world.Until(() => world.Line.Calls.Any(call => call.Path == Protocol.MachineApi.CopyNodeFailedPath(world.Copy.Copy) && call.Answer == "204"));

        var ended = (await world.Store.Read(Routes.User, Ct))!;
        Assert.Equal(CopyStates.Failed, ended.State);
        Assert.StartsWith("Tailscale refused the key, so the copy has no address.", ended.Problem, StringComparison.Ordinal);
        Assert.Contains("Connections on the Projects page", ended.Problem, StringComparison.Ordinal);
        Assert.Contains("requested tags [tag:try] are invalid or not permitted", ended.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain("kTest1CNTRL", ended.Problem, StringComparison.Ordinal);

        // The node goes only once Dev flow has answered the failure, so under load it may not be
        // gone yet when the answer is seen: wait for it rather than look once.
        await world.Until(() => world.Docker.Calls.Any(call => call is ["rm", "-f", Node]));
        await world.Stop();
        Assert.DoesNotContain("kTest1CNTRL", world.Output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_node_with_no_name_after_two_minutes_fails_the_copy_with_its_last_lines()
    {
        await using var world = await World.Start();
        await world.UpToTheNode();
        world.Docker.Nodes(FakeDocker.Container(Node, "running", TailscaleNode.Image, ("devflow.managed", "true"), ("devflow.node_for", world.Copy.Slot.ToString())));
        world.Docker.Exec(Node, """{"BackendState":"NeedsLogin","Self":{"DNSName":""}}""");
        world.Docker.Logs(Node, $"boot: waiting for the login with {Secret}\nboot: still waiting\n");
        await world.Settle(1);
        Assert.Null((await world.Store.Read(Routes.User, Ct))!.Problem);

        await world.Round(TimeSpan.FromMinutes(2));
        await world.Until(() => world.Line.Calls.Any(call => call.Path == Protocol.MachineApi.CopyNodeFailedPath(world.Copy.Copy) && call.Answer == "204"));
        var ended = (await world.Store.Read(Routes.User, Ct))!;
        Assert.Equal(CopyStates.Failed, ended.State);
        Assert.StartsWith("The Tailscale node beside the copy had no name after two minutes", ended.Problem, StringComparison.Ordinal);
        Assert.EndsWith("boot: still waiting", ended.Problem, StringComparison.Ordinal);
        Assert.Contains("tskey-…", ended.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain("kTest1CNTRL", ended.Problem, StringComparison.Ordinal);
        await world.Stop();
    }

    [Fact]
    public void A_name_makes_an_address_only_on_ts_net()
    {
        Assert.Equal("https://try.tail1234.ts.net", TailscaleNode.Address("""{"BackendState":"Running","Self":{"DNSName":"try.tail1234.ts.net."}}"""));
        Assert.Equal("https://try-12.tail1234.ts.net", TailscaleNode.Address("""{"BackendState":"Running","Self":{"DNSName":"TRY-12.tail1234.ts.net."}}"""));
        Assert.Null(TailscaleNode.Address("""{"BackendState":"Running","Self":{"DNSName":"try.example.com."}}"""));
        Assert.Null(TailscaleNode.Address("""{"BackendState":"Running","Self":{"DNSName":".ts.net."}}"""));
        Assert.Null(TailscaleNode.Address("""{"BackendState":"Stopped","Self":{"DNSName":"try.tail1234.ts.net."}}"""));
        Assert.Null(TailscaleNode.Address("not json"));
        Assert.Equal("{\"TCP\":{\"443\":{\"HTTPS\":true}},\"Web\":{\"${TS_CERT_DOMAIN}:443\":{\"Handlers\":{\"/\":{\"Proxy\":\"https\\u002Binsecure://127.0.0.1:9443\"}}}},\"AllowFunnel\":{\"${TS_CERT_DOMAIN}:443\":false}}",
            TailscaleNode.ServeConfig("https://localhost:9443/app"));
    }

    /// <summary>The program against Dev flow in process, with the owner's Tailscale key given, a
    /// project with a copy asked for at <see cref="Commit"/> beside its worker, and a clock the test
    /// moves.</summary>
    private sealed class World : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        private Task<int>? _run;

        private World(Routes routes, TempFolder folder, FakeDocker docker, DevFlowLine line)
        {
            Routes = routes;
            Folder = folder;
            Docker = docker;
            Line = line;
        }

        public Routes Routes { get; }

        public TempFolder Folder { get; }

        public FakeDocker Docker { get; }

        public DevFlowLine Line { get; }

        public WatchedClock Clock { get; } = new();

        public Guid Project { get; private set; }

        public Guid Machine { get; private set; }

        public (Guid Copy, Guid Slot) Copy { get; private set; }

        public WrittenText Output { get; private set; } = null!;

        public WrittenText Error { get; private set; } = null!;

        public CopyStore Store => Routes.App.Services.GetRequiredService<CopyStore>();

        public static async Task<World> Start()
        {
            var routes = await DevFlow.Tests.Reading.Routes.Start(settings: MachineRoutes.Settings(("DEVFLOW_WORKER_IMAGE", Image)));
            var docker = new FakeDocker();
            var world = new World(routes, Support.Folder(), docker, new DevFlowLine(routes.App.Server.CreateHandler()));
            world.Machine = await Enroll(routes, world.Folder.State, docker, world.Line);
            world.Project = await routes.Project(Routes.User);
            DevFlow.Tests.Workers.RecipeTests.Stage(routes, Routes.User,
                (".devflow/Dockerfile", "main", Encoding.UTF8.GetBytes(Recipe)),
                (".devflow/Dockerfile", Commit, Encoding.UTF8.GetBytes(Recipe)),
                (".devflow/Dockerfile", Next, Encoding.UTF8.GetBytes(Recipe)));
            Assert.Equal(DevFlow.Reading.ReadResult.Read, await routes.Read(world.Project, Routes.User));
            await Slots.Place(routes, Routes.User, world.Project, world.Machine, 1);
            docker.HasImage(Image);
            await routes.App.Services.GetRequiredService<TailscaleKeys>().Set(Routes.User, Secret, Ct);
            world.Copy = await world.Ask(Commit, 10);
            return world;
        }

        /// <summary>A copy of feature <paramref name="number"/> at <paramref name="commit"/>, its
        /// project answering at <c>http://localhost:8000</c>, asked for once the machine is online
        /// with room; and its try slot.</summary>
        public async Task<(Guid Copy, Guid Slot)> Ask(string commit, int number)
        {
            var feature = Guid.CreateVersion7();
            await using (var admin = await Routes.Database.OpenAdmin(Ct))
            {
                await admin.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO features (id, project_id, user_id, number, title, web_url, state, priority, issue_created_at, changed_at, read_at,
                                          picked_title, picked_body_sha256, picked_body, branch, branch_base_commit)
                    VALUES (@feature, @project, @user, @number, 'Feature', 'https://github.com/Adamniels/x/issues/' || @number, 'building', 'none', now(), now(), now(),
                            'Feature', sha256(convert_to('body', 'UTF8')), 'body', 'feature-' || @number, @base);
                    UPDATE machines SET docker_memory_bytes = @memory, last_seen_at = @now WHERE id = @machine;
                    """,
                    new { feature, project = Project, user = Routes.User, number, machine = Machine, @base = new string('1', 40), memory = 8L << 30, now = Routes.Time.GetUtcNow() },
                    cancellationToken: Ct));
            }

            var asked = Assert.IsType<CopyAsked.Asked>(await Store.Ask(Routes.User, Project, feature, commit, Ct, "http://localhost:8000"));
            return (asked.Copy.Id, await Slots.Slot(Routes, Project, Machine, 1, "try"));
        }

        /// <summary>The copy's container as <c>docker ps</c> lists it, running.</summary>
        public static string Running(Guid slot, string commit) =>
            FakeDocker.Container(Name, "running", $"devflow/personal-platform:try-{commit[..12]}",
                ("devflow.managed", "true"), ("devflow.slot", slot.ToString()), ("devflow.recipe_version", commit),
                ("devflow.base_image", Image), ("devflow.memory_gb", "2"), ("devflow.trial_image", $"devflow/personal-platform:try-{commit[..12]}"));

        /// <summary>Runs the program until its first wait: the copy's container started.</summary>
        public async Task Begin()
        {
            _run = Program(["run"], Folder.State, Docker, Line, Writer(out var output), Writer(out var error), _stop.Token, Clock);
            Output = output;
            Error = error;
            Assert.Equal(Every, await Clock.NextWait());
            await Eventually(() => Docker.RunKeys.Any(started => started.Name == Name));
        }

        /// <summary>The copy's container runs, and the next reconcile starts its node.</summary>
        public async Task UpToTheNode()
        {
            await Begin();
            Docker.Containers(Running(Copy.Slot, Commit));
            await Until(() => Docker.Calls.Any(call => call[0] == "run" && call.Contains(Node)));
        }

        /// <summary>Moves the program on, a round at a time, until <paramref name="done"/>: a reconcile
        /// runs beside the loop, so a round is let pass only once a moment has passed for it.</summary>
        public async Task Until(Func<Task<bool>> done)
        {
            for (var round = 0; !await done(); round++)
            {
                Assert.True(round < 50, "it did not happen within 50 rounds");
                await Task.Delay(50, Ct);
                await Round();
            }
        }

        public Task Until(Func<bool> done) => Until(() => Task.FromResult(done()));

        /// <summary>Lets a reconcile under way end, then the program do <paramref name="rounds"/> more.</summary>
        public async Task Settle(int rounds = 2)
        {
            for (var round = 0; round < rounds; round++)
            {
                await Task.Delay(200, Ct);
                await Round();
            }
        }

        /// <summary>Lets the program wait out <paramref name="by"/>, by default its interval, and do
        /// its next round, to its next wait.</summary>
        public async Task Round(TimeSpan? by = null)
        {
            Clock.Advance(by ?? Every);
            var wait = await Clock.NextWait();
            Assert.True(wait == Every, $"The program waited {wait}, not {Every}, as it does once Dev flow did not answer. It wrote:\n{Output}{Error}");
        }

        /// <summary>Where the copy opens, as Dev flow stored it.</summary>
        public async Task<string?> Origin()
        {
            await using var admin = await Routes.Database.OpenAdmin(Ct);
            return await admin.QuerySingleAsync<string?>(new CommandDefinition(
                "SELECT origin FROM copies WHERE id = @copy", new { copy = Copy.Copy }, cancellationToken: Ct));
        }

        public async Task Stop()
        {
            await _stop.CancelAsync();
            Assert.Equal(0, await _run!);
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            if (_run is not null)
            {
                await _run;
            }

            _stop.Dispose();
            Line.Dispose();
            Docker.Dispose();
            Folder.Dispose();
            await Routes.DisposeAsync();
        }
    }
}