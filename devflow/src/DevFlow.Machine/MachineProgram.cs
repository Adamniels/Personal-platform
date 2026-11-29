using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>
/// The program, from its command to its exit code: <c>enroll &lt;address&gt; &lt;code&gt;</c> or
/// <c>run</c>, and nothing else. <c>0</c> is done; <c>1</c> is Dev flow away, worth trying again; <c>2</c> is
/// something to fix first, a wrong command, a refused code or a key file others may read. See "The
/// machine program" in devflow/README.md.
/// </summary>
internal static class MachineProgram
{
    public const int Failed = 1;
    public const int WrongSetting = 2;

    public const string Usage = """
        Usage:
          devflow-machine enroll <address> <code>   enrol this machine with a code from "Add a machine" in Dev flow
          devflow-machine run                       run the workers Dev flow wants on this machine until stopped
        """;

    /// <param name="args">The command and its arguments.</param>
    /// <param name="folder">Where the program keeps its state, <see cref="StateFolder"/>'s.</param>
    /// <param name="machine">What the program says of the machine.</param>
    /// <param name="docker">How it asks Docker, <see cref="DockerCli"/> but in tests.</param>
    /// <param name="handler">Dev flow's handler, which tests give; a real connection
    /// otherwise.</param>
    /// <param name="time">The clock, which tests move; the system's otherwise.</param>
    public static async Task<int> Run(
        IReadOnlyList<string> args,
        string folder,
        ThisMachine machine,
        IDocker docker,
        TextWriter output,
        TextWriter error,
        CancellationToken stopping,
        HttpMessageHandler? handler = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        var file = new MachineFile(folder);
        switch (args)
        {
            case ["enroll", var address, var code]:
                return await Enroll(address, code, file, machine, output, error, handler, stopping);
            case ["run"]:
                return await RunLoop(file, machine, docker, output, error, handler, time ?? TimeProvider.System, stopping);
            default:
                await error.WriteLineAsync(Usage);
                return WrongSetting;
        }
    }

    private static async Task<int> Enroll(string address, string code, MachineFile file, ThisMachine machine, TextWriter output, TextWriter error, HttpMessageHandler? handler, CancellationToken stopping)
    {
        if (ThisMachine.Origin(address) is not { } origin || string.IsNullOrWhiteSpace(code))
        {
            await error.WriteLineAsync("The address must be Dev flow's, an http or https address with no path, such as https://platform.example:8443, and the code the one \"Add a machine\" showed.");
            await error.WriteLineAsync(Usage);
            return WrongSetting;
        }

        if (ThisMachine.InTheClear(origin))
        {
            await error.WriteLineAsync($"Warning: {origin.GetLeftPart(UriPartial.Authority)} is plain http to another machine, so this machine's key will travel in the clear. Use Dev flow's https address unless the network between them is trusted.");
        }

        using var http = MachineClient.CreateHttpClient(origin, key: null, handler);
        var answer = await new MachineClient(http).Enroll(new EnrollRequest(code.Trim(), machine.Name, machine.Os, machine.Arch), stopping);
        switch (answer.Kind)
        {
            case AnswerKind.Answered:
                var enrolled = answer.Read<EnrollAnswer>();
                file.Save(new Enrolled(origin, enrolled.MachineId, enrolled.Key));
                // Where the key is, never the key.
                await output.WriteLineAsync($"Enrolled this machine with Dev flow at {origin.GetLeftPart(UriPartial.Authority)} as {enrolled.MachineId}. Its key is kept in {file.Path}.");
                return 0;
            case AnswerKind.Refused:
                await error.WriteLineAsync("Dev flow refused the code: it was used already, is more than an hour old, or is not one it made. Make a new one with \"Add a machine\" on the Machines tab in Dev flow.");
                return WrongSetting;
            case AnswerKind.Invalid:
                await error.WriteLineAsync($"Dev flow refused what this program sent of the machine ({answer.Detail}).");
                return WrongSetting;
            default:
                await error.WriteLineAsync($"{answer.Detail}, at {origin.GetLeftPart(UriPartial.Authority)}. Nothing was saved; check the address and try again.");
                return Failed;
        }
    }

    private static async Task<int> RunLoop(MachineFile file, ThisMachine machine, IDocker docker, TextWriter output, TextWriter error, HttpMessageHandler? handler, TimeProvider time, CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(docker);
        if (file.Load(out var problem) is not { } enrolled)
        {
            await error.WriteLineAsync(problem);
            return WrongSetting;
        }

        var log = new MachineLog(output, time);
        log.Write($"Dev flow machine {enrolled.MachineId} ({machine.Name}, {machine.Os} {machine.Arch}), program {machine.Version}, for {enrolled.Address.GetLeftPart(UriPartial.Authority)}.");
        using var http = MachineClient.CreateHttpClient(enrolled.Address, enrolled.Key, handler);
        var devFlow = new MachineClient(http);
        var workerUrl = WorkerUrl.For(enrolled.Address);
        log.Write($"Workers call Dev flow at {workerUrl}.");
        var host = new DockerWorkerHost(docker, devFlow, workerUrl);
        return await new MachineLoop(devFlow, machine, docker, host, new Reconciler(host, devFlow, devFlow, time, log), time, log).Run(stopping);
    }
}