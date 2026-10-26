using System.Diagnostics;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;

namespace TT_Lab.Tests.Tools;

// The engine's build: GCC's, the linker's, ninja's and Python's output read into located Log entries, the split and configure.py run again
// only when what they read changed, the scrubbed environment and ninja's arguments, a cancel killing what runs, one build of a folder at a
// time. Through FakeEngine (a real process where a cancel has to kill one)
[Collection(ProjectCollection.Name)]
public sealed class EngineBuildTests
{
    // The fake engine and a project of its disc, made on the test's own flow: the fake's seams are AsyncLocals, which an async method's
    // callers never see
    private static (FakeEngine Engine, TestProject Project) Setup()
    {
        var engine = new FakeEngine();
        var project = new TestProject(legacy: false);
        project.Project.DiscContentPathPS2 = engine.MakeDisc();
        return (engine, project);
    }

    // Complete engine sources of the fake's tree, built with the installed tools or the user's own
    private static async Task<EngineFolder> AddAsync(FakeEngine engine, TestProject project, bool installTools = false)
    {
        if (installTools)
        {
            await engine.InstallAllAsync();
        }
        else
        {
            engine.MakeOwnToolchain();
            engine.MakeOwnPython();
        }

        return await EngineSetup.AddAsync(project.Project, null, CancellationToken.None);
    }

    private static List<(string Line, Log.LogType Type, Log.SourceLocation? Location)> Entries(Func<Task> run)
    {
        var entries = new List<(string, Log.LogType, Log.SourceLocation?)>();
        Action<string, Log.LogType, Log.SourceLocation?> listener = (line, type, location) =>
        {
            lock (entries)
            {
                entries.Add((line, type, location));
            }
        };
        Log.EntryWritten += listener;
        try
        {
            run().GetAwaiter().GetResult();
        }
        finally
        {
            Log.EntryWritten -= listener;
        }

        return entries;
    }

    private static int BuildRuns(FakeEngine engine) => engine.CommandsOf("python").Count(command => command.Arguments.Contains("tools/build.py"));

    private static int Runs(FakeEngine engine, string script) => engine.CommandsOf("python").Count(command => command.Arguments.Contains(script));

