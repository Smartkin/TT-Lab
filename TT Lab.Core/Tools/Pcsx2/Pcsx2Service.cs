using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Tools.Engine;
using TT_Lab.Tools.Engine.Mods;
using TT_Lab.Util;
using ChunkLinks = TT_Lab.Assets.Instance.ChunkLinks;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tools.Pcsx2;

/// <summary>
/// Plays a chunk of the open project in PCSX2 (the Play button of its scene's toolbar, settings in Preferences > Direct Game Launch)
/// and reloads it in the game when saving changed the chunks the game plays: they're built again (the build cache skips the ones
/// nothing changed in), copied into the dev folder and the game starts the chunk again. The PS2 version's releases in
/// <see cref="GameRelease"/>. The default chunk and the startup's and language's files are built with the chunks: the game reads the
/// default chunk and the startup's files only as it boots, so a reload that changed them boots the game again. A project with engine
/// sources plays their development build (<see cref="DevelopmentBuild"/>, the decomp design's 4.2): built first, read for its symbols,
/// booted as it's built with STARTCHUNK.TXT naming the chunk, and built again by a reload once its sources changed, a changed executable
/// booting the game again
/// </summary>
internal sealed class Pcsx2Service : IDisposable
{
    private static readonly TimeSpan SaveSettleTime = TimeSpan.FromSeconds(1);

    private readonly ProjectManager _projectManager;
    private readonly SemaphoreSlim _building = new(1, 1);
    private IGameSession? _session;
    private Launch? _launch;
    // The files the game reads only as it boots that changed in the folder since it booted. A newer reload cancels an older one, which may
    // have copied them already
    private readonly HashSet<string> _changedSinceBoot = [];
    private CancellationTokenSource? _pendingReload;
    private CancellationTokenSource? _saveSettle;
    private readonly BehaviorSubject<LabURI?> _playing = new(null);
    private readonly BehaviorSubject<bool> _preparingGame = new(false);
    // What Play is getting ready, which Stop and a newer Play cancel; and which Play it is, a newer one's watcher stays when an older fails
    private CancellationTokenSource? _preparation;
    private int _plays;
    // The engine's sources of the project Play started a development build of, watched while it plays: a reload builds it again once they
    // changed (1), a reload on saving starts once they do
    private EngineWatcher? _engineWatcher;
    private int _engineChanged;
    // The session BootAgainAsync stops to start the game again, whose end isn't the game's
    private IGameSession? _replacing;

    // How Play started PCSX2, booting the game again starts it the same way. A development build's release (its symbols' addresses) is the
    // one its executable was read as last, the executable the engine folder's (DevelopmentElf), none for a retail release
    internal sealed record Launch(Pcsx2Install Install, GameRelease Release, string Executable, string DiscImage, string StartChunk,
        IReadOnlyList<string> Arguments, LabURI Chunk, string Alias, string? DevelopmentElf = null);

    public Pcsx2Service(ProjectManager projectManager)
    {
        _projectManager = projectManager;
        StartSession = launch => Pcsx2Session.Start(launch.Install, launch.Release, launch.Executable, launch.DiscImage, launch.StartChunk, launch.Arguments);
    }

    // Starts PCSX2 on what Play got ready, its game settings and patches written; the tests' seam
    internal Func<Launch, IGameSession> StartSession { get; set; }

    // How long the engine's sources have to stop changing before a reload on saving starts
    internal TimeSpan EngineSettle { get; set; } = EngineWatcher.DefaultSettle;

    // Whether the engine's sources changed since the development build the game plays was built
    internal bool EngineChangedSinceBuild => Volatile.Read(ref _engineChanged) != 0;

    // Asks for a file when PCSX2 or a disc image isn't found (the title, the filter's name and its patterns), none when nothing is
    // picked. The host gives it its dialogue, without one Play gives up
    public Func<string, string, IReadOnlyList<string>, Task<string?>>? PickFile { get; set; }

