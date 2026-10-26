using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Tools;

// Add Engine Sources: only PAL 1.01 projects of the retail executable get them, the pinned tree is copied byte for byte with engine.json and the
// disc's executable, the split runs in the engine's own environment, a split that fails or is cancelled leaves the folder Splitting for Finish or
// Remove, and the editor files are written once. Through FakeEngine: nothing is downloaded or run
[Collection(ProjectCollection.Name)]
public sealed class EngineFolderTests
{
    // A project of the fake's PAL disc and the user's own tools (no installs)
    private static (FakeEngine Engine, TestProject Project) Setup()
    {
        var engine = new FakeEngine();
        engine.MakeOwnToolchain();
        engine.MakeOwnPython();
        var project = new TestProject(legacy: false);
        project.Project.DiscContentPathPS2 = engine.MakeDisc();
        return (engine, project);
    }

    private static List<string> Lines(Log.LogType type, Action run)
    {
        var lines = new List<string>();
        Action<string, Log.LogType> listener = (line, written) =>
        {
            if (written == type)
            {
                lock (lines)
                {
                    lines.Add(line);
                }
            }
        };
        Log.LineWritten += listener;
        try
        {
            run();
        }
        finally
        {
            Log.LineWritten -= listener;
        }

        return lines;
    }

    // engine.json that doesn't read is said, never taken for a setup that didn't finish; a folder without one is
    [Fact]
    public async Task AnEngineJsonThatDoesntReadIsNoUnfinishedSetup()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            var folder = await EngineSetup.AddAsync(project.Project, null, CancellationToken.None);
            Assert.Null(folder.UnreadableInfo);
            File.WriteAllText(folder.InfoPath, "{ \"Format\": 9 }");

            Assert.False(folder.IsComplete);
            Assert.False(folder.IsUnfinished);
            Assert.Contains("doesn't read", folder.UnreadableInfo);
            Assert.Contains("The engine sources stay as they are until it reads again", EngineFolder.WhyNotAddable(project.Project));

