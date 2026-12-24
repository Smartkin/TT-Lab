using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using TT_Lab.Mods;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Engine.Components;
using TT_Lab.Tools.Install;
using TT_Lab.Tools.Pcsx2;

namespace TT_Lab.Tests.Support;

// The engine's tools as tests have them, nothing downloaded or run: a temporary tools root (the user's and the one next to the executable,
// what EngineTools.Options and the installer's context give while the fake is in use, on the test's async flow), a made-up decomp tree with
// pins pointing at it (its tree hash, made-up ps2dev and uv archives FakeHttp serves under the pins' sizes and SHA-256, GitHub's archive of
// the tree at codeload's address), a fake SLES_525.68 of the PAL release's CRC, and EngineProcesses started as scripted fakes: every command
// is kept (Commands) and run by the first handler taking it, the tests' own (Handle) before the built-in ones: uv's python install, venv and
// pip sync making what uv makes, git archive of the fake clone, toolchain_dlls.py putting a DLL next to the toolchain's programs, g++
// --version and the check of the user's own Python answering what the test sets, and the engine folder's: tools/split.py making the asm,
// build/splat.yaml, include_asm.h and what configure.py makes (build.ninja and build/compile_commands.json, the folder's path in them),
// configure.py that, and tools/build.py the ELF of its target (--tt-lab-dev the development build's), each printing its canned lines and
// exiting with the code the test sets or holding until it's killed. The PAL retail executable is the fake's (RetailExecutables.Use: its size
// and hashes), which MakeDisc puts on a made-up PAL disc
public sealed class FakeEngine : IDisposable
{
    public const string Commit = "0123456789abcdef0123456789abcdef01234567";
    public const string ToolchainTag = "v2.0.0";
    public const string UvVersion = "0.13.1";
    public const string PythonVersion = "3.14.6";
    public const string Repository = "Smartkin/twinsanity-reversed";

    // The decomp's .gitignore at the pinned commit
    public const string GitIgnore =
        "# Made from the retail executable, which isn't ours to share: the executable itself (SLES_525.68 from the PAL disc), what\n" +
        "# tools/split.py splits it into, and the Ghidra project's export symbol_addrs.txt is made from (tools/make_symbols.py)\n" +
        "/SLES_525.68\n/asm/\n/assets/\n/ghidra/\n# splat writes it with this machine's absolute paths (nothing includes it)\n/include/include_asm.h\n\n" +
        "# Build output, test references and pictures (configure.py, tools/build.py, tools/render_check.py, tools/run_pcsx2.py)\n/build/\n" +
        "/build.ninja\n/.ninja_log\n/.ninja_deps\n\n# This machine's paths (local.example.json shows them)\n/local.json\n\n# Python\n/.venv/\n" +
        "__pycache__/\n*.py[cod]\n\n# Editors and systems: everyone's own editor settings, clangd's index\n/.vscode/\n.cache/\n.idea/\n*.swp\n*~\n.DS_Store\n" +
        "Thumbs.db\ndesktop.ini\n";

    public const string Requirements = "splat64[mips]==0.50.0\nspimdisasm==1.42.4\nrabbitizer==1.16.2\nninja\n";