    // The service is let go of: the host takes OnSaved off its documents' saving (TT Lab's DI subscribes it)
    public event Action? Disposed;

    public bool IsRunning => _session?.IsRunning == true;

    private int _preparing;

    // From Play getting the chunk ready (its build) until PCSX2's process is gone
    public bool IsGameActive => Volatile.Read(ref _preparing) > 0 || IsRunning;

    /// <summary>
    /// The chunk PCSX2 plays, none once it stopped or closed
    /// </summary>
    public IObservable<LabURI?> Playing => _playing.AsObservable();

    /// <summary>
    /// Whether Play or booting the game again is getting it ready (building what it plays), which Stop stops
    /// </summary>
    public IObservable<bool> Preparing => _preparingGame.AsObservable();

    /// <summary>
    /// Why the chunk can't be played, none when it can
    /// </summary>
    public static string? WhyNotPlayable(LevelChunk chunk)
    {
        if (ProjectContext.Current is not TT_Lab.Project.Project project)
        {
            return "No project is open";
        }

        if (project.VersionOf(chunk) != GamePlatform.PS2)
        {
            return "Only the PS2 version's chunks play in PCSX2";
        }

        if (chunk.IsGlobalDefaultChunk || string.IsNullOrEmpty(chunk.AdditionalPath))
        {
            return "The startup chunk can't be played, open a level's chunk";
        }

        // The development build reads its start chunk into a String, the retail executable's patch has a gap of its own
        var path = GameExecutable.ChunkPath(chunk.AdditionalPath);
        return path.Length > GameExecutable.MaxChunkPathLength && EngineFolder.OfProject(project) == null
            ? $"The game has room for chunk paths of up to {GameExecutable.MaxChunkPathLength} characters, {path} is longer"
            : null;
    }

    public async Task PlayAsync(LabURI chunkUri)
    {
        if (_projectManager.OpenedProject is not TT_Lab.Project.Project project || !AssetManager.Get().DoesAssetExist(chunkUri))
        {
            return;
        }

        var chunk = AssetManager.Get().GetAsset<LevelChunk>(chunkUri);
        if (WhyNotPlayable(chunk) is { } reason)
        {
            Log.WriteLine($"{chunk.Alias} can't be played: {reason}", Log.LogType.Warning);
            return;
        }

        var startChunk = GameExecutable.ChunkPath(chunk.AdditionalPath!);

        // The preferences' arguments for PCSX2, -portable among them moves its settings
        var arguments = CommandLineArguments.Split(Preferences.GetPreference<string>(Preferences.Pcsx2Arguments));
        var install = await FindInstallAsync(arguments);
        var discImage = await FindDiscImageAsync(project);
        if (install == null || discImage == null)
        {
            return;
        }

        Stop();
        var play = Interlocked.Increment(ref _plays);
        // Play's build counts as the game running already, PCSX2's process takes over once it's started
        var preparation = BeginPreparing();
        var launched = false;
        try
        {
            var folder = DevFolder(project);
            var engine = EngineFolder.OfProject(project);
            if (engine != null)
            {
                // From before its build: what changes while it builds may not be in it
                WatchEngine(project);
            }

            var total = Stopwatch.StartNew();
            Log.WriteLine($"Getting {chunk.Alias} ready to play in PCSX2...");
            GameRelease? release = null;
            string? developmentElf = null;
            var prepared = await RunWithProjectBusyAsync($"Error getting {chunk.Alias} ready for PCSX2", async () =>
            {
                if (engine != null)
                {
                    (release, developmentElf) = await BuildDevelopmentAsync(project, engine, preparation.Token);
                }
                else
                {
                    release = GameRelease.Detect(project.DiscContentPathPS2!);
                    if (EngineMods.ModOf(project) is { } engineMod)
                    {
                        Log.WriteLine($"{chunk.Alias} plays on the game's own engine: {engineMod.Manifest.Name}'s engine changes are only on Build ISO's disc, Project > Add " +
                                      "Engine Sources makes engine sources of them, which Play builds", Log.LogType.Warning);
                    }
                }

                preparation.Token.ThrowIfCancellationRequested();
                PrepareToBoot(project, folder, release, startChunk, ChunkWithLinks(chunk), developmentElf);
            }, preparation.Token, $"Stopped getting {chunk.Alias} ready for PCSX2");
            if (!prepared || preparation.IsCancellationRequested)
            {
                return;
            }

            launched = true;
            await LaunchAsync(new Launch(install, release!, folder.ExecutablePath(release!), discImage, startChunk, arguments, chunkUri, chunk.Alias,
                developmentElf), total);
        }
        finally
        {
            EndPreparing(preparation);
            // Nothing plays what it built: PCSX2 didn't start, or a newer Play took over (and watches its own)
            if (Volatile.Read(ref _plays) == play && (!launched || _session == null))
            {
                StopWatchingEngine();
            }
        }
    }