    [Fact]
    public void TheBuildsOutputIsReadIntoItsDiagnostics()
    {
        string[] output =
        [
            "[1/4] CXX src/game/a.cpp",
            "FAILED: build/src/game/a.cpp.o",
            "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-g++ -march=r5900 -c -o build/src/game/a.cpp.o src/game/a.cpp",
            "In file included from include/game/b.h:3,",
            "                 from src/game/a.cpp:1:",
            "include/game/c.h:12:5: error: 'u32' does not name a type",
            "   12 |     u32 x;",
            "      |     ^~~",
            "src/game/a.cpp: In function 'int f()':",
            "src/game/a.cpp:7:12: warning: unused variable 'y' [-Wunused-variable]",
            "src/game/a.cpp:9:3: error: 'g' was not declared in this scope",
            "src/game/a.cpp:3:5: note: 'h' declared here",
            "src/game/d.cpp:1:10: fatal error: game/missing.h: No such file or directory",
            "compilation terminated.",
            // ld 2.45's output of the decomp's flags (no debug information): the function's first reference on the line after it, the next
            // on their own, a vtable's in no function
            "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: build/src/game/e.cpp.o: in function `f()':",
            "(.text._Z1fv+0x0): undefined reference to `g()'",
            "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: (.text._Z1fv+0x8): undefined reference to `h()'",
            "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: build/src/game/e.cpp.o:(.rodata._ZTV1A+0x8): undefined reference to `A::v()'",
            // With debug information, and a relocation's place ("%H")
            "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: build/tt-lab-dev/src/game/k.cpp.o: in function `k()':",
            "/x/engine/src/game/k.cpp:4: undefined reference to `g()'",
            "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: /x/engine/src/game/k.cpp:9:(.text._Z1kv+0x40): relocation truncated to fit: R_MIPS_26 against `far()'",
            // An older linker's, the source from the object's file symbol
            "build/src/game/o.cpp.o: In function `o()':",
            "src/game/o.cpp:(.text+0x0): undefined reference to `p()'",
            "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: /opt/ps2dev/ps2sdk/ee/lib/libkernel.a(SetGsCrt.o): warning: linking abicalls files with non-abicalls files",
            "collect2: error: ld returned 1 exit status",
            "ninja: build stopped: subcommand failed.",
            @"C:\My Projects\engine\src\w.cpp:2:1: error: a Windows path",
            "build: a word ending with ld isn't the linker",
            "Traceback (most recent call last):",
            "  File \"/x/tools/build.py\", line 88, in <module>",
            "    main()",
            "  File \"/x/tools/make_ld.py\", line 12, in main",
            "    raise ValueError(\"bad\")",
            "ValueError: bad"
        ];

        var diagnostics = EngineOutput.Parse(output);

        Assert.Equal(16, diagnostics.Count);
        var failed = diagnostics[0];
        Assert.Equal((EngineDiagnosticKind.Error, EngineDiagnosticSource.Ninja, "failed: build/src/game/a.cpp.o"), (failed.Kind, failed.Source, failed.Message));
        var type = diagnostics[1];
        Assert.Equal((EngineDiagnosticKind.Error, "'u32' does not name a type", "include/game/c.h", 12, 5), (type.Kind, type.Message, type.File, type.Line, type.Column));
        // The include chain is its notes
        Assert.Equal([("include/game/b.h", 3), ("src/game/a.cpp", 1)], type.Notes.Select(note => (note.File, note.Line)));
        var unused = diagnostics[2];
        Assert.Equal((EngineDiagnosticKind.Warning, "src/game/a.cpp", 7, 12), (unused.Kind, unused.File, unused.Line, unused.Column));
        Assert.Equal("In function 'int f()'", Assert.Single(unused.Notes).Message);
        var undeclared = diagnostics[3];
        Assert.Equal("'g' was not declared in this scope", undeclared.Message);
        var declared = Assert.Single(undeclared.Notes);
        Assert.Equal((EngineDiagnosticKind.Note, "'h' declared here", 3, 5), (declared.Kind, declared.Message, declared.Line, declared.Column));
        Assert.Equal(("fatal error: game/missing.h: No such file or directory", "src/game/d.cpp", 1, 10),
            (diagnostics[4].Message, diagnostics[4].File, diagnostics[4].Line, diagnostics[4].Column));
        // The object's source is the build's to find (EngineBuild.SourceOf)
        Assert.Equal([
                (EngineDiagnosticKind.Error, EngineDiagnosticSource.Linker, "in function `f()': undefined reference to `g()'", null, 0, "build/src/game/e.cpp.o"),
                (EngineDiagnosticKind.Error, EngineDiagnosticSource.Linker, "in function `f()': undefined reference to `h()'", null, 0, "build/src/game/e.cpp.o"),
                (EngineDiagnosticKind.Error, EngineDiagnosticSource.Linker, "undefined reference to `A::v()'", null, 0, "build/src/game/e.cpp.o"),
                (EngineDiagnosticKind.Error, EngineDiagnosticSource.Linker, "in function `k()': undefined reference to `g()'", "/x/engine/src/game/k.cpp", 4, "build/tt-lab-dev/src/game/k.cpp.o"),
                (EngineDiagnosticKind.Error, EngineDiagnosticSource.Linker, "in function `k()': relocation truncated to fit: R_MIPS_26 against `far()'", "/x/engine/src/game/k.cpp", 9,
                    "build/tt-lab-dev/src/game/k.cpp.o"),
                (EngineDiagnosticKind.Error, EngineDiagnosticSource.Linker, "in function `o()': undefined reference to `p()'", "src/game/o.cpp", 0, "build/src/game/o.cpp.o")
            ],
            diagnostics.Skip(5).Take(6).Select(linker => (linker.Kind, linker.Source, linker.Message, linker.File, linker.Line, linker.Object)));
        Assert.Equal((EngineDiagnosticKind.Warning, EngineDiagnosticSource.Linker), (diagnostics[11].Kind, diagnostics[11].Source));
        Assert.Contains("non-abicalls", diagnostics[11].Message);
        Assert.Equal((EngineDiagnosticKind.Error, "ld returned 1 exit status"), (diagnostics[12].Kind, diagnostics[12].Message));
        Assert.Equal((EngineDiagnosticSource.Ninja, "build stopped: subcommand failed."), (diagnostics[13].Source, diagnostics[13].Message));
        Assert.Equal((@"C:\My Projects\engine\src\w.cpp", 2, 1), (diagnostics[14].File, diagnostics[14].Line, diagnostics[14].Column));
        var traceback = diagnostics[15];
        Assert.Equal((EngineDiagnosticSource.Python, "ValueError: bad", "/x/tools/make_ld.py", 12),
            (traceback.Source, traceback.Message, traceback.File, traceback.Line));

        Assert.True(EngineOutput.TryReadProgress("[12/245] CXX (TT Lab dev) src/game/a.cpp", out var done, out var total));
        Assert.Equal((12, 245), (done, total));
        Assert.False(EngineOutput.TryReadProgress("src/game/a.cpp:1:1: error: x", out _, out _));
        Assert.Equal("No ninja: install it", EngineOutput.LastWords(["[1/2] CXX a.cpp", "No ninja: install it", "  "]));
    }

