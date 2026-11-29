using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using DevFlow.Tests;

using static DevFlow.Machine.Tests.Support;

namespace DevFlow.Machine.Tests;

/// <summary>
/// devflow/machine/install.sh, run with <c>sh</c> as "Add a machine"'s command pipes it, against
/// fakes of every command it runs that touches the machine or the network, <c>FakeInstall/fake</c>
/// under each name, on a <c>PATH</c> of the fakes and the plain tools it needs, with a <c>HOME</c>
/// of its own. The program it downloads is a script that records how it was run and, enrolling,
/// writes <c>machine.json</c> beside itself as the real one does. See "Installing it" in
/// devflow/README.md.
/// </summary>
public sealed class InstallScriptTests
{
    private const string Address = "https://platform.test";

    [Fact]
    public async Task OnAMacItInstallsSignsEnrollsAndStarts()
    {
        using var machine = new InstallMachine("Darwin", "arm64");
        var program = machine.Serve("2026.11.29");

        var run = await machine.Run(Address, "dfe_first");

        Assert.True(run.Exit == 0, run.Error);
        var state = Path.Combine(machine.Home, "Library", "Application Support", "devflow-machine");
        Assert.Equal(machine.State("Darwin"), state);

        // Downloaded for this machine, checked and signed where it was downloaded, in the state folder.
        var curl = Assert.Single(machine.Calls("curl"));
        Assert.Equal(Address + "/devflow/machine/devflow-machine-osx-arm64", curl[^1]);
        var download = curl[Array.IndexOf(curl, "-o") + 1];
        Assert.Equal(state, Path.GetDirectoryName(download));
        Assert.Equal(["-a", "256", download], Assert.Single(machine.Calls("shasum")));
        Assert.Equal(["--force", "--sign", "-", download], Assert.Single(machine.Calls("codesign")));
        Assert.Empty(machine.Calls("sha256sum"));

        // Enrolled with the address and the code, then moved into place, mode 755, with the key
        // beside it and nothing else left.
        Assert.Equal([$"enroll {Address} dfe_first"], machine.ProgramCalls);
        var installed = Path.Combine(state, "devflow-machine");
        Assert.Equal(program, await File.ReadAllBytesAsync(installed, Ct));
        Assert.Equal(Mode("755"), File.GetUnixFileMode(installed));
        Assert.Equal(Mode("700"), File.GetUnixFileMode(state));
        Assert.Equal(["devflow-machine", "machine.json"], Files(state));

        // The LaunchAgent: run, kept alive unless it exits 0, with this PATH and its log.
        var plist = Path.Combine(machine.Home, "Library", "LaunchAgents", "devflow.machine.plist");
        var text = Flat(await File.ReadAllTextAsync(plist, Ct));
        Assert.Contains("<key>Label</key><string>devflow.machine</string>", text, StringComparison.Ordinal);
        Assert.Contains($"<key>ProgramArguments</key><array><string>{installed}</string><string>run</string></array>", text, StringComparison.Ordinal);
        Assert.Contains("<key>RunAtLoad</key><true/>", text, StringComparison.Ordinal);
        Assert.Contains("<key>KeepAlive</key><dict><key>SuccessfulExit</key><false/></dict>", text, StringComparison.Ordinal);
        Assert.Contains($"<key>EnvironmentVariables</key><dict><key>PATH</key><string>{machine.Path}</string></dict>", text, StringComparison.Ordinal);
        var log = Path.Combine(machine.Home, "Library", "Logs", "devflow-machine.log");
        Assert.Contains($"<key>StandardOutPath</key><string>{log}</string>", text, StringComparison.Ordinal);
        Assert.Contains($"<key>StandardErrorPath</key><string>{log}</string>", text, StringComparison.Ordinal);

        // Booted out first, whatever was loaded, then bootstrapped, as this user.
        var uid = await InstallMachine.Uid();
        Assert.Equal(
            [["bootout", $"gui/{uid}/devflow.machine"], ["bootstrap", $"gui/{uid}", plist]],
            machine.Calls("launchctl"));
        Assert.Empty(machine.Calls("systemctl"));
        Assert.Contains(log, run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("x86_64", "linux-x64")]
    [InlineData("aarch64", "linux-arm64")]
    public async Task OnLinuxItWritesAUserUnit(string arch, string runtime)
    {
        using var machine = new InstallMachine("Linux", arch);
        var program = machine.Serve("2026.11.29");

        var run = await machine.Run(Address, "dfe_first");

        Assert.True(run.Exit == 0, run.Error);
        var state = Path.Combine(machine.Home, ".local", "share", "devflow-machine");
        Assert.Equal(machine.State("Linux"), state);
        var curl = Assert.Single(machine.Calls("curl"));
        Assert.Equal($"{Address}/devflow/machine/devflow-machine-{runtime}", curl[^1]);
        var download = curl[Array.IndexOf(curl, "-o") + 1];
        Assert.Equal([download], Assert.Single(machine.Calls("sha256sum")));
        Assert.Empty(machine.Calls("shasum"));
        Assert.Empty(machine.Calls("codesign"));
        Assert.Empty(machine.Calls("launchctl"));

        Assert.Equal([$"enroll {Address} dfe_first"], machine.ProgramCalls);
        var installed = Path.Combine(state, "devflow-machine");
        Assert.Equal(program, await File.ReadAllBytesAsync(installed, Ct));
        Assert.Equal(Mode("755"), File.GetUnixFileMode(installed));

        var unit = await File.ReadAllLinesAsync(Path.Combine(machine.Home, ".config", "systemd", "user", "devflow-machine.service"), Ct);
        Assert.Contains($"ExecStart=\"{installed}\" run", unit);
        Assert.Contains("Restart=on-failure", unit);
        Assert.Contains($"Environment=\"PATH={machine.Path}\"", unit);
        Assert.Contains("WantedBy=default.target", unit);

        // Any unit before stopped, then loaded, enabled and started.
        Assert.Equal(
            [["--user", "disable", "--now", "devflow-machine"], ["--user", "daemon-reload"], ["--user", "enable", "--now", "devflow-machine"]],
            machine.Calls("systemctl"));
        Assert.Contains($"loginctl enable-linger {Environment.UserName}", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABadChecksumInstallsNothing()
    {
        using var machine = new InstallMachine("Darwin", "arm64");
        machine.Serve("2026.11.29");
        machine.Sends(new string('0', 64));

        var run = await machine.Run(Address, "dfe_first");

        Assert.NotEqual(0, run.Exit);
        Assert.Contains("SHA-256", run.Error, StringComparison.Ordinal);
        Assert.Contains("nothing was installed", run.Error, StringComparison.Ordinal);
        // Never signed or run, and no program, no key and no service.
        Assert.Empty(machine.Calls("codesign"));
        Assert.Empty(machine.ProgramCalls);
        Assert.Empty(machine.Calls("launchctl"));
        Assert.False(Directory.Exists(machine.State("Darwin")));
        Assert.False(Directory.Exists(Path.Combine(machine.Home, "Library", "LaunchAgents")));

        // Nor with no SHA-256 sent at all.
        machine.Sends("");
        var none = await machine.Run(Address, "dfe_first");
        Assert.NotEqual(0, none.Exit);
        Assert.Contains("no SHA-256", none.Error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(machine.State("Darwin")));
    }

    [Fact]
    public async Task ItRefusesWithoutDocker()
    {
        using var machine = new InstallMachine("Darwin", "arm64", docker: false);
        machine.Serve("2026.11.29");

        var run = await machine.Run(Address, "dfe_first");

        Assert.NotEqual(0, run.Exit);
        Assert.Contains("Docker is needed", run.Error, StringComparison.Ordinal);
        Assert.Empty(machine.Calls("curl"));
        Assert.False(Directory.Exists(machine.State("Darwin")));
    }

    [Theory]
    [InlineData("Darwin", "x86_64")]
    [InlineData("Linux", "riscv64")]
    [InlineData("FreeBSD", "amd64")]
    public async Task ItRefusesAnotherPlatform(string os, string arch)
    {
        using var machine = new InstallMachine(os, arch);
        machine.Serve("2026.11.29");

        var run = await machine.Run(Address, "dfe_first");

        Assert.NotEqual(0, run.Exit);
        Assert.Contains($"this machine is {os} {arch}", run.Error, StringComparison.Ordinal);
        Assert.Empty(machine.Calls("curl"));
    }

    [Theory]
    [InlineData]
    [InlineData(Address)]
    [InlineData(Address, "dfe_first", "more")]
    [InlineData("platform.test", "dfe_first")]
    [InlineData("uninstall", "now")]
    public async Task OtherArgumentsPrintTheUsage(params string[] args)
    {
        using var machine = new InstallMachine("Darwin", "arm64");
        machine.Serve("2026.11.29");

        var run = await machine.Run(args);

        Assert.Equal(2, run.Exit);
        Assert.Contains("Usage:", run.Error, StringComparison.Ordinal);
        Assert.Empty(machine.Calls("curl"));
    }

    [Fact]
    public async Task RunningItAgainReplacesTheProgram()
    {
        using var machine = new InstallMachine("Darwin", "arm64");
        machine.Serve("2026.11.28");
        Assert.Equal(0, (await machine.Run(Address, "dfe_first")).Exit);
        var newer = machine.Serve("2026.11.29");

        var run = await machine.Run(Address, "dfe_second");

        Assert.True(run.Exit == 0, run.Error);
        var state = machine.State("Darwin");
        Assert.Equal(newer, await File.ReadAllBytesAsync(Path.Combine(state, "devflow-machine"), Ct));
        Assert.Equal([$"enroll {Address} dfe_first", $"enroll {Address} dfe_second"], machine.ProgramCalls);
        Assert.Contains("dfm_dfe_second", await File.ReadAllTextAsync(Path.Combine(state, "machine.json"), Ct), StringComparison.Ordinal);
        Assert.Equal(["devflow-machine", "machine.json"], Files(state));
        // The service stopped and started again on the new program.
        Assert.Equal(["bootout", "bootstrap", "bootout", "bootstrap"], machine.Calls("launchctl").Select(call => call[0]));
        Assert.True(File.Exists(Path.Combine(machine.Home, "Library", "LaunchAgents", "devflow.machine.plist")));
    }

    [Fact]
    public async Task ARefusedCodeOnARunAgainKeepsTheEarlierInstall()
    {
        using var machine = new InstallMachine("Linux", "x86_64");
        var first = machine.Serve("2026.11.28");
        Assert.Equal(0, (await machine.Run(Address, "dfe_first")).Exit);
        machine.Serve("2026.11.29");
        machine.EnrollFails();

        var run = await machine.Run(Address, "dfe_used");

        Assert.NotEqual(0, run.Exit);
        Assert.Contains("as they were", run.Error, StringComparison.Ordinal);
        var state = machine.State("Linux");
        Assert.Equal(first, await File.ReadAllBytesAsync(Path.Combine(state, "devflow-machine"), Ct));
        Assert.Contains("dfm_dfe_first", await File.ReadAllTextAsync(Path.Combine(state, "machine.json"), Ct), StringComparison.Ordinal);
        Assert.Equal(["devflow-machine", "machine.json"], Files(state));
        Assert.True(File.Exists(Path.Combine(machine.Home, ".config", "systemd", "user", "devflow-machine.service")));
        // Its service never stopped.
        Assert.Equal(3, machine.Calls("systemctl").Count);
    }

    [Fact]
    public async Task AServiceThatDoesNotStartRemovesEverything()
    {
        using var machine = new InstallMachine("Darwin", "arm64");
        machine.Serve("2026.11.29");
        machine.Fails("launchctl");

        var run = await machine.Run(Address, "dfe_first");

        Assert.NotEqual(0, run.Exit);
        Assert.Contains("launchctl could not start", run.Error, StringComparison.Ordinal);
        Assert.Contains("Remove the machine it enrolled", run.Error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(machine.State("Darwin")));
        Assert.False(File.Exists(Path.Combine(machine.Home, "Library", "LaunchAgents", "devflow.machine.plist")));
    }

    [Theory]
    [InlineData("Darwin", "arm64")]
    [InlineData("Linux", "x86_64")]
    public async Task UninstallRemovesEverything(string os, string arch)
    {
        using var machine = new InstallMachine(os, arch);
        machine.Serve("2026.11.29");
        Assert.Equal(0, (await machine.Run(Address, "dfe_first")).Exit);
        // As the program would leave it running: a log on the Mac.
        var log = Path.Combine(machine.Home, "Library", "Logs", "devflow-machine.log");
        if (os == "Darwin")
        {
            await File.WriteAllTextAsync(log, "a line\n", Ct);
        }

        var run = await machine.Run("uninstall");

        Assert.True(run.Exit == 0, run.Error);
        Assert.False(Directory.Exists(machine.State(os)));
        Assert.Contains("Machines tab", run.Output, StringComparison.Ordinal);
        if (os == "Darwin")
        {
            Assert.False(File.Exists(Path.Combine(machine.Home, "Library", "LaunchAgents", "devflow.machine.plist")));
            Assert.False(File.Exists(log));
            Assert.Equal(["bootout", $"gui/{await InstallMachine.Uid()}/devflow.machine"], machine.Calls("launchctl")[^1]);
        }
        else
        {
            Assert.False(File.Exists(Path.Combine(machine.Home, ".config", "systemd", "user", "devflow-machine.service")));
            Assert.Equal(
                [["--user", "disable", "--now", "devflow-machine"], ["--user", "daemon-reload"]],
                machine.Calls("systemctl").TakeLast(2));
        }

        // Nothing there, it still ends well.
        Assert.Equal(0, (await machine.Run("uninstall")).Exit);
    }

    /// <summary>The names of the files in <paramref name="folder"/>, in order.</summary>
    private static List<string> Files(string folder) =>
        [.. Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];

    private static UnixFileMode Mode(string octal) => (UnixFileMode)Convert.ToInt32(octal, 8);

    /// <summary>The text without its line breaks and indentation, so a test reads a plist's
    /// structure as one line.</summary>
    private static string Flat(string text) =>
        string.Concat(text.Split('\n').Select(line => line.Trim()));
}

/// <summary>
/// A machine for install.sh: a <c>HOME</c> of its own, the fakes, and the tools on its
/// <c>PATH</c>, all in one folder deleted after.
/// </summary>
internal sealed class InstallMachine : IDisposable
{
    /// <summary>The commands install.sh runs that are the system's own and touch nothing outside
    /// its <c>HOME</c>, linked from where the system has them.</summary>
    private static readonly string[] Tools = ["sh", "cat", "cp", "mkdir", "rm", "mv", "chmod", "mktemp", "sed", "tr", "tail", "cut", "dirname", "basename", "id", "printf"];

    /// <summary>The commands the fake stands in for, docker aside, which a test may leave
    /// out.</summary>
    private static readonly string[] FakeCommands = ["uname", "curl", "shasum", "sha256sum", "codesign", "launchctl", "systemctl"];

    /// <summary>Where the system's own tools are looked for.</summary>
    private static readonly string[] SystemFolders = ["/bin", "/usr/bin"];

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("devflow-install-");

    public InstallMachine(string os, string arch, bool docker = true)
    {
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(Fakes);
        var tools = Directory.CreateDirectory(System.IO.Path.Combine(_root.FullName, "tools")).FullName;
        foreach (var name in FakeCommands.Concat(docker ? ["docker"] : []))
        {
            var fake = System.IO.Path.Combine(Fakes, name);
            File.Copy(System.IO.Path.Combine(AppContext.BaseDirectory, "FakeInstall", "fake"), fake);
            File.SetUnixFileMode(fake, (UnixFileMode)Convert.ToInt32("755", 8));
        }

        foreach (var tool in Tools)
        {
            var real = SystemFolders.Select(folder => System.IO.Path.Combine(folder, tool)).First(File.Exists);
            File.CreateSymbolicLink(System.IO.Path.Combine(tools, tool), real);
        }

        Path = $"{Fakes}:{tools}";
        File.WriteAllText(System.IO.Path.Combine(Fakes, "uname-s"), os + "\n");
        File.WriteAllText(System.IO.Path.Combine(Fakes, "uname-m"), arch + "\n");
    }

    public string Home => System.IO.Path.Combine(_root.FullName, "home");

    public string Fakes => System.IO.Path.Combine(_root.FullName, "fakes");

    /// <summary>The <c>PATH</c> the script runs with, and so writes into the service.</summary>
    public string Path { get; }

    /// <summary>Where the program keeps its state on <paramref name="os"/>, as its own
    /// <c>StateFolder</c> says, with no <c>XDG_DATA_HOME</c>.</summary>
    public string State(string os) =>
        StateFolder.For(os == "Darwin" ? "macos" : "linux", name => name == "HOME" ? Home : null, out _)!;

    /// <summary>Has the fake curl serve the program of <paramref name="version"/>, with its
    /// SHA-256, and answers its bytes.</summary>
    public byte[] Serve(string version)
    {
        var program = Encoding.UTF8.GetBytes($$"""
            #!/bin/sh
            # devflow-machine {{version}}, as the fake curl serves it: records how it was run and,
            # enrolling, writes machine.json beside itself, as the program does.
            printf '%s\n' "$*" >> "$FAKES/program.calls"
            if [ "$1" = enroll ]; then
              if [ -f "$FAKES/enroll.exit" ]; then
                echo "Dev flow refused the code" >&2
                exit "$(cat "$FAKES/enroll.exit")"
              fi
              printf '{"key":"dfm_%s"}\n' "$3" > "$(dirname "$0")/machine.json"
              chmod 600 "$(dirname "$0")/machine.json"
            fi

            """);
        File.WriteAllBytes(System.IO.Path.Combine(Fakes, "program"), program);
        var sha = Convert.ToHexStringLower(SHA256.HashData(program));
        File.WriteAllText(System.IO.Path.Combine(Fakes, "computed.sha256"), sha);
        Sends(sha);
        return program;
    }

    /// <summary>The SHA-256 Dev flow sends with the program, empty for none.</summary>
    public void Sends(string sha) => File.WriteAllText(System.IO.Path.Combine(Fakes, "sent.sha256"), sha);

    /// <summary>The program's <c>enroll</c> refusing the code, exiting 2 as it does.</summary>
    public void EnrollFails() => File.WriteAllText(System.IO.Path.Combine(Fakes, "enroll.exit"), "2");

    /// <summary>The fake <paramref name="name"/> exiting 1.</summary>
    public void Fails(string name) => File.WriteAllText(System.IO.Path.Combine(Fakes, name + ".exit"), "1");

    /// <summary>Each call of the fake <paramref name="name"/>, its arguments.</summary>
    public List<string[]> Calls(string name)
    {
        var path = System.IO.Path.Combine(Fakes, "calls");
        return File.Exists(path)
            ? [.. File.ReadAllLines(path).Select(line => line.Split('\t')[..^1]).Where(call => call[0] == name).Select(call => call[1..])]
            : [];
    }

    /// <summary>How the downloaded program was run, each its arguments joined by spaces.</summary>
    public List<string> ProgramCalls
    {
        get
        {
            var path = System.IO.Path.Combine(Fakes, "program.calls");
            return File.Exists(path) ? [.. File.ReadAllLines(path)] : [];
        }
    }

    /// <summary>Runs <c>sh devflow/machine/install.sh</c> with <paramref name="args"/>, with
    /// nothing from the test's own environment but what is set here.</summary>
    public async Task<(int Exit, string Output, string Error)> Run(params string[] args)
    {
        var start = new ProcessStartInfo("/bin/sh")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(Repository.Path("devflow", "machine", "install.sh"));
        foreach (var argument in args)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        start.Environment["PATH"] = Path;
        start.Environment["HOME"] = Home;
        start.Environment["FAKES"] = Fakes;
        start.Environment["LC_ALL"] = "C";
        start.Environment["USER"] = Environment.UserName;
        start.Environment["LOGNAME"] = Environment.UserName;
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(Ct);
        var error = process.StandardError.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return (process.ExitCode, await output, await error);
    }

    /// <summary>This user's id, as <c>id -u</c> prints it.</summary>
    public static async Task<string> Uid()
    {
        var start = new ProcessStartInfo("id", "-u") { RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        var uid = await process.StandardOutput.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return uid.Trim();
    }

    public void Dispose() => _root.Delete(recursive: true);
}