using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>
/// <c>run</c>'s loop. Each turn reads Docker's state and the workers of the program's own, says
/// hello when Docker's state or memory changed since it last did, Dev flow was away, an update's
/// problem changed, or <see cref="HelloEvery"/> passed, and gives the release it answers to
/// <see cref="SelfUpdate"/>, ending with <see cref="MachineProgram.Updated"/> once the program's
/// file is that release's; then syncs the workers with how each slot stands as the last reconcile
/// left it;
/// then starts the <see cref="Reconciler"/> on what the sync answered, unless one is still under
/// way, and waits <see cref="SyncEvery"/>. A reconcile runs beside the loop, so a build that takes
/// minutes never keeps the machine from syncing, and one starts only when none runs, on a list taken
/// while none did, so it never acts on a list from before another's changes. Dev flow away, by no answer, a timeout or a <c>5xx</c>, is a
/// wait from <see cref="FirstWait"/> doubling to <see cref="LongestWait"/>, never an exit, as is any
/// answer it does not know, logged. A <c>401</c> means the machine was removed on the page, and
/// ends it with 0, which the service manager does not restart; stopping ends it with 0 too. Time is
/// the <see cref="TimeProvider"/> given, so tests move it. See "The machine program" in
/// devflow/README.md.
/// </summary>
internal sealed class MachineLoop(MachineClient devFlow, ThisMachine machine, IDocker docker, IWorkerHost host, Reconciler reconciler, SelfUpdate update, TimeProvider time, MachineLog log)
{
    public static readonly TimeSpan SyncEvery = TimeSpan.FromSeconds(10);

    /// <summary>How often hello is said when nothing else calls for it, so a release Dev flow
    /// made without going away, or one the program could not update to, is seen within it.</summary>
    public static readonly TimeSpan HelloEvery = TimeSpan.FromHours(1);
    public static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(60);

    public const string Removed = "This machine was removed from Dev flow: its key was refused (401). Enroll it again with a new code from \"Add a machine\" to bring it back.";

    private TimeSpan _wait = FirstWait;

    /// <summary>What hello last told Dev flow of Docker; null when hello is due.</summary>
    private DockerState? _said;

    /// <summary>When hello was last answered.</summary>
    private DateTimeOffset _saidAt;

    /// <summary>Why Docker could not list them, as last logged, so the log says it once.</summary>
    private string? _listProblem;

    /// <summary>The reconcile under way, or the last one, ended.</summary>
    private Task _reconciling = Task.CompletedTask;

    /// <summary>Runs until <paramref name="stopping"/> or the machine's removal, and answers the
    /// exit code.</summary>
    public async Task<int> Run(CancellationToken stopping)
    {
        // Ends a reconcile under way with the loop, a removed machine's too.
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        try
        {
            return await Loop(stopping, ending.Token);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            log.Write("Stopped.");
            return 0;
        }
        finally
        {
            await ending.CancelAsync();
            await _reconciling;
        }
    }

    private async Task<int> Loop(CancellationToken stopping, CancellationToken reconciling)
    {
        while (true)
        {
            stopping.ThrowIfCancellationRequested();
            var state = await docker.Info(stopping);
            if (_said != state || time.GetUtcNow() - _saidAt >= HelloEvery)
            {
                var hello = await devFlow.Hello(new MachineHelloRequest(machine.Name, machine.Os, machine.Arch, machine.Version, state.Docker, state.MemoryBytes, update.Problem), stopping);
                switch (hello.Kind)
                {
                    case AnswerKind.Answered:
                        _said = state;
                        _saidAt = time.GetUtcNow();
                        log.Write(state.Docker == DockerState.Running
                            ? $"Said hello to Dev flow: Docker running, with {state.MemoryBytes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} bytes of memory."
                            : $"Said hello to Dev flow: Docker is not running ({state.Docker}).");
                        if (await Update(hello, stopping))
                        {
                            return MachineProgram.Updated;
                        }

                        break;
                    case AnswerKind.Refused:
                        log.Write(Removed);
                        return 0;
                    default:
                        await Wait(hello.Detail, stopping);
                        continue;
                }
            }

            // Read before listing, so a reconcile is only ever given a list taken while none ran.
            var idle = _reconciling.IsCompleted;
            var (request, workers) = await Containers(state, stopping);
            var sync = await devFlow.Sync(request, stopping);
            switch (sync.Kind)
            {
                case AnswerKind.Answered:
                    _wait = FirstWait;
                    if (idle && workers is not null)
                    {
                        Reconcile(sync, workers, reconciling);
                    }

                    await Task.Delay(SyncEvery, time, stopping);
                    break;
                case AnswerKind.Refused:
                    log.Write(Removed);
                    return 0;
                default:
                    // Back, it says hello first, as a worker does, in case Dev flow forgot it.
                    _said = null;
                    await Wait(sync.Detail, stopping);
                    break;
            }
        }
    }