    // engine/agentlab.json of two commands at free indexes (a packed word with an unread field and an unread word; a field and a word referring
    // to an object and a particle system), the game's deleted command 0 taken under its old name, a condition at a free index and the game's
    // deleted condition 15 referring to an object. Of LF line ends like the engine's sources, a checkout on Windows can have others
    public static readonly string AgentLabAdditions = """
        {
          // Engine-added commands and conditions (AgentLabDefsPS2.json's format)
          "CommandMap": {
            "700": { "Name": "SetMoonGravity", "Arguments": ["single", "hex", "int32"], "ArgumentNames": ["gravity", "flags", "unused2"],
                     "ArgumentFields": { "1": [ { "Name": "instant", "Bit": 0, "Width": 1, "Type": "bool" },
                                                { "Name": "kind", "Bit": 1, "Width": 3, "Type": "int" },
                                                { "Name": "unused4", "Bit": 4, "Width": 28, "Type": "int", "Unread": true } ] },
                     "Unread": [2], "Description": "The gravity the node's physics uses" },
            "701": { "Name": "SpawnMoonRock", "Arguments": ["hex", "int32"], "ArgumentNames": ["what", "dust"],
                     "ArgumentFields": { "0": [ { "Name": "object", "Bit": 0, "Width": 16, "Type": "int", "Reference": { "Kind": "object", "None": "0xFFFF" } },
                                                { "Name": "count", "Bit": 16, "Width": 16, "Type": "int" } ] },
                     "ArgumentReferences": { "1": { "Kind": "particle", "None": "0xFFFF" } },
                     "Description": "Spawns moon rocks" },
            "0": { "Name": "MakeInert", "Description": "The game's deleted slot, taken" }
          },
          "Conditions": {
            "700": { "Name": "IsOnTheMoon", "Parameter": "area", "Description": "area: the moon's area" },
            "15": { "Name": "SeesObject", "Parameter": "objectId", "ParameterReference": { "Kind": "object" }, "Description": "objectId: the object seen" }
          }
        }
        """.ReplaceLineEndings("\n");

    public const string LockText = "# A made-up lock\nninja==1.13.2 \\\n    --hash=sha256:09de9ab04f7352f51570c73fd4913acb1e6c24be0a72cd8b80243d4d3ed04925\n";

    private readonly IDisposable _options;
    private readonly IDisposable _processes;
    private readonly IDisposable _retail;
    private readonly List<(Func<EngineCommand, bool> Match, Func<FakeEngineProcess, Task<int>> Run)> _handlers = [];

    public FakeEngine(bool windows = false)
    {
        Root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"engine_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Root);
        Windows = windows;
        PristineFiles = new Dictionary<string, string>
        {
            [".gitignore"] = GitIgnore,
            ["README.md"] = "# A made-up decomp\n",
            ["requirements.txt"] = Requirements,
            ["configure.py"] = "print('configure')\n",
            ["symbol_addrs.txt"] = "main = 0x100000;\n",
            ["splat.yaml"] = "name: SLES_525.68\n",
            ["src/main.cpp"] = "const u32 g_TtLabDevVersion = 1;\n",
            ["src/game/a.cpp"] = "#include \"game/a.h\"\n\nint a = 1;\n",
            ["include/game/a.h"] = "extern int a;\n",
            ["tools/build.py"] = "print('build')\n",
            ["tools/split.py"] = "print('split')\n",
            ["tools/make_splat.py"] = "print('make_splat')\n",
            ["tools/fix_asm.py"] = "print('fix_asm')\n",
            ["tools/local_config.py"] = "WINDOWS = False\n",
            ["tools/toolchain_dlls.py"] = "print('toolchain_dlls')\n"
        };
        TreeSha256 = EngineTools.TreeSha256(PristineFiles.Select(file => (file.Key, Sha256(Encoding.UTF8.GetBytes(file.Value)))));
        RetailExecutable = TestElf.Make(new Dictionary<string, uint> { ["main"] = TestElf.LoadAddress }, crc: GameRelease.Pal.Crc);

        Http = new FakeHttp();
        Http.Serve($"https://codeload.github.com/{Repository}/tar.gz/{Commit}",
            TestArchives.GitHubTarGz(Commit, [.. PristineFiles.Select(file => TestArchives.Text($"twinsanity-reversed-{Commit}/{file.Key}", file.Value))]).ToArray());
        var executable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                         UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        Pins = new EnginePins
        {
            Decomp = new DecompPin(Repository, Commit, TreeSha256, 1, PristineFiles.Count, PristineFiles.Values.Sum(text => (long)Encoding.UTF8.GetByteCount(text))),
            Toolchain = new ReleasePin(ToolchainTag,
                Serve($"ps2dev/{ToolchainTag}/ps2dev-ubuntu-latest.tar.gz", TestArchives.TarGz(ToolchainEntries(EngineToolsOptions.CompilerName, executable))),
                Serve($"ps2dev/{ToolchainTag}/ps2dev-windows-latest.tar.gz", TestArchives.TarGz(ToolchainEntries($"{EngineToolsOptions.CompilerName}.exe", executable))),
                3 << 20),
            Uv = new ReleasePin(UvVersion,
                Serve($"uv/{UvVersion}/uv-x86_64-unknown-linux-gnu.tar.gz", TestArchives.TarGz(TestArchives.Folder("uv-x86_64-unknown-linux-gnu/"),
                    TestArchives.Text("uv-x86_64-unknown-linux-gnu/uv", "#!/bin/sh\n", executable), TestArchives.Text("uv-x86_64-unknown-linux-gnu/uvx", "#!/bin/sh\n", executable))),
                Serve($"uv/{UvVersion}/uv-x86_64-pc-windows-msvc.zip", TestArchives.Zip(TestArchives.Text("uv.exe", "MZ"), TestArchives.Text("uvx.exe", "MZ"),
                    TestArchives.Text("uvw.exe", "MZ")))),
            PythonVersion = PythonVersion,
            Requirements = new RequirementsPin("decomp-requirements.lock", Sha256(Encoding.UTF8.GetBytes(LockText)), Sha256(Encoding.UTF8.GetBytes(Requirements))),
            LockText = LockText
        };
        Options = new EngineToolsOptions
        {
            UserRoot = UserRoot, ExecutableRoot = ExecutableRoot, Pins = Pins, Windows = windows, HttpHandler = Http, RetryDelay = TimeSpan.Zero
        };
        _options = EngineTools.Use(() => Options);
        _processes = EngineProcesses.Use(Start);
        _retail = RetailExecutables.Use(new EngineRetailExecutable(RetailExecutables.PalName, RetailExecutable.LongLength,
            Convert.ToHexString(SHA1.HashData(RetailExecutable)).ToLowerInvariant(), Sha256(RetailExecutable)));
        EngineTools.ForgetChecks();
    }