    /// <summary>
    /// Builds the chunks the game plays again and has the game load them, when any of their files changed. When the files the game only
    /// reads as it boots changed, the game boots again
    /// </summary>
    public async Task ReloadAsync()
    {
        if (_session is not { IsRunning: true } || _projectManager.OpenedProject is not TT_Lab.Project.Project project)
        {
            Log.WriteLine("PCSX2 isn't playing a chunk, the Play button of a chunk's scene starts it", Log.LogType.Warning);
            return;
        }

        _pendingReload?.Cancel();
        var cancellation = new CancellationTokenSource();
        _pendingReload = cancellation;
        var total = Stopwatch.StartNew();
        List<string> changed = [];
        GameRelease? rebuilt = null;
        // The game Play started, which may be booting again by now
        var playing = _launch;
        var built = await RunWithProjectBusyAsync("Error building the chunks PCSX2 plays", async () =>
        {
            if (playing is not { } launch)
            {
                return;
            }

            // The engine's development build first when its sources changed: an executable that changed boots the game again. Taken one build
            // at a time, a build that doesn't finish leaves it to the next reload
            if (launch.DevelopmentElf != null && Interlocked.Exchange(ref _engineChanged, 0) != 0)
            {
                try
                {
                    Log.WriteLine("The engine's sources changed since its development build was built, it's built again");
                    var (release, elf) = await BuildDevelopmentAsync(project, EngineFolder.Of(project), cancellation.Token);
                    changed.AddRange(DevFolder(project).WriteDevelopmentBuild(elf, launch.StartChunk));
                    rebuilt = release;
                }
                catch
                {
                    Volatile.Write(ref _engineChanged, 1);
                    throw;
                }
            }

            var chunks = new List<LevelChunk>();
            var start = FindChunk(project, launch.StartChunk);
            if (start != null)
            {
                chunks.AddRange(ChunkWithLinks(start));
            }

            chunks.AddRange(LoadedChunksOf(_session).Select(path => FindChunk(project, path)).OfType<LevelChunk>());
            BuildChunks(project, chunks.Distinct().ToList());
            var folder = DevFolder(project);
            changed.AddRange(folder.CopyBuiltFiles(project.GetBuildFilesPath(GamePlatform.PS2), GamesOwnFiles(project)));
            // A cutscene built for the first time (or the last one gone) changes the retail executable's cutscenes' fixes, which boots the
            // game again
            if (!launch.Release.IsDevelopmentBuild &&
                folder.WriteExecutable(launch.Release, project.DiscContentPathPS2!, launch.StartChunk, HasCutscenes(project)))
            {
                changed.Add(Pcsx2DevFolder.GamePath(launch.Release.Executable));
            }
        }, cancellation.Token);
        // What got into the folder counts whether the rest was built or not (the development build put in before the chunks failed): the game
        // booted again, by this reload or a later one, boots it. Its symbols moved with what changed, the game booted again is driven through
        // the new ones
        if (rebuilt != null && _launch is { } relaunched && ReferenceEquals(relaunched, playing))
        {
            _launch = relaunched with { Release = rebuilt };
        }

        _changedSinceBoot.UnionWith(changed.Where(Pcsx2DevFolder.IsReadAtBoot));
        if (!built)
        {
            return;
        }

        // A newer reload took over, or the game stopped or is booting again
        if (cancellation.IsCancellationRequested || _session is not { IsRunning: true } session || _launch is not { } current)
        {
            return;
        }

        if (_changedSinceBoot.Count > 0)
        {
            await BootAgainAsync(project, session, current, total);
            return;
        }

        if (changed.Count == 0)
        {
            Log.WriteLine("Nothing changed in the chunks PCSX2 plays");
            return;
        }

        try
        {
            Log.WriteLine($"Reloading the chunks in PCSX2 ({changed.Count} files changed), it waits for the game to play if it's paused");
            await session.ReloadAsync(cancellation.Token);
            Log.WriteLine($"Reloaded the chunks in PCSX2 after {total.Elapsed.TotalSeconds:F0} s");
        }
        catch (OperationCanceledException)
        {
            // A newer reload took over
        }
        catch (Exception ex)
        {
            Log.WriteLine($"PCSX2 couldn't reload the chunks: {ex.Message}", Log.LogType.Error);
            Log.WriteLine(ex.ToString(), Log.LogType.Debug);
        }
    }