    /// <summary>Gives the release <paramref name="hello"/> answered to the update. True when the
    /// program is to exit for the new one; when the update's problem changed, the next turn says
    /// hello again, so the Machines page shows it now rather than in an hour.</summary>
    private async Task<bool> Update(Answer hello, CancellationToken stopping)
    {
        string release;
        try
        {
            release = hello.Read<MachineHelloAnswer>().Release;
        }
        catch (System.Text.Json.JsonException e)
        {
            log.Write($"Dev flow answered hello with a release this program cannot read ({e.Message}); it does not update.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(release))
        {
            log.Write("Dev flow answered hello with no release; this program does not update.");
            return false;
        }

        var before = update.Problem;
        if (await update.Check(release, stopping))
        {
            return true;
        }

        if (!string.Equals(before, update.Problem, StringComparison.Ordinal))
        {
            _said = null;
        }

        return false;
    }

    /// <summary>Starts a reconcile on what <paramref name="sync"/> answered, beside the loop. It
    /// never throws into the loop: what fails is logged, and the next sync starts another.</summary>
    private void Reconcile(Answer sync, IReadOnlyList<HostedWorker> workers, CancellationToken reconciling)
    {
        MachineSyncAnswer answer;
        try
        {
            answer = sync.Read<MachineSyncAnswer>();
        }
        catch (System.Text.Json.JsonException e)
        {
            log.Write($"Dev flow answered sync with slots this program cannot read ({e.Message}); nothing is started or removed.");
            return;
        }

        _reconciling = Task.Run(async () =>
        {
            try
            {
                await reconciler.Reconcile(answer, workers, reconciling);
            }
            catch (OperationCanceledException) when (reconciling.IsCancellationRequested)
            {
                // The loop ended.
            }

            // A reconcile that fails is tried again at the next sync, never the program's end.
            catch (Exception e)
            {
                log.Write($"Reconciling failed ({e.GetType().Name}: {e.Message}); trying again at the next sync.");
            }
        }, CancellationToken.None);
    }

    /// <summary>The sync to send: the workers as the host lists them now, with those workers, or,
    /// while it cannot, that it could not, with none, and never a list from before or an empty one
    /// in its place, so Dev flow deletes no slot whose container may still be there.</summary>
    private async Task<(MachineSyncRequest Request, IReadOnlyList<HostedWorker>? Workers)> Containers(DockerState state, CancellationToken stopping)
    {
        string problem;
        if (state.Docker == DockerState.Running)
        {
            try
            {
                var workers = await host.Workers(stopping);
                _listProblem = null;
                return (new MachineSyncRequest(true, [.. workers.Select(each => new MachineContainer(each.Slot, each.State, each.RecipeVersion, each.BaseImage))], reconciler.Report()), workers);
            }
            catch (HostFailedException e)
            {
                problem = e.Message;
            }
        }
        else
        {
            problem = state.Docker;
        }

        if (_listProblem != problem)
        {
            log.Write($"Docker could not list this program's containers ({problem}); telling Dev flow so, which keeps every slot.");
            _listProblem = problem;
        }

        return (new MachineSyncRequest(false, [], reconciler.Report()), null);
    }

    /// <summary>Logs why, waits the current wait, and doubles it for next time, up to
    /// <see cref="LongestWait"/>.</summary>
    private async Task Wait(string reason, CancellationToken stopping)
    {
        log.Write($"{reason}; trying again in {_wait.TotalSeconds:0} seconds.");
        await Task.Delay(_wait, time, stopping);
        _wait = TimeSpan.FromTicks(Math.Min(_wait.Ticks * 2, LongestWait.Ticks));
    }
}