    public string Root { get; }

    public string UserRoot => Path.Combine(Root, "user");

    public string ExecutableRoot => Path.Combine(Root, "exe");

    public bool Windows { get; }

    public FakeHttp Http { get; }

    internal EnginePins Pins { get; }

    // The made-up tree of the pinned commit, by path
    public IReadOnlyDictionary<string, string> PristineFiles { get; }

    public string TreeSha256 { get; }

    // A SLES_525.68 of the PAL release's CRC
    public byte[] RetailExecutable { get; }

    // What EngineTools.Options gives while the fake is in use (the tests change it: their own tools, a clone)
    internal EngineToolsOptions Options { get; set; }

    // Every command started, in order
    internal ConcurrentQueue<EngineCommand> Commands { get; } = new();

    // What the toolchain's g++ --version says first
    public string GccVersion { get; set; } = "mips64r5900el-ps2-elf-g++ (GCC) 15.2.0";

    // What the user's own Python answers
    public string OwnPythonVersion { get; set; } = "3.14.6";

    public List<string> OwnPythonMissing { get; } = [];

    // What tools/split.py prints and exits with, and whether it holds until it's killed
    public List<string> SplitOutput { get; } = ["make_splat: 1 segment", "splat: split SLES_525.68", "configure: wrote build.ninja"];

    public int SplitExitCode { get; set; }

    public bool HoldsSplit { get; set; }

    // What tools/build.py prints and exits with (after writing its target's ELF when it exits with 0), and whether it holds until it's killed
    public List<string> BuildOutput { get; } = ["[1/2] CXX src/game/a.cpp", "[2/2] LINK build/SLES_525.68.elf"];

    public int BuildExitCode { get; set; }

    public bool HoldsBuild { get; set; }

    // The ELFs build.py writes: the normal build's (its _end inside retail's heap) and the development build's
    public byte[] NormalElf { get; set; } = TestElf.Make(new Dictionary<string, uint> { ["main"] = TestElf.LoadAddress, ["_end"] = TestElf.LoadAddress + 0x100 });

    public byte[] DevelopmentElf { get; set; } = TestElf.Development();

