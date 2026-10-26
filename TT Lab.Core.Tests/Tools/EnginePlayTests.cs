using System.Text;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Pcsx2;
using Twinsanity.TwinsanityInterchange.Enumerations;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Tools;

// Play with engine sources (the decomp design's 4.2): the development build is built and booted as it's built, STARTCHUNK.TXT naming the
// chunk and the level select always written, the 77AB0100 game settings without patches; a contract or build failure starts nothing; a reload
// after the engine's sources changed builds it again and a changed executable boots the game again, without a change only the chunks reload;
// saving a source reloads when saving reloads; Stop stops the build being made. PCSX2 is a fake session, the engine FakeEngine's
[Collection(ProjectCollection.Name)]
public sealed class EnginePlayTests : IDisposable
{
    private const string StartChunk = "levels\\earth\\hub\\beach";
    private const string LevelSelectText = "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n";

    private readonly FakeEngine _engine = new();
    private readonly TestProject _project = new();
    private readonly FakeDisc _disc = new(GamePlatform.PS2);
    private readonly LevelChunk _beach;
    private readonly string _pcsx2Folder;
    private readonly string _discImage;
    private readonly (string Path, string Image, string Arguments, bool Reload) _preferences;
    private readonly List<Pcsx2Service.Launch> _launches = [];
    private readonly List<FakeGameSession> _sessions = [];
    private readonly Pcsx2Service _service;

    public EnginePlayTests()
    {
        // The disc's executable is the fake engine's PAL one, which engine sources are split from
        File.WriteAllBytes(Path.Combine(_disc.Folder, GameRelease.Pal.Executable), _engine.RetailExecutable);
        _project.Project.DiscContentPathPS2 = _disc.Folder;

        var global = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(global.Name, "Startup"), Path.Combine(global.Name, "Language", "Code"));
        var startup = _project.GetFolder(global, "Startup");
        var defaultChunk = _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default");
        startup.AddChild(defaultChunk);
        var particles = _project.Add(new Particles { Chunk = "startup/default" }, "Global Particles", Constants.LEVEL_PARTICLES_ITEM);
        particles.SetData(new ParticleData(particles));
        particles.Serialize(SerializationFlags.SaveData);
        defaultChunk.ChunkResources.Add(particles.URI);
        AddText(startup, "Startup", "LevelSelect", LevelSelectText);
        AddText(_project.GetFolder(global, "Language", "Code"), "Language/Code", "English", "Hello");

        // Built before and unchanged, the build keeps it
        _beach = _project.Add(new LevelChunk { AdditionalPath = "levels/earth/hub/beach" }, "beach", package: _project.Project.Ps2Package);
        var levels = Path.Combine(_project.Project.ProjectPath, "build", "archives", "Levels", "earth", "hub");
        Directory.CreateDirectory(levels);
        string[] outputs = [Path.Combine(levels, "beach.rm2"), Path.Combine(levels, "beach.sm2")];
        File.WriteAllBytes(outputs[0], [1, 2]);
        File.WriteAllBytes(outputs[1], [3]);
        var cache = BuildCache.Load(_project.Project.ProjectPath, _project.AssetManager);
        cache.Record($"chunk:{_beach.URI}", [], outputs);
        cache.Save();

        // A portable PCSX2 keeps its settings next to it
        _pcsx2Folder = Path.Combine(_engine.Root, "pcsx2");
        Directory.CreateDirectory(_pcsx2Folder);
        File.WriteAllText(Path.Combine(_pcsx2Folder, "pcsx2-qt"), "");
        File.WriteAllText(Path.Combine(_pcsx2Folder, "portable.ini"), "");
        _discImage = Path.Combine(_engine.Root, "Crash.iso");
        File.WriteAllText(_discImage, "");
        _preferences = (Preferences.GetPreference<string>(Preferences.Pcsx2Path), Preferences.GetPreference<string>(Preferences.Pcsx2DiscImage),
            Preferences.GetPreference<string>(Preferences.Pcsx2Arguments), Preferences.GetPreference<bool>(Preferences.Pcsx2ReloadOnSave));
        Preferences.SetPreference(Preferences.Pcsx2Path, Path.Combine(_pcsx2Folder, "pcsx2-qt"));
        Preferences.SetPreference(Preferences.Pcsx2DiscImage, _discImage);
        Preferences.SetPreference(Preferences.Pcsx2Arguments, "");
        Preferences.SetPreference(Preferences.Pcsx2ReloadOnSave, false);