    // The game boots the way Play started it, the folder made ready the way Play makes it: the chunks the level select lists that the disc
    // lacks are built, it reads the level select again
    private async Task BootAgainAsync(TT_Lab.Project.Project project, IGameSession session, Launch launch, Stopwatch total)
    {
        Log.WriteLine($"The game reads {string.Join(", ", _changedSinceBoot.Order())} only as it boots, PCSX2 boots {launch.Alias} again");
        var preparation = BeginPreparing();
        try
        {
            var prepared = await RunWithProjectBusyAsync($"Error getting {launch.Alias} ready for PCSX2", () =>
                PrepareToBoot(project, DevFolder(project), launch.Release, launch.StartChunk, [], launch.DevelopmentElf), preparation.Token,
                $"Stopped getting {launch.Alias} ready for PCSX2");
            // Stopped or played meanwhile
            if (!prepared || preparation.IsCancellationRequested || _session != session)
            {
                return;
            }

            _replacing = session;
            await session.StopAsync();
            if (_session != session)
            {
                return;
            }

            _session = null;
            session.Dispose();
            await LaunchAsync(launch, total);
        }
        finally
        {
            EndPreparing(preparation);
        }
    }

    private async Task LaunchAsync(Launch launch, Stopwatch total)
    {
        try
        {
            launch.Install.WriteGameSettings(launch.Release);
            launch.Install.WritePatches(launch.Release);
            var session = StartSession(launch);
            session.Exited += () =>
            {
                Log.WriteLine("PCSX2 closed");
                if (_session == session)
                {
                    _playing.OnNext(null);
                    if (!ReferenceEquals(Volatile.Read(ref _replacing), session))
                    {
                        StopWatchingEngine();
                    }
                }
            };
            _session = session;
            _launch = launch;
            _changedSinceBoot.Clear();
            _playing.OnNext(launch.Chunk);
            Log.WriteLine($"PCSX2 is booting {launch.Alias} ({launch.Release.Name}), it goes straight to playing it");
            await session.EnterGameAsync(CancellationToken.None);
            Log.WriteLine($"Playing {launch.Alias} in PCSX2 after {total.Elapsed.TotalSeconds:F0} s, saving reloads it");
        }
        catch (Exception ex)
        {
            Log.WriteLine($"PCSX2 couldn't play {launch.Alias}: {ex.Message}", Log.LogType.Error);
            Log.WriteLine(ex.ToString(), Log.LogType.Debug);
        }
    }

    // The game keeps running when TT Lab closes, only saving (and the engine's sources) stops reloading it
    public void Dispose()
    {
        StopWatchingEngine();
        Disposed?.Invoke();
    }