    // A made-up PAL 1.01 disc of the fake's retail executable (SYSTEM.CNF and SLES_525.68), the project's PS2 disc folder engine sources are
    // added from
    public string MakeDisc()
    {
        var disc = Path.Combine(Root, $"disc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(disc);
        File.WriteAllBytes(Path.Combine(disc, "SYSTEM.CNF"), TinyIso.SystemCnf(GameRelease.Pal.Executable, GameRelease.Pal.Version));
        File.WriteAllBytes(Path.Combine(disc, GameRelease.Pal.Executable), RetailExecutable);
        return disc;
    }

    // Every engine component installed into the fake's root
    public async Task InstallAllAsync()
    {
        using var context = Context();
        var report = await ToolsInstaller.InstallAsync(Components, context, CancellationToken.None);
        if (!report.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", report.Results.Select(result => $"{result.Component.Name}: {result.Outcome} {result.Detail}")));
        }
    }

    // The engine's components of the fake pins, with the fake's options
    internal IReadOnlyList<ToolComponent> Components => EngineComponents.Create(Windows, () => Options);

    internal ToolComponent Component(string id) => Components.Single(component => component.Id == id);

    internal ToolInstallContext Context(IProgress<ToolInstallProgress>? progress = null, IReadOnlySet<string>? reinstall = null)
    {
        return new ToolInstallContext(UserRoot, ExecutableRoot, Http, progress) { Reinstall = reinstall ?? new HashSet<string>(), RetryDelay = TimeSpan.Zero };
    }

    // A folder standing for the user's clone of the decomp, whose git archive gives the made-up tree of the commit; the options take it
    public string MakeClone()
    {
        var clone = Path.Combine(Root, "clone");
        Directory.CreateDirectory(Path.Combine(clone, ".git"));
        Options = Options with { DecompClone = clone };
        return clone;
    }

    // A file standing for the user's own Python; the options take it
    public string MakeOwnPython()
    {
        var python = Path.Combine(Root, "own", Windows ? "python.exe" : "python3");
        Directory.CreateDirectory(Path.GetDirectoryName(python)!);
        File.WriteAllText(python, "");
        Options = Options with { OwnPython = python };
        return python;
    }

    // A folder standing for the user's own toolchain, its g++ there; the options take it
    public string MakeOwnToolchain()
    {
        var toolchain = Path.Combine(Root, "own ps2dev");
        var compiler = Options.CompilerOf(toolchain);
        Directory.CreateDirectory(Path.GetDirectoryName(compiler)!);
        File.WriteAllText(compiler, "");
        Options = Options with { OwnToolchain = toolchain };
        return toolchain;
    }

    // A command's runner the tests give, before the ones given earlier and the built-in ones
    internal void Handle(Func<EngineCommand, bool> match, Func<FakeEngineProcess, Task<int>> run)
    {
        lock (_handlers)
        {
            _handlers.Insert(0, (match, run));
        }
    }

    // The commands of a program, by its file's name without .exe
    internal List<EngineCommand> CommandsOf(string program) => Commands.Where(command => ProgramOf(command) == program).ToList();

    internal static string ProgramOf(EngineCommand command)
    {
        var name = Path.GetFileNameWithoutExtension(command.FileName);
        return name.StartsWith("python", StringComparison.Ordinal) ? "python" : name;
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public void Dispose()
    {
        _processes.Dispose();
        _options.Dispose();
        _retail.Dispose();
        Http.Dispose();
        EngineTools.ForgetChecks();
        ToolFolders.DeleteTree(Root);
    }

    private PinnedAsset Serve(string path, MemoryStream archive)
    {
        var url = $"https://example.test/{path}";
        var bytes = archive.ToArray();
        Http.Serve(url, bytes);
        return new PinnedAsset(Path.GetFileName(path), url, bytes.Length, Sha256(bytes));
    }

    // ps2dev's archive: everything in ps2dev/, the compiler and a relative link to it like the release's
    private static TestArchives.Entry[] ToolchainEntries(string compiler, UnixFileMode executable)
    {
        return
        [
            TestArchives.Folder("ps2dev/"), TestArchives.Folder("ps2dev/ee/"), TestArchives.Folder("ps2dev/ee/bin/"),
            TestArchives.Text($"ps2dev/ee/bin/{compiler}", "#!/bin/sh\n", executable), TestArchives.Folder("ps2dev/ps2sdk/"),
            TestArchives.Text("ps2dev/ps2sdk/README.md", "PS2SDK\n"), TestArchives.Folder("ps2dev/bin/"),
            TestArchives.Link("ps2dev/bin/ee-g++", $"../ee/bin/{compiler}")
        ];
    }

    private IEngineProcess Start(EngineCommand command, Action<string> onLine)
    {
        Commands.Enqueue(command);
        if (Path.IsPathRooted(command.FileName) && !File.Exists(command.FileName))
        {
            throw new EngineProcessException($"{command.FileName} couldn't be started: there's no such file");
        }

        Func<FakeEngineProcess, Task<int>>? run;
        lock (_handlers)
        {
            run = _handlers.FirstOrDefault(handler => handler.Match(command)).Run;
        }

        run ??= BuiltIn(command) ?? throw new EngineProcessException($"{command.FileName} couldn't be started: the fake engine has no such program");
        return new FakeEngineProcess(command, onLine, run);
    }

    private Func<FakeEngineProcess, Task<int>>? BuiltIn(EngineCommand command)
    {
        var arguments = command.Arguments;
        switch (ProgramOf(command))
        {
            case "uv" when arguments is ["python", "install", var version, ..]:
                return process =>
                {
                    var installs = process.Command.Environment["UV_PYTHON_INSTALL_DIR"]!;
                    var folder = Path.Combine(installs, $"cpython-{version}-{(Windows ? "windows-x86_64-none" : "linux-x86_64-gnu")}");
                    WriteFile(Windows ? Path.Combine(folder, "python.exe") : Path.Combine(folder, "bin", "python3"));
                    process.WriteLine($"Installed Python {version} in 1.00s");
                    return Task.FromResult(0);
                };
            case "uv" when arguments is ["venv", .., var venv]:
                return process =>
                {
                    WriteFile(Windows ? Path.Combine(venv, "Scripts", "python.exe") : Path.Combine(venv, "bin", "python"));
                    File.WriteAllText(Path.Combine(venv, "pyvenv.cfg"), $"version_info = {PythonVersion}\n");
                    process.WriteLine($"Creating virtual environment at: {venv}");
                    return Task.FromResult(0);
                };
            case "uv" when arguments is ["pip", "sync", .., var lockFile]:
                return process =>
                {
                    if (!File.Exists(lockFile))
                    {
                        process.WriteLine($"error: File not found: `{lockFile}`");
                        return Task.FromResult(2);
                    }

                    process.WriteLine("Installed 14 packages in 20ms");
                    return Task.FromResult(0);
                };
            case "git" when arguments is ["-C", var clone, "archive", "--format=tar.gz", "-o", var output, var commit]:
                return process =>
                {
                    if (clone != Options.DecompClone || !Commit.StartsWith(commit, StringComparison.OrdinalIgnoreCase))
                    {
                        process.WriteLine($"fatal: not a valid object name: {commit}");
                        return Task.FromResult(128);
                    }

                    File.WriteAllBytes(output, TestArchives.TarGz([.. PristineFiles.Select(file => TestArchives.Text(file.Key, file.Value))]).ToArray());
                    return Task.FromResult(0);
                };
            case "python" when arguments.Any(argument => argument.EndsWith("toolchain_dlls.py", StringComparison.Ordinal)):
                return process =>
                {
                    var toolchain = process.Command.Environment["PS2DEV"]!;
                    WriteFile(Path.Combine(toolchain, "ee", "bin", Msys2DllsComponent.SentinelDll));
                    process.WriteLine($"{Path.Combine(toolchain, "ee", "bin")}: {Msys2DllsComponent.SentinelDll}");
                    return Task.FromResult(0);
                };
            case "python" when arguments is ["-X", "utf8", "tools/split.py"]:
                return async process =>
                {
                    var folder = process.Command.WorkingDirectory!;
                    foreach (var line in SplitOutput)
                    {
                        process.WriteLine(line);
                    }

                    if (HoldsSplit)
                    {
                        await process.HoldAsync();
                    }

                    if (SplitExitCode != 0)
                    {
                        return SplitExitCode;
                    }

                    WriteText(Path.Combine(folder, "asm", "main.s"), ".include \"macro.inc\"\n");
                    WriteText(Path.Combine(folder, "assets", "data.bin"), "data");
                    WriteText(Path.Combine(folder, "include", "include_asm.h"), $"// {folder}\n");
                    WriteText(Path.Combine(folder, "build", "splat.yaml"), $"base_path: {folder}\n");
                    Configure(folder);
                    return 0;
                };
            case "python" when arguments is ["-X", "utf8", "configure.py", ..]:
                return process =>
                {
                    Configure(process.Command.WorkingDirectory!);
                    process.WriteLine("configure: wrote build.ninja");
                    return Task.FromResult(0);
                };
            case "python" when arguments is ["-X", "utf8", "tools/build.py", ..]:
                return async process =>
                {
                    var folder = process.Command.WorkingDirectory!;
                    foreach (var line in BuildOutput)
                    {
                        process.WriteLine(line);
                    }

                    if (HoldsBuild)
                    {
                        await process.HoldAsync();
                    }

                    if (BuildExitCode != 0)
                    {
                        return BuildExitCode;
                    }

                    var development = arguments.Contains("--tt-lab-dev");
                    var elf = development ? Path.Combine(folder, "build", "tt-lab-dev", "SLES_525.68.elf") : Path.Combine(folder, "build", "SLES_525.68.elf");
                    var bytes = development ? DevelopmentElf : NormalElf;
                    // ninja links again only when something changed
                    if (!File.Exists(elf) || !File.ReadAllBytes(elf).AsSpan().SequenceEqual(bytes))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(elf)!);
                        File.WriteAllBytes(elf, bytes);
                    }

                    return 0;
                };
            case "python" when arguments is ["-I", "-c", ..]:
                return process =>
                {
                    var version = OwnPythonVersion.Split('.').Select(int.Parse);
                    process.WriteLine($"{{\"version\": [{string.Join(", ", version)}], \"missing\": [{string.Join(", ", OwnPythonMissing.Select(name => $"\"{name}\""))}]}}");
                    return Task.FromResult(0);
                };
            case EngineToolsOptions.CompilerName when arguments is ["--version"]:
                return process =>
                {
                    process.WriteLine(GccVersion);
                    process.WriteLine("Copyright (C) 2025 Free Software Foundation, Inc.");
                    return Task.FromResult(0);
                };
            default:
                return null;
        }
    }

    private static void WriteFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
    }

    private static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // What configure.py writes, the folder's path in both
    private static void Configure(string folder)
    {
        WriteText(Path.Combine(folder, "build.ninja"), $"# host: posix\nbuild build/src/game/a.cpp.o: cxx src/game/a.cpp\n# {folder}\n");
        WriteText(Path.Combine(folder, "build", "compile_commands.json"), $"[{{\"directory\": \"{folder.Replace("\\", "/")}\", \"file\": \"src/game/a.cpp\"}}]\n");
    }
}

// A program the fake engine runs: its command, the lines it prints, and Killed once it's killed (HoldAsync waits for that, like a program
// running until it's stopped). Killed, it exits with -1
public sealed class FakeEngineProcess : IEngineProcess
{
    private readonly Action<string> _onLine;
    private readonly CancellationTokenSource _killed = new();
    private readonly Task<int> _run;

    internal FakeEngineProcess(EngineCommand command, Action<string> onLine, Func<FakeEngineProcess, Task<int>> run)
    {
        Command = command;
        _onLine = onLine;
        _run = Task.Run(async () =>
        {
            try
            {
                return await run(this);
            }
            catch (OperationCanceledException) when (_killed.IsCancellationRequested)
            {
                return -1;
            }
        });
    }

    internal EngineCommand Command { get; }

    public CancellationToken Killed => _killed.Token;

    public bool WasKilled => _killed.IsCancellationRequested;

    public void WriteLine(string line) => _onLine(line);

    public Task HoldAsync() => Task.Delay(Timeout.Infinite, Killed);

    public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _run.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Kill();
            throw;
        }
    }

    public void Kill() => _killed.Cancel();

    // The run may still be ending, its token is left to the collector
    public void Dispose()
    {
    }
}