        _service = new Pcsx2Service(_project.Manager)
        {
            EngineSettle = TimeSpan.FromMilliseconds(100),
            StartSession = launch =>
            {
                var session = new FakeGameSession();
                lock (_launches)
                {
                    _launches.Add(launch);
                    _sessions.Add(session);
                }

                return session;
            }
        };
    }

    public void Dispose()
    {
        _service.Stop();
        _service.Dispose();
        Preferences.SetPreference(Preferences.Pcsx2Path, _preferences.Path);
        Preferences.SetPreference(Preferences.Pcsx2DiscImage, _preferences.Image);
        Preferences.SetPreference(Preferences.Pcsx2Arguments, _preferences.Arguments);
        Preferences.SetPreference(Preferences.Pcsx2ReloadOnSave, _preferences.Reload);
        _project.Dispose();
        _disc.Dispose();
        _engine.Dispose();
    }

    private void AddText(Folder folder, string globalPath, string name, string text)
    {
        var file = _project.Add(new TextFile { GlobalPath = globalPath }, name);
        file.SetData(new TextFileData(file, text));
        folder.AddChild(file);
    }

    private async Task<EngineFolder> AddEngineAsync()
    {
        _engine.MakeOwnToolchain();
        _engine.MakeOwnPython();
        return await EngineSetup.AddAsync(_project.Project, null, CancellationToken.None);
    }

    private string DevFolder => Path.Combine(_project.Project.ProjectPath, "build", "pcsx2");

    private int DevelopmentBuilds => _engine.CommandsOf("python").Count(command => command.Arguments.Contains("tools/build.py") && command.Arguments.Contains("--tt-lab-dev"));

    // A development build whose symbols are elsewhere, what building changed sources can make
    private static byte[] MovedDevelopmentElf()
    {
        var symbols = new Dictionary<string, uint>
        {
            [DevelopmentBuild.GameControllerSymbol] = TestElf.GameControllerAddress + 0x40,
            [DevelopmentBuild.ChunkManagerSymbol] = TestElf.ChunkManagerAddress + 0x40,
            [DevelopmentBuild.StartChunkSymbol] = TestElf.StartChunkAddress + 0x40,
            [DevelopmentBuild.VersionSymbol] = TestElf.VersionAddress + 0x40,
        };
        return TestElf.Make(symbols, new Dictionary<uint, uint> { [TestElf.VersionAddress + 0x40] = 1 }, DevelopmentBuild.Crc);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "It never happened");
            await Task.Delay(20);
        }
    }

    private static async Task<List<(string Line, Log.LogType Type)>> EntriesAsync(Func<Task> run)
    {
        var entries = new List<(string, Log.LogType)>();
        void Listen(string line, Log.LogType type)
        {
            lock (entries)
            {
                entries.Add((line, type));
            }
        }

        Log.LineWritten += Listen;
        try
        {
            await run();
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        return entries;
    }

    [Fact]
    public async Task PlayBuildsTheDevelopmentBuildAndBootsItAsItsBuilt()
    {
        await AddEngineAsync();

        await _service.PlayAsync(_beach.URI);

        Assert.Equal(1, DevelopmentBuilds);
        var launch = Assert.Single(_launches);
        var executable = Path.Combine(DevFolder, DevelopmentBuild.Executable);
        Assert.Equal(_engine.DevelopmentElf, File.ReadAllBytes(executable));
        Assert.Equal(Encoding.ASCII.GetBytes(StartChunk + "\n"), File.ReadAllBytes(Path.Combine(DevFolder, DevelopmentBuild.StartChunkFile)));
        // The development build has its level select built in, it reads the project's
        Assert.Equal(LevelSelectText, File.ReadAllText(Path.Combine(DevFolder, "STARTUP", "LEVELSELECT.TXT"), Encoding.Latin1));
        Assert.True(launch.Release.IsDevelopmentBuild);
        Assert.Equal(TestElf.GameControllerAddress, launch.Release.GameControllerPointer);
        Assert.Equal(executable, launch.Executable);
        Assert.Equal(StartChunk, launch.StartChunk);
        Assert.Equal(["-nogui", "-fastboot", "-elf", executable, "--", _discImage], launch.Install.StartInfo(launch.Executable, launch.DiscImage, launch.Arguments).ArgumentList);
        var settings = File.ReadAllText(Path.Combine(_pcsx2Folder, "gamesettings", "77AB0100.ini"));
        Assert.Contains("HostFs = true", settings);
        Assert.Contains("EnablePINE = true", settings);
        Assert.DoesNotContain("EnablePatches", settings);
        Assert.False(File.Exists(Path.Combine(_pcsx2Folder, "patches", "77AB0100.pnach")));
        var session = Assert.Single(_sessions);
        Assert.Equal(1, session.Entered);
        Assert.True(_service.IsRunning);
    }

    [Fact]
    public async Task AProjectWithoutEngineSourcesPlaysThePatchedRetailExecutable()
    {
        File.WriteAllBytes(Path.Combine(_disc.Folder, GameRelease.Pal.Executable), TestElf.WithCrc(TestElf.RetailLike(GameRelease.Pal), GameRelease.Pal.Crc));

        await _service.PlayAsync(_beach.URI);

        Assert.Empty(_engine.Commands);
        var launch = Assert.Single(_launches);
        Assert.Same(GameRelease.Pal, launch.Release);
        Assert.Null(launch.DevelopmentElf);
        Assert.False(File.Exists(Path.Combine(DevFolder, DevelopmentBuild.StartChunkFile)));
        Assert.Equal(Path.Combine(DevFolder, GameRelease.Pal.Executable), launch.Executable);
        Assert.True(File.Exists(launch.Executable));
        Assert.True(File.Exists(Path.Combine(_pcsx2Folder, "patches", "77AB0001.pnach")));
        Assert.Contains("EnablePatches = true", File.ReadAllText(Path.Combine(_pcsx2Folder, "gamesettings", "77AB0001.ini")));
    }

    [Fact]
    public async Task AContractOrBuildFailureStartsNothing()
    {
        await AddEngineAsync();
        _engine.DevelopmentElf = TestElf.Development(version: 2);

        var entries = await EntriesAsync(() => _service.PlayAsync(_beach.URI));

        Assert.Empty(_launches);
        Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.Contains("Error getting beach ready for PCSX2") &&
                                          entry.Line.Contains("contract version 2"));
        Assert.False(_service.IsGameActive);

        _engine.BuildExitCode = 1;
        _engine.BuildOutput.Add("src/game/a.cpp:3:1: error: expected ';' before 'int'");
        entries = await EntriesAsync(() => _service.PlayAsync(_beach.URI));

        Assert.Empty(_launches);
        Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.Contains("expected ';' before 'int'"));
        Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.EndsWith("Error getting beach ready for PCSX2: The engine's development build didn't build: its errors are in the Log", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AReloadAfterTheEnginesSourcesChangedBuildsThemAgainAndBootsAgain()
    {
        var engine = await AddEngineAsync();
        await _service.PlayAsync(_beach.URI);
        Assert.Single(_launches);

        // Nothing of the engine changed: the chunks alone, which didn't change either
        await _service.ReloadAsync();
        Assert.Equal(1, DevelopmentBuilds);
        Assert.Single(_launches);
        Assert.Equal(0, _sessions[0].Reloaded);

        // A source changed and its build made another executable, whose symbols moved
        File.AppendAllText(Path.Combine(engine.Root, "src", "game", "a.cpp"), "int b = 2;\n");
        await WaitUntilAsync(() => _service.EngineChangedSinceBuild);
        _engine.DevelopmentElf = MovedDevelopmentElf();
        await _service.ReloadAsync();

        Assert.Equal(2, DevelopmentBuilds);
        Assert.False(_service.EngineChangedSinceBuild);
        Assert.Equal(2, _launches.Count);
        Assert.True(_sessions[0].Stopped);
        Assert.Equal(_engine.DevelopmentElf, File.ReadAllBytes(Path.Combine(DevFolder, DevelopmentBuild.Executable)));
        Assert.Equal(TestElf.GameControllerAddress + 0x40, _launches[1].Release.GameControllerPointer);
        Assert.Equal(TestElf.StartChunkAddress + 0x40, _launches[1].Release.StartChunkString);

        // The sources are still watched through booting again; a build that didn't change the executable reloads the chunks alone
        File.AppendAllText(Path.Combine(engine.Root, "include", "game", "a.h"), "extern int b;\n");
        await WaitUntilAsync(() => _service.EngineChangedSinceBuild);
        await _service.ReloadAsync();
        Assert.Equal(3, DevelopmentBuilds);
        Assert.Equal(2, _launches.Count);

        // One that doesn't build leaves the game as it is, the next reload tries again
        File.AppendAllText(Path.Combine(engine.Root, "src", "game", "a.cpp"), "oops\n");
        await WaitUntilAsync(() => _service.EngineChangedSinceBuild);
        _engine.BuildExitCode = 1;
        await _service.ReloadAsync();
        Assert.Equal(4, DevelopmentBuilds);
        Assert.Equal(2, _launches.Count);
        Assert.True(_service.EngineChangedSinceBuild);
    }

    [Fact]
    public async Task ADevelopmentBuildPutInBeforeTheChunksFailedBootsWithTheNextReload()
    {
        var engine = await AddEngineAsync();
        await _service.PlayAsync(_beach.URI);

        // The engine's sources changed and a chunk's file can't be put into the folder: the development build is built and put in, the game
        // left as it is
        File.AppendAllText(Path.Combine(engine.Root, "src", "game", "a.cpp"), "int b = 2;\n");
        await WaitUntilAsync(() => _service.EngineChangedSinceBuild);
        _engine.DevelopmentElf = MovedDevelopmentElf();
        File.WriteAllBytes(Path.Combine(_project.Project.ProjectPath, "build", "archives", "Levels", "earth", "hub", "held.rm2"), [4]);
        var held = Path.Combine(DevFolder, "LEVELS", "EARTH", "HUB", "HELD.RM2.tmp");
        Directory.CreateDirectory(held);
        var entries = await EntriesAsync(() => _service.ReloadAsync());

        Assert.Equal(2, DevelopmentBuilds);
        Assert.Single(_launches);
        Assert.Contains(entries, entry => entry.Type == Log.LogType.Error && entry.Line.Contains("Error building the chunks PCSX2 plays"));
        Assert.Equal(_engine.DevelopmentElf, File.ReadAllBytes(Path.Combine(DevFolder, DevelopmentBuild.Executable)));
        Assert.False(_service.EngineChangedSinceBuild);

        // Once the chunks are put in, the game boots the executable it doesn't run yet, driven through its symbols
        Directory.Delete(held);
        await _service.ReloadAsync();

        Assert.Equal(2, DevelopmentBuilds);
        Assert.Equal(2, _launches.Count);
        Assert.Equal(0, _sessions[0].Reloaded);
        Assert.Equal(TestElf.GameControllerAddress + 0x40, _launches[1].Release.GameControllerPointer);
    }

    [Fact]
    public async Task SavingAnEngineSourceReloadsWhenSavingReloads()
    {
        var engine = await AddEngineAsync();
        await _service.PlayAsync(_beach.URI);
        Preferences.SetPreference(Preferences.Pcsx2ReloadOnSave, true);
        _engine.DevelopmentElf = MovedDevelopmentElf();

        File.AppendAllText(Path.Combine(engine.Root, "src", "game", "a.cpp"), "int b = 2;\n");

        await WaitUntilAsync(() => _launches.Count == 2);
        Assert.Equal(2, DevelopmentBuilds);
        // Build output isn't a source
        File.WriteAllText(Path.Combine(engine.Root, "build", "ignored.o"), "");
        await Task.Delay(400);
        Assert.False(_service.EngineChangedSinceBuild);
        Assert.Equal(2, DevelopmentBuilds);
    }

    [Fact]
    public async Task StopStopsTheDevelopmentBuildBeingMade()
    {
        await AddEngineAsync();
        _engine.HoldsBuild = true;
        var preparing = new List<bool>();
        using var listening = _service.Preparing.Subscribe(value =>
        {
            lock (preparing)
            {
                preparing.Add(value);
            }
        });

        var playing = _service.PlayAsync(_beach.URI);
        await WaitUntilAsync(() => EngineBuild.IsRunning);
        Assert.True(_service.IsGameActive);
        _service.Stop();
        await playing;

        Assert.Empty(_launches);
        Assert.False(EngineBuild.IsRunning);
        Assert.False(_service.IsGameActive);
        // What the toolbar's Stop follows
        Assert.Equal([false, true, false], preparing);
    }

    [Fact]
    public async Task EngineProjectsPlayChunksOfAnyPathsLength()
    {
        var chunk = _project.Add(new LevelChunk { AdditionalPath = $"levels/earth/{new string('a', 40)}" }, "long", package: _project.Project.Ps2Package);
        Assert.StartsWith("The game has room for chunk paths of up to 47 characters", Pcsx2Service.WhyNotPlayable(chunk));

        await AddEngineAsync();

        Assert.Null(Pcsx2Service.WhyNotPlayable(chunk));
    }

    // PCSX2 playing the game, as far as Play, Reload and Stop see it
    private sealed class FakeGameSession : IGameSession
    {
        public bool IsRunning { get; private set; } = true;

        public int Entered { get; private set; }

        public int Reloaded { get; private set; }

        public bool Stopped => !IsRunning;

        public event Action? Exited;

        public Task EnterGameAsync(CancellationToken cancellation)
        {
            Entered++;
            return Task.CompletedTask;
        }

        public Task ReloadAsync(CancellationToken cancellation)
        {
            Reloaded++;
            return Task.CompletedTask;
        }

        public IReadOnlyList<string> LoadedChunks() => [];

        public void Stop()
        {
            if (!IsRunning)
            {
                return;
            }

            IsRunning = false;
            Exited?.Invoke();
        }

        public Task StopAsync()
        {
            Stop();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
        }
    }
}