    [Fact]
    public async Task ABuildRunsNinjaInTheEnginesEnvironmentAndOnlyConfiguresOrSplitsWhatChanged()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            var folder = await AddAsync(engine, project, installTools: true);
            Environment.SetEnvironmentVariable("PS2DEV", "/my/own/ps2dev");
            Environment.SetEnvironmentVariable("PLATFORM", "dc");
            Environment.SetEnvironmentVariable("PYTHONPATH", "/my/python");
            EngineBuildResult built;
            try
            {
                built = await EngineBuild.RunAsync(folder, EngineTarget.Normal);
            }
            finally
            {
                Environment.SetEnvironmentVariable("PS2DEV", null);
                Environment.SetEnvironmentVariable("PLATFORM", null);
                Environment.SetEnvironmentVariable("PYTHONPATH", null);
            }

            Assert.True(built.Succeeded);
            Assert.Equal(folder.ExecutablePath(EngineTarget.Normal), built.ExecutablePath);
            Assert.Equal(FakeEngine.Sha256(engine.NormalElf), built.Sha256);
            Assert.Equal((0, 0, false), (built.Errors, built.Warnings, built.Cancelled));
            var build = engine.CommandsOf("python").Last();
            var jobs = EngineBuild.Jobs(Preferences.GetPreference<double>(Preferences.BuildMemoryBudget));
            Assert.Equal(["-X", "utf8", "tools/build.py", "-k", "0", $"-j{jobs}"], build.Arguments);
            Assert.Equal(folder.Root, build.WorkingDirectory);
            Assert.Equal(Path.Combine(engine.UserRoot, "ps2dev", FakeEngine.ToolchainTag), build.Environment["PS2DEV"]);
            Assert.Equal("ps2", build.Environment["PLATFORM"]);
            Assert.Null(build.Environment["PYTHONPATH"]);
            Assert.StartsWith(engine.Options.VenvBin + (engine.Options.Windows ? ';' : ':'), build.Environment["PATH"]);
            Assert.Equal(engine.Options.Venv, build.Environment["VIRTUAL_ENV"]);
            Assert.Equal("[%f/%t] ", build.Environment["NINJA_STATUS"]);
            Assert.Equal(1, Runs(engine, "tools/split.py"));
            Assert.Equal(0, Runs(engine, "configure.py"));

            // Nothing changed: ninja alone, the development build its own target
            var development = await EngineBuild.RunAsync(folder, EngineTarget.Development);
            Assert.True(development.Succeeded);
            Assert.Equal(folder.ExecutablePath(EngineTarget.Development), development.ExecutablePath);
            Assert.Contains("--tt-lab-dev", engine.CommandsOf("python").Last().Arguments);
            Assert.Equal((1, 0), (Runs(engine, "tools/split.py"), Runs(engine, "configure.py")));

            // A new source configures again, and so does a build.ninja someone else wrote
            File.WriteAllText(Path.Combine(folder.Root, "src", "game", "new.cpp"), "int n;\n");
            Assert.True((await EngineBuild.RunAsync(folder, EngineTarget.Normal)).Succeeded);
            Assert.Equal((1, 1), (Runs(engine, "tools/split.py"), Runs(engine, "configure.py")));
            Assert.True((await EngineBuild.RunAsync(folder, EngineTarget.Normal)).Succeeded);
            Assert.Equal(1, Runs(engine, "configure.py"));
            File.AppendAllText(Path.Combine(folder.Root, "build.ninja"), "# another machine's paths\n");
            Assert.True((await EngineBuild.RunAsync(folder, EngineTarget.Normal)).Succeeded);
            Assert.Equal(2, Runs(engine, "configure.py"));
            // The platform layer's other sides aren't configure.py's
            Directory.CreateDirectory(Path.Combine(folder.Root, "src", "platform", "sdl"));
            File.WriteAllText(Path.Combine(folder.Root, "src", "platform", "sdl", "window.cpp"), "int w;\n");
            Assert.True((await EngineBuild.RunAsync(folder, EngineTarget.Normal)).Succeeded);
            Assert.Equal(2, Runs(engine, "configure.py"));

