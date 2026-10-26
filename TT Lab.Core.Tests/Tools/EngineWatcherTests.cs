using System.Collections.Concurrent;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Install;

namespace TT_Lab.Tests.Tools;

// What the engine's watcher tells (the decomp design's 4.2): sources under src/ and include/ and the split's and configure's inputs, the
// engine's AgentLab additions, never the builds' and the split's output or the editors' own files, and the engine folder made or taken away
public sealed class EngineWatcherTests : IDisposable
{
    private readonly string _project = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"engine_watcher_{Guid.NewGuid():N}");

    public EngineWatcherTests()
    {
        Directory.CreateDirectory(_project);
    }

    public void Dispose()
    {
        ToolFolders.DeleteTree(_project);
    }

    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    private string Engine => Path.Combine(_project, "engine");

    private void MakeEngine()
    {
        foreach (var folder in new[] { "src/game", "include/game", "tools", "build", "asm" })
        {
            Directory.CreateDirectory(Path.Combine(Engine, folder));
        }

        File.WriteAllText(Path.Combine(Engine, "src", "game", "a.cpp"), "int a = 1;\n");
    }

    private static void Write(string path, string text = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // Every kind the watcher tells of the writes: what it told once it told something (or nothing in a second) and the settle time twice more
    // passed, so a loaded machine's late events still count
    private static async Task<EngineChanges> ToldAsync(EngineWatcher watcher, Action write)
    {
        var told = new ConcurrentQueue<EngineChanges>();
        void Listen(EngineChanges changes) => told.Enqueue(changes);
        watcher.Changed += Listen;
        try
        {
            write();
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (told.IsEmpty && waited.Elapsed < TimeSpan.FromSeconds(1))
            {
                await Task.Delay(20);
            }

            await Task.Delay(Settle * 2);
        }
        finally
        {
            watcher.Changed -= Listen;
        }

        return told.Aggregate(EngineChanges.None, (all, changes) => all | changes);
    }

    [Theory]
    [InlineData("src/game/a.cpp", EngineChanges.Sources)]
    [InlineData("src\\game\\new.h", EngineChanges.Sources)]
    [InlineData("include/game/a.h", EngineChanges.Sources)]
    [InlineData("symbol_addrs.txt", EngineChanges.Sources)]
    [InlineData("splat.yaml", EngineChanges.Sources)]
    [InlineData("configure.py", EngineChanges.Sources)]
    [InlineData("tools/split.py", EngineChanges.Sources)]
    [InlineData("tools/fix_asm.py", EngineChanges.Sources)]
    [InlineData("retired.txt", EngineChanges.Sources)]
    [InlineData("fragments.txt", EngineChanges.Sources)]
    [InlineData("ps2sdk.txt", EngineChanges.Sources)]
    [InlineData("tools/make_ld.py", EngineChanges.Sources)]
    [InlineData("tools/ps2_crc.py", EngineChanges.Sources)]
    [InlineData("agentlab.json", EngineChanges.AgentLab)]
    [InlineData("build/SLES_525.68.elf", EngineChanges.None)]
    [InlineData("build/tt-lab/state.json", EngineChanges.None)]
    [InlineData("asm/main.s", EngineChanges.None)]
    [InlineData("build.ninja", EngineChanges.None)]
    [InlineData(".ninja_log", EngineChanges.None)]
    [InlineData("engine.json", EngineChanges.None)]
    [InlineData("tools/other/helper.py", EngineChanges.None)]
    [InlineData("src/game/.a.cpp.swp", EngineChanges.None)]
    [InlineData("src/game/a.cpp~", EngineChanges.None)]
    [InlineData("src/game/4913", EngineChanges.None)]
    [InlineData("src/game/a.cpp.tmp", EngineChanges.None)]
    public void APathChangesWhatItsReadFor(string path, object changes)
    {
        // EngineChanges is the core's own, a test method's parameters are public
        Assert.Equal((EngineChanges)changes, EngineWatcher.ChangeOf(path));
    }

    [Fact]
    public async Task SourcesAndTheAdditionsAreToldAndTheBuildsOutputIsnt()
    {
        MakeEngine();
        using var watcher = new EngineWatcher(_project, EngineChanges.Sources | EngineChanges.AgentLab, Settle);

        Assert.Equal(EngineChanges.Sources, await ToldAsync(watcher, () => File.AppendAllText(Path.Combine(Engine, "src", "game", "a.cpp"), "int b;\n")));
        Assert.Equal(EngineChanges.Sources, await ToldAsync(watcher, () => Write(Path.Combine(Engine, "include", "game", "b.h"))));
        Assert.Equal(EngineChanges.Sources, await ToldAsync(watcher, () => Write(Path.Combine(Engine, "symbol_addrs.txt"))));
        Assert.Equal(EngineChanges.Sources, await ToldAsync(watcher, () => Write(Path.Combine(Engine, "tools", "split.py"))));
        Assert.Equal(EngineChanges.AgentLab, await ToldAsync(watcher, () => Write(Path.Combine(Engine, "agentlab.json"), "{}")));
        // Saved through a temporary file renamed over it
        Assert.Equal(EngineChanges.AgentLab, await ToldAsync(watcher, () =>
        {
            Write(Path.Combine(Engine, "agentlab.json.new"), "{ }");
            File.Move(Path.Combine(Engine, "agentlab.json.new"), Path.Combine(Engine, "agentlab.json"), true);
        }));
        Assert.Equal(EngineChanges.None, await ToldAsync(watcher, () =>
        {
            for (var file = 0; file < 200; file++)
            {
                Write(Path.Combine(Engine, "build", "src", "game", $"o{file}.o"));
                Write(Path.Combine(Engine, "asm", $"f{file}.s"));
            }

            Write(Path.Combine(Engine, ".ninja_log"));
            Write(Path.Combine(Engine, "src", "game", ".a.cpp.swp"));
        }));
    }

    // The writes come 50 ms apart and the settle time is 2 s: a loaded test host stalled for more than the 1 s it was between two of them, and the
    // changes were told twice
    [Fact]
    public async Task ChangesInARowAreToldOnceTheyStop()
    {
        MakeEngine();
        var settle = TimeSpan.FromSeconds(2);
        using var watcher = new EngineWatcher(_project, EngineChanges.Sources | EngineChanges.AgentLab, settle);
        var told = new ConcurrentQueue<EngineChanges>();
        watcher.Changed += told.Enqueue;

        for (var write = 0; write < 5; write++)
        {
            File.AppendAllText(Path.Combine(Engine, "src", "game", "a.cpp"), "// more\n");
            if (write == 2)
            {
                Write(Path.Combine(Engine, "agentlab.json"), "{}");
            }

            await Task.Delay(50);
        }

        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (told.IsEmpty && waited.Elapsed < TimeSpan.FromSeconds(15))
        {
            await Task.Delay(20);
        }

        await Task.Delay(settle + TimeSpan.FromMilliseconds(500));
        Assert.Equal([EngineChanges.Sources | EngineChanges.AgentLab], told);
    }

    [Fact]
    public async Task AWatcherOfTheAdditionsAloneTellsNothingOfTheSources()
    {
        MakeEngine();
        using var watcher = new EngineWatcher(_project, EngineChanges.AgentLab, Settle);

        Assert.Equal(EngineChanges.None, await ToldAsync(watcher, () => File.AppendAllText(Path.Combine(Engine, "src", "game", "a.cpp"), "int b;\n")));
        Assert.Equal(EngineChanges.AgentLab, await ToldAsync(watcher, () => Write(Path.Combine(Engine, "agentlab.json"), "{}")));
    }

    // Add Engine Sources moves the folder into place once it's whole, and Remove takes it away
    [Fact]
    public async Task AnEngineFolderMadeLaterIsWatchedAndOneTakenAwayIsTold()
    {
        using var watcher = new EngineWatcher(_project, EngineChanges.Sources | EngineChanges.AgentLab, Settle);
        var adding = Path.Combine(_project, "engine.tt-lab-adding");
        Directory.CreateDirectory(Path.Combine(adding, "src", "game"));
        File.WriteAllText(Path.Combine(adding, "src", "game", "a.cpp"), "int a = 1;\n");

        Assert.Equal(EngineChanges.Sources | EngineChanges.AgentLab, await ToldAsync(watcher, () => Directory.Move(adding, Engine)));
        Assert.Equal(EngineChanges.Sources, await ToldAsync(watcher, () => File.AppendAllText(Path.Combine(Engine, "src", "game", "a.cpp"), "int b;\n")));
        Assert.Equal(EngineChanges.Sources | EngineChanges.AgentLab, await ToldAsync(watcher, () => ToolFolders.DeleteTree(Engine)));
        // Folders elsewhere in the project aren't the engine's
        Assert.Equal(EngineChanges.None, await ToldAsync(watcher, () => Directory.CreateDirectory(Path.Combine(_project, "engines"))));
    }

    // Disposed well within the settle time of the change it saw (a loaded test host took the 300 ms it had before for 50)
    [Fact]
    public async Task ADisposedWatcherTellsNothing()
    {
        MakeEngine();
        var settle = TimeSpan.FromSeconds(2);
        var watcher = new EngineWatcher(_project, EngineChanges.Sources, settle);
        var told = new ConcurrentQueue<EngineChanges>();
        watcher.Changed += told.Enqueue;

        File.AppendAllText(Path.Combine(Engine, "src", "game", "a.cpp"), "int b;\n");
        await Task.Delay(100);
        watcher.Dispose();
        await Task.Delay(settle + TimeSpan.FromMilliseconds(500));

        Assert.Empty(told);
    }
}
