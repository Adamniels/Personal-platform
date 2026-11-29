using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>
/// <c>run</c>'s loop. Each turn reads Docker's state and the containers of the program's own, says
/// hello when Docker's state or memory changed since it last did, or Dev flow was away, and syncs;
/// then waits <see cref="SyncEvery"/>. Dev flow away, by no answer, a timeout or a <c>5xx</c>, is a
/// wait from <see cref="FirstWait"/> doubling to <see cref="LongestWait"/>, never an exit, as is any
/// answer it does not know, logged. A <c>401</c> means the machine was removed on the page, and
/// ends it with 0, which the service manager does not restart; stopping ends it with 0 too. Time is
/// the <see cref="TimeProvider"/> given, so tests move it. See "The machine program" in
/// devflow/README.md.
/// </summary>
internal sealed class MachineLoop(MachineClient devFlow, ThisMachine machine, IDocker docker, TimeProvider time, MachineLog log)
{
    public static readonly TimeSpan SyncEvery = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(60);

    public const string Removed = "This machine was removed from Dev flow: its key was refused (401). Enroll it again with a new code from \"Add a machine\" to bring it back.";

    private TimeSpan _wait = FirstWait;

    /// <summary>What hello last told Dev flow of Docker; null when hello is due.</summary>
    private DockerState? _said;

    /// <summary>Why Docker could not list them, as last logged, so the log says it once.</summary>
    private string? _listProblem;

    /// <summary>Runs until <paramref name="stopping"/> or the machine's removal, and answers the
    /// exit code.</summary>
    public async Task<int> Run(CancellationToken stopping)
    {
        try
        {
            return await Loop(stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            log.Write("Stopped.");
            return 0;
        }
    }

    private async Task<int> Loop(CancellationToken stopping)
    {
        while (true)
        {
            stopping.ThrowIfCancellationRequested();
            var state = await docker.Info(stopping);
            if (_said != state)
            {
                var hello = await devFlow.Hello(new MachineHelloRequest(machine.Name, machine.Os, machine.Arch, machine.Version, state.Docker, state.MemoryBytes), stopping);
                switch (hello.Kind)
                {
                    case AnswerKind.Answered:
                        _said = state;
                        log.Write(state.Docker == DockerState.Running
                            ? $"Said hello to Dev flow: Docker running, with {state.MemoryBytes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} bytes of memory."
                            : $"Said hello to Dev flow: Docker is not running ({state.Docker}).");
                        break;
                    case AnswerKind.Refused:
                        log.Write(Removed);
                        return 0;
                    default:
                        await Wait(hello.Detail, stopping);
                        continue;
                }
            }

            var sync = await devFlow.Sync(await Containers(state, stopping), stopping);
            switch (sync.Kind)
            {
                case AnswerKind.Answered:
                    _wait = FirstWait;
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

    /// <summary>The sync to send: the containers as Docker lists them now, or, while it cannot, that
    /// it could not, and never a list from before or an empty one in its place, so Dev flow
    /// deletes no slot whose container may still be there.</summary>
    private async Task<MachineSyncRequest> Containers(DockerState state, CancellationToken stopping)
    {
        string problem;
        if (state.Docker == DockerState.Running)
        {
            try
            {
                var containers = await docker.Containers(stopping);
                _listProblem = null;
                return new MachineSyncRequest(true, [.. containers.Select(each => new MachineContainer(each.Slot, each.State, each.RecipeVersion, each.BaseImage))]);
            }
            catch (DockerFailedException e)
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

        return new MachineSyncRequest(false, []);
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