            // A changed symbol_addrs.txt splits again (which configures too)
            File.AppendAllText(Path.Combine(folder.Root, "symbol_addrs.txt"), "func_00100010 = 0x100010;\n");
            Assert.True((await EngineBuild.RunAsync(folder, EngineTarget.Normal)).Succeeded);
            Assert.Equal((2, 2), (Runs(engine, "tools/split.py"), Runs(engine, "configure.py")));
            Assert.True((await EngineBuild.RunAsync(folder, EngineTarget.Normal)).Succeeded);
            Assert.Equal((2, 2), (Runs(engine, "tools/split.py"), Runs(engine, "configure.py")));

            // The project moved: configured again for its paths, not split
            var moved = Path.Combine(engine.Root, "moved", "engine");
            CopyFolder(folder.Root, moved);
            Assert.True((await EngineBuild.RunAsync(new EngineFolder(moved, folder.DiscFolder), EngineTarget.Normal)).Succeeded);
            Assert.Equal((2, 3), (Runs(engine, "tools/split.py"), Runs(engine, "configure.py")));
        }
    }

    [Fact]
    public async Task WhatTheBuildSaysIsLoggedInItsFilesAndAFailureSummed()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            var folder = await AddAsync(engine, project);
            engine.BuildExitCode = 1;
            engine.BuildOutput.AddRange([
                "FAILED: build/src/game/a.cpp.o",
                "src/game/a.cpp: In function 'int f()':",
                "src/game/a.cpp:9:3: error: 'g' was not declared in this scope",
                "src/game/a.cpp:7:12: warning: unused variable 'y'",
                "ninja: build stopped: subcommand failed."
            ]);
            EngineBuildResult result = null!;
            var entries = Entries(async () => result = await EngineBuild.RunAsync(folder, EngineTarget.Normal));

            Assert.False(result.Succeeded);
            Assert.Equal((1, 1, false), (result.Errors, result.Warnings, result.Cancelled));
            var source = Path.Combine(folder.Root, "src", "game", "a.cpp");
            var error = Assert.Single(entries, entry => entry.Line.EndsWith("engine/src/game/a.cpp:9:3: error: 'g' was not declared in this scope", StringComparison.Ordinal));
            Assert.Equal((Log.LogType.Error, new Log.SourceLocation(source, 9, 3)), (error.Type, error.Location));
            var note = Assert.Single(entries, entry => entry.Line.EndsWith("  engine/src/game/a.cpp: note: In function 'int f()'", StringComparison.Ordinal));
            Assert.Equal((Log.LogType.Info, new Log.SourceLocation(source, 0, 0)), (note.Type, note.Location));
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Warning && entry.Location == new Log.SourceLocation(source, 7, 12));
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.EndsWith("ninja: failed: build/src/game/a.cpp.o", StringComparison.Ordinal));
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.EndsWith("The engine didn't build: 1 error, 1 warning", StringComparison.Ordinal));
            // Every raw line in the session log, ninja's status lines not in the Log
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Debug && entry.Line.EndsWith("[1/2] CXX src/game/a.cpp", StringComparison.Ordinal));
            Assert.DoesNotContain(entries, entry => entry.Type != Log.LogType.Debug && entry.Line.Contains("[1/2]"));

            // The linker names an undefined reference's object and function, the C++ is compiled without debug information: located at the
            // object's source, a library's member at none
            engine.BuildOutput.Clear();
            engine.BuildOutput.AddRange([
                "FAILED: build/tt-lab-dev/SLES_525.68.elf",
                "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld -m elf32lr5900n32 -T build/tt-lab-dev/link.ld -o build/tt-lab-dev/SLES_525.68.elf",
                "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: build/tt-lab-dev/src/game/a.cpp.o: in function `f()':",
                "(.text._Z1fv+0x0): undefined reference to `g()'",
                "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: (.text._Z1fv+0x8): undefined reference to `h()'",
                "/opt/ps2dev/ee/bin/mips64r5900el-ps2-elf-ld: /opt/ps2dev/ee/mips64r5900el-ps2-elf/lib/libc_nano.a(lib_a-sbrkr.o): in function `_sbrk_r':",
                "(.text._sbrk_r+0x14): undefined reference to `_sbrk'",
                "ninja: build stopped: subcommand failed."
            ]);
            entries = Entries(async () => result = await EngineBuild.RunAsync(folder, EngineTarget.Development));
            Assert.Equal(3, result.Errors);
            Assert.Equal([
                    ("engine/src/game/a.cpp: error: in function `f()': undefined reference to `g()'", new Log.SourceLocation(source, 0, 0)),
                    ("engine/src/game/a.cpp: error: in function `f()': undefined reference to `h()'", new Log.SourceLocation(source, 0, 0)),
                    ("ld: /opt/ps2dev/ee/mips64r5900el-ps2-elf/lib/libc_nano.a(lib_a-sbrkr.o): in function `_sbrk_r': undefined reference to `_sbrk'", null)
                ],
                entries.Where(entry => entry.Type == Log.LogType.Error && entry.Line.Contains("undefined reference"))
                    .Select(entry => (entry.Line[Log.TextStart(entry.Line)..], entry.Location)));

            // A script's SystemExit says why in its last line
            engine.BuildOutput.Clear();
            engine.BuildOutput.Add("No ninja: install it (pip install -r requirements.txt puts one in .venv) or put it on the path");
            entries = Entries(async () => result = await EngineBuild.RunAsync(folder, EngineTarget.Normal));
            Assert.Equal(1, result.Errors);
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.EndsWith("No ninja: install it (pip install -r requirements.txt puts one in .venv) or put it on the path", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task AFolderThatIsntReadyOrToolsThatArentAreRefusedWithTheirReasons()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            var folder = await AddAsync(engine, project);
            File.WriteAllText(folder.InfoPath, File.ReadAllText(folder.InfoPath).Replace("\"Complete\"", "\"Splitting\""));
            EngineBuildResult result = null!;
            var entries = Entries(async () => result = await EngineBuild.RunAsync(folder, EngineTarget.Normal));
            Assert.False(result.Succeeded);
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.Contains("Finish Adding Engine Sources"));
            Assert.Equal(0, BuildRuns(engine));

            File.WriteAllText(folder.InfoPath, File.ReadAllText(folder.InfoPath).Replace("\"Splitting\"", "\"Complete\""));
            engine.Options = engine.Options with { OwnToolchain = null };
            entries = Entries(async () => result = await EngineBuild.RunAsync(folder, EngineTarget.Normal));
            Assert.False(result.Succeeded);
            Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.Contains("The PS2 toolchain isn't installed"));
            Assert.Equal(0, BuildRuns(engine));
        }
    }

    // Build > Cancel Engine Build kills the compile and everything it started, the build says it was cancelled
    [Fact]
    public async Task ACancelKillsWhatTheBuildRunsAndIsAResult()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            var folder = await AddAsync(engine, project);
            var pids = new List<int>();
            engine.Handle(command => command.Arguments.Contains("tools/build.py"), async process =>
            {
                using var real = EngineProcesses.StartSystem(LongRunningChild(), line =>
                {
                    if (int.TryParse(line.Trim(), out var pid))
                    {
                        lock (pids)
                        {
                            pids.Add(pid);
                        }
                    }

                    process.WriteLine(line);
                });
                return await real.WaitForExitAsync(process.Killed);
            });

            var building = EngineBuild.RunAsync(folder, EngineTarget.Normal);
            await WaitUntil(() => pids.Count > 0);
            Assert.True(EngineBuild.IsRunning);
            EngineBuild.CancelAll();
            var result = await building;

            Assert.True(result.Cancelled);
            Assert.False(result.Succeeded);
            Assert.False(EngineBuild.IsRunning);
            await WaitUntil(() => IsGone(pids[0]));
        }
    }

    // Two builds of one folder: the second waits for the first, saying so
    [Fact]
    public async Task TwoBuildsOfAFolderGoOneAfterTheOther()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            var folder = await AddAsync(engine, project);
            var release = new TaskCompletionSource();
            var running = 0;
            var most = 0;
            engine.Handle(command => command.Arguments.Contains("tools/build.py"), async process =>
            {
                var now = Interlocked.Increment(ref running);
                InterlockedMax(ref most, now);
                await release.Task;
                File.WriteAllBytes(folder.ExecutablePath(EngineTarget.Normal), engine.NormalElf);
                Interlocked.Decrement(ref running);
                return 0;
            });

            var waiting = new List<string>();
            Action<string, Log.LogType> listener = (line, _) =>
            {
                if (line.Contains("Another build of the engine is running"))
                {
                    lock (waiting)
                    {
                        waiting.Add(line);
                    }
                }
            };
            Log.LineWritten += listener;
            try
            {
                var first = EngineBuild.RunAsync(folder, EngineTarget.Normal);
                await WaitUntil(() => Volatile.Read(ref running) == 1);
                var second = EngineBuild.RunAsync(folder, EngineTarget.Normal);
                await WaitUntil(() => waiting.Count == 1);
                Assert.Equal(1, BuildRuns(engine));
                release.SetResult();
                Assert.True((await first).Succeeded);
                Assert.True((await second).Succeeded);
            }
            finally
            {
                Log.LineWritten -= listener;
            }

            Assert.Equal(2, BuildRuns(engine));
            Assert.Equal(1, most);
        }
    }

    // A project's engine sources of another requirements.txt get a venv of their own, made with uv once
    [Fact]
    public async Task OtherRequirementsGetAVenvOfTheirOwn()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            var folder = await AddAsync(engine, project, installTools: true);
            File.AppendAllText(folder.RequirementsPath, "pyyaml\n");
            engine.Handle(command => FakeEngine.ProgramOf(command) == "uv" && command.Arguments is ["pip", "install", ..], _ => Task.FromResult(0));

            Assert.True((await EngineBuild.RunAsync(folder, EngineTarget.Normal)).Succeeded);
            Assert.True((await EngineBuild.RunAsync(folder, EngineTarget.Normal)).Succeeded);

            var venv = Assert.Single(Directory.GetDirectories(Path.Combine(engine.UserRoot, "venvs"), "requirements-*"));
            var install = Assert.Single(engine.CommandsOf("uv"), command => command.Arguments is ["pip", "install", ..]);
            Assert.Equal(["pip", "install", "--python", Path.Combine(venv, "bin", "python"), "-r", folder.RequirementsPath], install.Arguments);
            Assert.Equal(Path.Combine(venv, "bin", "python"), engine.CommandsOf("python").Last().FileName);
        }
    }

    [Fact]
    public void EveryLineTellsWhereItsAbout()
    {
        var entries = new List<(string Line, Log.SourceLocation? Location)>();
        Action<string, Log.LogType, Log.SourceLocation?> listener = (line, _, location) =>
        {
            lock (entries)
            {
                entries.Add((line, location));
            }
        };
        var marker = Guid.NewGuid().ToString("N");
        Log.EntryWritten += listener;
        try
        {
            Log.WriteLine($"plain {marker}");
            Log.WriteLine($"located {marker}", Log.LogType.Error, new Log.SourceLocation("/p/a.cpp", 3, 4));
            Log.WriteLine($"debug {marker}", Log.LogType.Debug);
        }
        finally
        {
            Log.EntryWritten -= listener;
        }

        var mine = entries.Where(entry => entry.Line.Contains(marker)).ToList();
        Assert.Equal(3, mine.Count);
        Assert.Null(mine[0].Location);
        Assert.Equal(new Log.SourceLocation("/p/a.cpp", 3, 4), mine[1].Location);
        Assert.Equal($"located {marker}", mine[1].Line[Log.TextStart(mine[1].Line)..]);
        Assert.Null(mine[2].Location);
    }

    // sh and a child it waits for, cmd's ping through PowerShell on Windows; the child's PID printed first
    internal static EngineCommand LongRunningChild()
    {
        return OperatingSystem.IsWindows()
            ? new EngineCommand("powershell", ["-NoProfile", "-Command",
                "$p = Start-Process -FilePath ping -ArgumentList '-n','60','127.0.0.1' -PassThru -WindowStyle Hidden; Write-Output $p.Id; $p.WaitForExit()"])
            : new EngineCommand("/bin/sh", ["-c", "sleep 60 & echo $!; wait"]);
    }

    // A process gone (a zombie isn't running either)
    internal static bool IsGone(int pid)
    {
        if (OperatingSystem.IsLinux())
        {
            var stat = $"/proc/{pid}/stat";
            try
            {
                var text = File.ReadAllText(stat);
                return text[(text.LastIndexOf(')') + 2)..].StartsWith('Z');
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    internal static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++)
        {
            await Task.Delay(50);
        }

        Assert.True(condition());
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }

    private static void CopyFolder(string source, string destination)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