    public void Stop()
    {
        _pendingReload?.Cancel();
        CancelPreparation();
        StopWatchingEngine();
        if (_session == null)
        {
            return;
        }

        var session = _session;
        _session = null;
        session.Stop();
        session.Dispose();
        _playing.OnNext(null);
    }

    // The host's documents were saved: once saving stops for a second the game reloads what changed of the chunks it plays, when the
    // preferences say so
    public void OnSaved()
    {
        if (!IsRunning || !Preferences.GetPreference<bool>(Preferences.Pcsx2ReloadOnSave))
        {
            return;
        }

        // Saving everything saves the documents one after another, they make one reload. It's posted to the context the save ran in:
        // Avalonia's posts at the priority of the input or job that saved (Normal for a key or a menu), MainThread.Post at Default. A thread
        // without a context hands it to the main thread
        _saveSettle?.Cancel();
        var settle = new CancellationTokenSource();
        _saveSettle = settle;
        var saving = SynchronizationContext.Current;
        Task.Delay(SaveSettleTime, settle.Token).ContinueWith(task =>
        {
            if (task.IsCanceled)
            {
                return;
            }

            if (saving != null)
            {
                saving.Post(_ => _ = ReloadAsync(), null);
                return;
            }

            MainThread.Current.Post(() => _ = ReloadAsync());
        }, TaskScheduler.Default);
    }

    private Task<bool> RunWithProjectBusyAsync(string errorMessage, Action work, CancellationToken cancellation = default, string? stopped = null)
    {
        return RunWithProjectBusyAsync(errorMessage, () =>
        {
            work();
            return Task.CompletedTask;
        }, cancellation, stopped);
    }

    // What Play and booting again get ready counts as the game running already (IsGameActive), Stop cancels it
    private CancellationTokenSource BeginPreparing()
    {
        var preparation = new CancellationTokenSource();
        CancelQuietly(Interlocked.Exchange(ref _preparation, preparation));
        if (Interlocked.Increment(ref _preparing) == 1)
        {
            _preparingGame.OnNext(true);
        }

        return preparation;
    }

    private void EndPreparing(CancellationTokenSource preparation)
    {
        Interlocked.CompareExchange(ref _preparation, null, preparation);
        if (Interlocked.Decrement(ref _preparing) == 0)
        {
            _preparingGame.OnNext(false);
        }

        preparation.Dispose();
    }

    private void CancelPreparation() => CancelQuietly(Volatile.Read(ref _preparation));

    private static void CancelQuietly(CancellationTokenSource? preparation)
    {
        try
        {
            preparation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Done meanwhile
        }
    }