            File.Delete(folder.InfoPath);
            Assert.Null(folder.UnreadableInfo);
            Assert.True(folder.IsUnfinished);
        }
    }

    [Fact]
    public void OnlyThePal101RetailExecutableGetsEngineSources()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            Assert.Null(EngineFolder.WhyNotAddable(project.Project));

            using var ntsc = new FakeDisc(GamePlatform.PS2, DiscRelease.Ps2Ntsc200);
            project.Project.DiscContentPathPS2 = ntsc.Folder;
            Assert.Equal("Engine sources are for PAL 1.01 (SLES-52568) projects; this project's disc is NTSC 2.00 (SLUS-20909)", EngineFolder.WhyNotAddable(project.Project));

            project.Project.DiscContentPathPS2 = null;
            Assert.Contains("the project has no PS2 disc", EngineFolder.WhyNotAddable(project.Project));

            // A PAL executable of the release's CRC that isn't the retail one's bytes
            using var other = new FakeDisc(GamePlatform.PS2, DiscRelease.Ps2Pal101, seed: 7);
            project.Project.DiscContentPathPS2 = other.Folder;
            Assert.Contains("isn't the PAL 1.01 retail executable (its SHA-1 is", EngineFolder.WhyNotAddable(project.Project));

            project.Project.DiscContentPathPS2 = engine.MakeDisc();
            Directory.CreateDirectory(EngineFolder.Of(project.Project).Root);
            Assert.Contains("Finish Adding Engine Sources", EngineFolder.WhyNotAddable(project.Project));
        }
    }

    [Fact]
    public async Task AddingCopiesTheTreeAndTheExecutableAndSplitsInTheEnginesEnvironment()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            Environment.SetEnvironmentVariable("PYTHONPATH", "/somewhere/else");
            var steps = new List<string>();
            EngineFolder folder;
            try
            {
                folder = await EngineSetup.AddAsync(project.Project, new SynchronousProgress(steps.Add), CancellationToken.None);
            }
            finally
            {
                Environment.SetEnvironmentVariable("PYTHONPATH", null);
            }

            Assert.Equal(Path.Combine(project.Project.ProjectPath, "engine"), folder.Root);
            foreach (var (path, text) in engine.PristineFiles)
            {
                Assert.Equal(text, File.ReadAllText(Path.Combine(folder.Root, path)));
            }

            Assert.Equal(engine.RetailExecutable, File.ReadAllBytes(folder.RetailExecutablePath));
            var info = folder.ReadInfo()!;
            Assert.Equal(EngineSetupState.Complete, info.Setup);
            Assert.Equal(FakeEngine.Commit, info.BaseCommit);
            Assert.Equal(engine.TreeSha256, info.BaseTreeSha256);
            Assert.Equal(1, info.ContractVersion);
            Assert.Equal(DiscRelease.Ps2Pal101, info.Release);
            Assert.Equal(RetailExecutables.Pal, info.RetailExecutable);
            Assert.Null(info.BasedOn);
            Assert.Equal(ModManifest.CurrentTtLab.ToString(), info.AddedWith);
            Assert.Contains(steps, step => step.StartsWith("Splitting", StringComparison.Ordinal));

            // The split: the user's own Python in the folder, the toolchain's variables, the user's Python variables out
            var split = Assert.Single(engine.CommandsOf("python"), command => command.Arguments.Contains("tools/split.py"));
            Assert.Equal(engine.Options.OwnPython, split.FileName);
            Assert.Equal(["-X", "utf8", "tools/split.py"], split.Arguments);
            Assert.Equal(folder.Root, split.WorkingDirectory);
            Assert.Equal(engine.Options.OwnToolchain, split.Environment["PS2DEV"]);
            Assert.Equal(Path.Combine(engine.Options.OwnToolchain!, "ps2sdk"), split.Environment["PS2SDK"]);
            Assert.Equal("ps2", split.Environment["PLATFORM"]);
            Assert.Equal("C", split.Environment["LC_ALL"]);
            Assert.Equal("1", split.Environment["PYTHONDONTWRITEBYTECODE"]);
            Assert.Null(split.Environment["PYTHONPATH"]);
            Assert.True(split.Environment.ContainsKey("PYTHONPATH"));
            Assert.True(Directory.Exists(Path.Combine(folder.Root, "asm")));
            Assert.True(File.Exists(Path.Combine(folder.Root, "build.ninja")));
            Assert.True(File.Exists(Path.Combine(folder.Root, "build", "compile_commands.json")));

            // The stamps of what it was split and configured with, the editor files
            var stamps = EngineStamps.Read(folder);
            Assert.NotNull(stamps.Split);
            Assert.NotNull(stamps.Configure);
            Assert.True(File.Exists(Path.Combine(folder.Root, ".vscode", "extensions.json")));
            Assert.True(File.Exists(Path.Combine(folder.Root, ".vscode", "settings.json")));
            Assert.Contains("TT Lab has engine sources", EngineFolder.WhyNotAddable(project.Project)!.Replace("The project", "TT Lab"));
            // Nothing of the copy is left next to the folder
            Assert.False(Directory.Exists(folder.Root + ".tt-lab-adding"));
        }
    }

    [Fact]
    public async Task AFailedSplitLeavesSplittingWhichFinishOrRemoveTakeCareOf()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            engine.SplitExitCode = 3;
            engine.SplitOutput.Add("splat: segment overlaps");
            EngineSetupException? failed = null;
            var errors = Lines(Log.LogType.Error, () => failed = Assert.ThrowsAsync<EngineSetupException>(() =>
                EngineSetup.AddAsync(project.Project, null, CancellationToken.None)).GetAwaiter().GetResult());

            Assert.Contains("exit code 3", failed!.Message);
            Assert.Contains(errors, line => line.EndsWith(": splat: segment overlaps", StringComparison.Ordinal));
            var folder = EngineFolder.Of(project.Project);
            Assert.Equal(EngineSetupState.Splitting, folder.ReadInfo()!.Setup);
            Assert.False(folder.IsComplete);

            // Finish runs the split again with the disc's executable copied in again
            File.WriteAllText(folder.RetailExecutablePath, "changed");
            engine.SplitExitCode = 0;
            await EngineSetup.FinishAsync(project.Project, null, CancellationToken.None);
            Assert.True(folder.IsComplete);
            Assert.Equal(engine.RetailExecutable, File.ReadAllBytes(folder.RetailExecutablePath));
            Assert.Equal(2, engine.CommandsOf("python").Count(command => command.Arguments.Contains("tools/split.py")));

            // Remove takes the folder away
            EngineSetup.Remove(project.Project);
            Assert.False(folder.Exists);
            Assert.Null(EngineFolder.WhyNotAddable(project.Project));
        }
    }

    [Fact]
    public async Task ACancelledSplitIsKilledAndLeavesSplitting()
    {
        var (engine, project) = Setup();
        using (engine)
        using (project)
        {
            engine.HoldsSplit = true;
            using var cancel = new CancellationTokenSource();
            var adding = EngineSetup.AddAsync(project.Project, new SynchronousProgress(step =>
            {
                if (step.StartsWith("Splitting", StringComparison.Ordinal))
                {
                    cancel.CancelAfter(TimeSpan.FromMilliseconds(200));
                }
            }), cancel.Token);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adding);

            var folder = EngineFolder.Of(project.Project);
            Assert.Equal(EngineSetupState.Splitting, folder.ReadInfo()!.Setup);
            Assert.False(File.Exists(EngineStamps.PathOf(folder)));
        }
    }

    [Fact]
    public async Task MissingToolsAreNamedBeforeAnythingIsWritten()
    {
        using var engine = new FakeEngine();
        using var project = new TestProject(legacy: false);
        project.Project.DiscContentPathPS2 = engine.MakeDisc();

        var missing = await Assert.ThrowsAsync<EngineToolsMissingException>(() => EngineSetup.AddAsync(project.Project, null, CancellationToken.None));

        Assert.Contains(missing.Problems, problem => problem.Contains("The PS2 toolchain isn't installed"));
        Assert.False(EngineFolder.Of(project.Project).Exists);
    }

    [Fact]
    public void TheEditorFilesAreWrittenOnceAndNeverOverwritten()
    {
        using var engine = new FakeEngine();
        var folder = new EngineFolder(Path.Combine(engine.Root, "engine"));
        Directory.CreateDirectory(folder.Root);

        EngineSetup.WriteEditorFiles(folder);

        var settings = Path.Combine(folder.Root, ".vscode", "settings.json");
        var extensions = Path.Combine(folder.Root, ".vscode", "extensions.json");
        Assert.Contains("\"files.eol\": \"\\n\"", File.ReadAllText(settings));
        Assert.Contains("\"C_Cpp.intelliSenseEngine\": \"disabled\"", File.ReadAllText(settings));
        Assert.Contains("llvm-vs-code-extensions.vscode-clangd", File.ReadAllText(extensions));
        Assert.Contains("ms-vscode.cpptools", File.ReadAllText(extensions));

        File.WriteAllText(settings, "{ \"mine\": true }");
        File.Delete(extensions);
        EngineSetup.WriteEditorFiles(folder);

        Assert.Equal("{ \"mine\": true }", File.ReadAllText(settings));
        Assert.True(File.Exists(extensions));
        // The decomp ignores them, they're never engine changes
        Assert.True(TT_Lab.Tools.Engine.Patches.IgnoreRules.Parse(FakeEngine.GitIgnore).IsIgnored(".vscode/settings.json", false));
    }

    [Fact]
    public void EngineJsonIsWrittenTheSameAndReadStrictly()
    {
        using var engine = new FakeEngine();
        var path = Path.Combine(engine.Root, EngineInfo.FileName);
        var info = new EngineInfo
        {
            BaseCommit = FakeEngine.Commit,
            BaseTreeSha256 = engine.TreeSha256,
            RetailExecutable = RetailExecutables.Pal,
            BasedOn = new EngineBase("author.base", "1.2.0", new string('a', 64)),
            Setup = EngineSetupState.Complete
        };

        info.Write(path);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(info, EngineInfo.Read(path));
        EngineInfo.Read(path).Write(path);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.DoesNotContain((byte)'\r', bytes);

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Format\": 1", "\"Format\": 2"));
        Assert.Contains("made by a newer TT Lab", Assert.Throws<InvalidDataException>(() => EngineInfo.Read(path)).Message);
        info.Write(path);
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Setup\": \"Complete\"", "\"Setup\": \"Halfway\""));
        Assert.Contains("Setup is Halfway", Assert.Throws<InvalidDataException>(() => EngineInfo.Read(path)).Message);
    }

    // The engine folder's split and builds write tens of thousands of files, none of the tree's: the project's watcher leaves them alone and
    // still follows the folders the tree shows
    [Fact]
    public async Task ThousandsOfFilesWrittenUnderTheEngineFolderSyncNothing()
    {
        using var project = new TestProject(legacy: false);
        var syncs = 0;
        using var watcher = new ProjectTreeWatcher(project.Project.ProjectPath, () => Interlocked.Increment(ref syncs));
        var asm = Path.Combine(project.Project.ProjectPath, "engine", "asm");
        for (var folder = 0; folder < 100; folder++)
        {
            var directory = Path.Combine(asm, $"segment{folder}");
            Directory.CreateDirectory(directory);
            for (var file = 0; file < 200; file++)
            {
                File.WriteAllText(Path.Combine(directory, $"func_{file:X8}.s"), "nop\n");
            }
        }

        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.Equal(0, Volatile.Read(ref syncs));

        Directory.CreateDirectory(Path.Combine(project.AssetsPath, "New folder"));
        for (var i = 0; i < 100 && Volatile.Read(ref syncs) == 0; i++)
        {
            await Task.Delay(50);
        }

        Assert.True(Volatile.Read(ref syncs) > 0);
    }

    // The folders the tree shows made after the watcher started are watched too
    [Fact]
    public async Task AShownFolderMadeLaterIsWatched()
    {
        using var project = new TestProject(legacy: false);
        var disc = Path.Combine(project.Project.ProjectPath, "disc");
        if (Directory.Exists(disc))
        {
            Directory.Delete(disc, true);
        }

        var syncs = 0;
        using var watcher = new ProjectTreeWatcher(project.Project.ProjectPath, () => Interlocked.Increment(ref syncs));
        Directory.CreateDirectory(disc);
        for (var i = 0; i < 100 && Volatile.Read(ref syncs) == 0; i++)
        {
            await Task.Delay(50);
        }

        var before = Volatile.Read(ref syncs);
        Assert.True(before > 0);
        await Task.Delay(TimeSpan.FromSeconds(1));
        before = Volatile.Read(ref syncs);
        Directory.CreateDirectory(Path.Combine(disc, "ps2", "Crash6"));
        for (var i = 0; i < 100 && Volatile.Read(ref syncs) == before; i++)
        {
            await Task.Delay(50);
        }

        Assert.True(Volatile.Read(ref syncs) > before);
    }

    // Progress<T> posts to the thread pool, these report where they're called
    private sealed class SynchronousProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
