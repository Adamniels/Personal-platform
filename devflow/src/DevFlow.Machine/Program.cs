// The machine program's entry point: the command, the machine it runs on and where it keeps its
// state, then MachineProgram. SIGTERM and SIGINT end a run with 0. See "The machine program" in
// devflow/README.md.
using System.Runtime.InteropServices;

using DevFlow.Machine;

if (ThisMachine.Here(out var problem) is not { } machine
    || StateFolder.For(machine.Os, Environment.GetEnvironmentVariable, out problem) is not { } folder)
{
    await Console.Error.WriteLineAsync(problem);
    return MachineProgram.WrongSetting;
}

using var stopping = new CancellationTokenSource();
using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);

return await MachineProgram.Run(args, folder, machine, new DockerCli(), Console.Out, Console.Error, stopping.Token);

void Stop(PosixSignalContext context)
{
    // The loop ends at its next await and the program returns 0, rather than the runtime ending it.
    context.Cancel = true;
    stopping.Cancel();
}