    // The engine's development build of a project, built (ninja does nothing when nothing changed) and read for its symbols, refused with the
    // reason when it isn't of the PAL disc, doesn't build or isn't a development build of a contract this TT Lab plays
    private static async Task<(GameRelease Release, string Elf)> BuildDevelopmentAsync(TT_Lab.Project.Project project, EngineFolder engine, CancellationToken cancellation)
    {
        if (EngineFolder.WhyNotPalDisc(project) is { } reason)
        {
            throw new EngineSetupException($"The project's engine sources can't be played: {reason}");
        }

        var built = await EngineBuild.RunAsync(engine, EngineTarget.Development, cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        if (built.Cancelled)
        {
            throw new EngineSetupException("The engine's development build was cancelled");
        }

        if (!built.Succeeded || built.ExecutablePath is not { } elf)
        {
            throw new EngineSetupException("The engine's development build didn't build: its errors are in the Log");
        }

        return (DevelopmentBuild.ReleaseOf(elf), elf);
    }

    // The engine's sources Play built the development build of, watched until it stops: a change makes the next reload build it again, and
    // starts one when saving reloads
    private void WatchEngine(TT_Lab.Project.Project project)
    {
        var path = Path.GetFullPath(project.ProjectPath);
        Volatile.Write(ref _engineChanged, 0);
        var watcher = new EngineWatcher(path, EngineChanges.Sources | EngineChanges.AgentLab, EngineSettle);
        watcher.Changed += changes => OnEngineChanged(path, changes);
        Interlocked.Exchange(ref _engineWatcher, watcher)?.Dispose();
    }

    private void StopWatchingEngine()
    {
        Interlocked.Exchange(ref _engineWatcher, null)?.Dispose();
    }

    // The engine's sources changed (its AgentLab additions only change how the chunks' scripts compile, which their build sees): with
    // reloading after saving on, the game playing reloads
    private void OnEngineChanged(string projectPath, EngineChanges changes)
    {
        if (changes.HasFlag(EngineChanges.Sources))
        {
            Volatile.Write(ref _engineChanged, 1);
        }

        if (!IsRunning || _projectManager.OpenedProject is not TT_Lab.Project.Project project || Path.GetFullPath(project.ProjectPath) != projectPath ||
            !Preferences.GetPreference<bool>(Preferences.Pcsx2ReloadOnSave))
        {
            return;
        }

        Log.WriteLine(changes.HasFlag(EngineChanges.Sources)
            ? "The engine's sources changed, PCSX2 reloads with its development build built again"
            : "The engine's AgentLab definitions changed, PCSX2 reloads the chunks built with them");
        MainThread.Current.Post(() => _ = ReloadAsync());
    }

    // The work on the thread pool with the project kept from other work, what fails logged; cancelled, it's what stopped it (Stop, a newer
    // reload), said only when told what
    private async Task<bool> RunWithProjectBusyAsync(string errorMessage, Func<Task> work, CancellationToken cancellation = default, string? stopped = null)
    {
        await _building.WaitAsync();
        _projectManager.WorkableProject = false;
        try
        {
            await Task.Run(work);
            return true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (stopped != null)
            {
                Log.WriteLine(stopped);
            }

            return false;
        }
        catch (Exception ex)
        {
            foreach (var line in ProjectManager.BuildFailureLines(errorMessage, ex))
            {
                Log.WriteLine(line, Log.LogType.Error);
            }

            Log.WriteLine(ex.ToString(), Log.LogType.Debug);
            return false;
        }
        finally
        {
            _projectManager.WorkableProject = true;
            _building.Release();
        }
    }

    // The chunks built and the folder made ready to boot: the patched executable (the development build as it's built, with STARTCHUNK.TXT),
    // the archive's files (the last build's archive, the game's own before the first), the build's over them, the sound banks and the level
    // select, which the PAL release's patch and the development build read as the game boots. It's the project's list, where the chunks made in
    // TT Lab are, and those only play once built
    internal static void PrepareToBoot(TT_Lab.Project.Project project, Pcsx2DevFolder folder, GameRelease release, string startChunk, List<LevelChunk> chunks,
        string? developmentElf = null)
    {
        var archive = project.Ps2ArchiveFolder()!;
        var levelSelect = release.LevelSelectPatch != null || release.IsDevelopmentBuild ? LevelSelectText(project) : null;
        if (levelSelect != null)
        {
            chunks.AddRange(ChunksTheDiscLacks(project, levelSelect, Pcsx2DevFolder.ArchiveFiles(archive)));
        }

        BuildChunks(project, chunks.Distinct());
        var extracted = folder.ExtractArchive(archive);
        if (extracted > 0)
        {
            Log.WriteLine($"Took {extracted} files out of the archive in {archive} into {folder.FolderPath}");
        }

        folder.CopyBuiltFiles(project.GetBuildFilesPath(GamePlatform.PS2), GamesOwnFiles(project));
        folder.CopySoundBanks(project.DiscContentPathPS2!);
        if (release.IsDevelopmentBuild)
        {
            var elf = developmentElf ?? throw new ArgumentNullException(nameof(developmentElf), "A development build plays its own executable");
            // Engine sources of a pin before the cutscenes' fixes play the cutscenes the retail game's way
            if (HasCutscenes(project) && CutscenePatch.WhyEngineLacksFixes(elf) is { } why)
            {
                Log.WriteLine(why, Log.LogType.Warning);
            }

            folder.WriteDevelopmentBuild(elf, startChunk);
        }
        else
        {
            folder.WriteExecutable(release, project.DiscContentPathPS2!, startChunk, HasCutscenes(project));
        }

        if (levelSelect != null)
        {
            folder.WriteFile(LevelSelectPath, Encoding.Latin1.GetBytes(levelSelect));
        }
    }

    // Whether the PS2 version's builds write cutscenes (what the retail executable gets the cutscenes' fixes for), not whether Play's folder
    // has them: it keeps the part files of an archive or a build made with cutscenes after the project's are gone. Cutscenes are numbered
    // among the opened project's, another project has none
    internal static bool HasCutscenes(TT_Lab.Project.Project project) =>
        ReferenceEquals(ProjectContext.Current, project) && CutsceneFiles.Built(project, GamePlatform.PS2).Count > 0;

    // The files of the game's own archive (the disc folder's, which builds never write), none without one
    private static HashSet<string> GamesOwnFiles(TT_Lab.Project.Project project)
    {
        try
        {
            return project.DiscContentPathPS2 is { } disc ? Pcsx2DevFolder.ArchiveFiles(disc) : [];
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return [];
        }
    }

    // One build of the chunks, a factory per version: what's wrong with a model several of them have is told once. The default chunk and
    // the startup's and language's files of a version are built with its chunks: the game reads them while it plays, the global objects and
    // their models of the default chunk in place of the levels' copies
    internal static void BuildChunks(TT_Lab.Project.Project project, IEnumerable<LevelChunk> chunks)
    {
        var factories = new Dictionary<GamePlatform, ITwinItemFactory>();
        foreach (var chunk in chunks)
        {
            var platform = project.VersionOf(chunk);
            if (!factories.TryGetValue(platform, out var factory))
            {
                factories[platform] = factory = project.CreateFactory(platform);
            }

            project.PackChunk(chunk.URI, factory);
        }

        foreach (var (platform, factory) in factories)
        {
            project.PackStartupAndLanguage(platform, factory);
        }
    }

    private const string LevelSelectPath = "Startup/LevelSelect.txt";

    private static string? LevelSelectText(TT_Lab.Project.Project project)
    {
        if (LevelSelect.Find(project, GamePlatform.PS2) is not { } file)
        {
            return null;
        }

        var wasLoaded = file.IsLoaded;
        var text = ((IAsset)file).GetData<TextFileData>().Text;
        if (!wasLoaded)
        {
            file.UnloadData();
        }

        return text;
    }

    // The level select's chunks whose files aren't in the archive Play takes the game's files from (the last build's or, before the first,
    // the game's own: Project.Ps2ArchiveFolder)
    internal static IEnumerable<LevelChunk> ChunksTheDiscLacks(TT_Lab.Project.Project project, string levelSelect, IReadOnlySet<string> archive)
    {
        return LevelSelect.Entries(levelSelect)
            .Where(entry => !archive.Contains(Pcsx2DevFolder.GamePath($"{entry.Path}.rm2")))
            .Select(entry => FindChunk(project, entry.Path))
            .OfType<LevelChunk>();
    }

    // None while the game boots or once it stopped
    private static IReadOnlyList<string> LoadedChunksOf(IGameSession? session)
    {
        try
        {
            return session is { IsRunning: true } ? session.LoadedChunks() : [];
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            return [];
        }
    }

    // The game loads the start chunk with the chunks it links. The links are read in a data scope of their own: data loaded when a build
    // starts counts as changed unless an open editor shows it without an edit its files don't have (BuildCache), and the start chunk was built
    // again on every Play and Reload
    internal static List<LevelChunk> ChunkWithLinks(LevelChunk chunk)
    {
        var assetManager = AssetManager.Get();
        var chunks = new List<LevelChunk> { chunk };
        var links = chunk.ChunkResources.Where(assetManager.DoesAssetExist).Select(assetManager.GetAsset).OfType<ChunkLinks>().FirstOrDefault();
        if (links == null)
        {
            return chunks;
        }

        List<LabURI> linked;
        using (new AssetDataScope())
        {
            linked = ((IAsset)links).GetData<ChunkLinksData>().Links.Select(link => link.Path).ToList();
        }

        chunks.AddRange(linked.Where(assetManager.DoesAssetExist).Select(assetManager.GetAsset).OfType<LevelChunk>());
        return chunks;
    }

    // The game's paths are the archive's (levels\earth\hub\beach, any case), a chunk's the folders it's in
    private static LevelChunk? FindChunk(TT_Lab.Project.Project project, string gamePath)
    {
        return AssetManager.Get().GetAllAssetsOf<LevelChunk>().FirstOrDefault(chunk => chunk.AdditionalPath != null
            && project.VersionOf(chunk) == GamePlatform.PS2
            && string.Equals(GameExecutable.ChunkPath(chunk.AdditionalPath), gamePath, StringComparison.OrdinalIgnoreCase));
    }

    private static Pcsx2DevFolder DevFolder(TT_Lab.Project.Project project) => new(Path.Combine(project.ProjectPath, "build", "pcsx2"));

    private async Task<Pcsx2Install?> FindInstallAsync(IReadOnlyList<string> arguments)
    {
        var install = Pcsx2Install.Find(Preferences.GetPreference<string>(Preferences.Pcsx2Path), arguments);
        if (install != null)
        {
            return install;
        }

        Log.WriteLine("PCSX2 wasn't found, pick its executable (Preferences > Direct Game Launch keeps it)", Log.LogType.Warning);
        var picked = await PickAsync("Pick PCSX2's executable", "PCSX2", OperatingSystem.IsWindows() ? ["*.exe"] : ["*"]);
        if (string.IsNullOrEmpty(picked))
        {
            return null;
        }

        Preferences.SetPreference(Preferences.Pcsx2Path, picked);
        Preferences.Save();
        return Pcsx2Install.Find(picked, arguments);
    }

    // The disc PCSX2 boots with: the game streams its videos from it (sceCdSearchFile, past the loader the executable's patched in), a
    // disc of another release plays just as well. The one picked, else the project's own
    private async Task<string?> FindDiscImageAsync(TT_Lab.Project.Project project)
    {
        var configured = Preferences.GetPreference<string>(Preferences.Pcsx2DiscImage);
        if (File.Exists(configured))
        {
            return configured;
        }

        var built = Path.Combine(project.ProjectPath, "build", "image", $"{project.Name}.iso");
        if (File.Exists(built))
        {
            return built;
        }

        Log.WriteLine("Pick a disc image of the game for PCSX2 to boot, the project has none built yet (Preferences > Direct Game Launch keeps it)", Log.LogType.Warning);
        var picked = await PickAsync("Pick a disc image of Crash Twinsanity (PS2)", "Disc images", ["*.iso", "*.bin", "*.chd", "*.cso"]);
        if (string.IsNullOrEmpty(picked))
        {
            return null;
        }

        Preferences.SetPreference(Preferences.Pcsx2DiscImage, picked);
        Preferences.Save();
        return picked;
    }

    private Task<string?> PickAsync(string title, string filterName, IReadOnlyList<string> patterns)
    {
        return PickFile?.Invoke(title, filterName, patterns) ?? Task.FromResult<string?>(null);
    }
}

// A game PCSX2 plays (Pcsx2Session), what Play, Reload and Stop ask of it
internal interface IGameSession : IDisposable
{
    bool IsRunning { get; }

    // PCSX2 closed or its game stopped, raised once
    event Action? Exited;

    Task EnterGameAsync(CancellationToken cancellation);

    Task ReloadAsync(CancellationToken cancellation);

    IReadOnlyList<string> LoadedChunks();

    void Stop();

    Task StopAsync();
}
