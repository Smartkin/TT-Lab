using System.Collections.Concurrent;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Enumerations;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// Switching legacy mode off: what the project wrote of the game's packages in place becomes its overrides of them (what was made there its
// own, under the game's package's name) or goes, the packages unpacked again from the game's files (here a copy of them as unpacking wrote
// them); a failure on the way leaves the project's files as they were. And what keeps a project's changes of the game's assets from being a
// mod
[Collection(ProjectCollection.Name)]
public sealed class LegacyConversionTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new();
    private readonly string _unpacked;
    private readonly Func<ProjectManager, string, IReadOnlyCollection<GamePlatform>, string, IProgress<string>, CancellationToken, Task<bool>> _unpack = LegacyConversion.Unpack;
    private readonly List<IReadOnlyCollection<GamePlatform>> _unpackedVersions = [];
    private GameObject _crab = null!;
    private BehaviourGraph _graph = null!;
    private ObjectInstance _crab0 = null!;
    private LevelChunk _beach = null!;

    public LegacyConversionTests()
    {
        _unpacked = Path.Combine(_project.Root, "unpacked");
        // The game's packages unpacked again are what unpacking wrote of them first
        LegacyConversion.Unpack = (_, _, versions, destination, _, _) =>
        {
            _unpackedVersions.Add(versions);
            foreach (var name in versions.SelectMany(version => new[] { RetailPackages.NameOf(version, true), RetailPackages.NameOf(version, false) }))
            {
                CopyFolder(Path.Combine(_unpacked, name), Path.Combine(destination, "assets", name));
            }

            return Task.FromResult(true);
        };
    }

    public void Dispose()
    {
        LegacyConversion.Unpack = _unpack;
        LegacyConversion.Step = null;
        _project.Dispose();
    }

    private ProjectManager Manager => _project.Manager;

    private TT_Lab.Project.Project Opened => (TT_Lab.Project.Project)Manager.OpenedProject!;

    private string ProjectFolder => _project.Project.ProjectPath;

    private string Fresh => Path.Combine(ProjectFolder, "build", LegacyConversion.FreshFolder);

    // The game's assets unpacked, then changed in legacy mode: the crab's values and the graph's script written in place, an instance made
    // in the beach and saved with it
    private void UnpackAndChangeInPlace(Action? unpacked = null)
    {
        _crab = _project.Add(new GameObject(), "Crab", 0x10);
        _crab.SetData(new GameObjectData(_crab) { Name = "CRAB", ExitPointCount = 2 });
        _graph = _project.Add(new BehaviourGraph(), "COM_CRAB", 0x11);
        _graph.SetData(new BehaviourGraphData(_graph) { Graph = "behaviour COM_CRAB {}" });
        _crab0 = AddInstance("Crab 0", 0);
        _beach = new LevelChunk(_project.Project.Ps2Package.URI, "beach") { AdditionalPath = Beach, ChunkResources = [_crab0.URI] };
        _beach.RegenerateUri();
        _project.AssetManager.AddAsset(_beach);
        Unpack(unpacked);

        ((IAsset)_crab).GetData<GameObjectData>().ExitPointCount = 4;
        _crab.Save();
        ((IAsset)_graph).GetData<BehaviourGraphData>().Graph = "behaviour COM_CRAB { state Walk {} }";
        _graph.Save();
        var crab1 = AddInstance("Crab 1", 1);
        crab1.Serialize(SerializationFlags.SaveData);
        _beach.ChunkResources.Add(crab1.URI);
        _beach.Serialize();
    }

    // The game's packages as unpacking writes them and a copy of them, what unpacking them again gives. What happened to the project after
    // its unpack (an earlier TT Lab's unpack writing files otherwise, changes outside legacy mode) comes after the copy, the record of what
    // unpacking wrote for the project made again after it
    private void Unpack(Action? unpacked = null)
    {
        _project.WriteRetail();
        RetailManifest.Write(_project.Project, RetailPackages.Names);
        foreach (var name in RetailPackages.Names)
        {
            CopyFolder(Path.Combine(_project.AssetsPath, name), Path.Combine(_unpacked, name));
        }

        if (unpacked != null)
        {
            unpacked();
            RetailManifest.Write(_project.Project, RetailPackages.Names);
        }
    }

    private BehaviourGraph AddHermit(string script)
    {
        var hermit = _project.Add(new BehaviourGraph(), "COM_HERMIT", 0x13);
        hermit.SetData(new BehaviourGraphData(hermit) { Graph = script });
        return hermit;
    }

    // The asset's data file in the game's package, whatever the project's override has
    private string InPlace(SerializableAsset asset) => Path.Combine(ProjectFolder, asset.RetailDataLoadPath);

    // Outside legacy mode, the project's override of the game's asset takes the change
    private void SaveOutsideLegacyMode(SerializableAsset asset)
    {
        _project.Project.LegacyMode = false;
        asset.Save();
        _project.Project.LegacyMode = true;
    }

    private static async Task<(T Result, List<string> Lines)> Logged<T>(Func<Task<T>> action)
    {
        var lines = new ConcurrentQueue<string>();
        void Listener(string line, Log.LogType type) => lines.Enqueue(line);
        Log.LineWritten += Listener;
        try
        {
            return (await action(), lines.ToList());
        }
        finally
        {
            Log.LineWritten -= Listener;
        }
    }

    private ObjectInstance AddInstance(string name, UInt32 id)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = Beach, AdditionalPath = Beach, LayoutID = 0 }, name, id, _project.Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance));
        return instance;
    }

    private static void CopyFolder(string from, string to)
    {
        if (!Directory.Exists(from))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    // Every file of a folder by its path in it, with its SHA-256
    private static Dictionary<string, string> FilesOf(string folder)
    {
        return Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(file => Path.GetRelativePath(folder, file).Replace('\\', '/'), FileListing.Sha256OfFile)
            : [];
    }

    private Dictionary<string, string> RetailFiles(string assets) => RetailPackages.Names.ToDictionary(name => name, name => string.Join("\n", FilesOf(Path.Combine(assets, name))
        .OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key} {pair.Value}")));

    private Dictionary<string, string> OwnFiles() => FilesOf(Path.Combine(_project.AssetsPath, "Test"));

    private static bool ProjectFileSaysLegacy(string folder)
    {
        var file = Directory.GetFiles(folder, "*.tson").Single();
        return Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file))["LegacyMode"]!.ToObject<bool>();
    }

    [Fact]
    public async Task WhatWasWrittenInPlaceBecomesTheProjectsOverrides()
    {
        UnpackAndChangeInPlace();
        var asked = new List<int>();
        Manager.AskLegacySwitchOff = written =>
        {
            asked.Add(written);
            return Task.FromResult(LegacySwitchOff.Convert);
        };

        Assert.True(await LegacyConversion.TurnOffAsync(Manager));

        // The crab, the graph, the beach and the instance made in it
        Assert.Equal([4], asked);
        Assert.Equal(GamePlatform.PS2, Assert.Single(Assert.Single(_unpackedVersions)));
        var project = Opened;
        Assert.NotSame(_project.Project, project);
        Assert.False(project.LegacyMode);
        Assert.False(ProjectFileSaysLegacy(ProjectFolder));
        // The game's packages are what unpacking wrote, and say so
        Assert.Equal(RetailFiles(_unpacked), RetailFiles(_project.AssetsPath));
        foreach (var name in RetailPackages.Names)
        {
            Assert.True((await RetailManifest.VerifyAsync(project, name)).IsUnchanged, name);
        }

        var crab = project.AssetManager.GetAsset<GameObject>(_crab.URI);
        Assert.Equal((byte)4, ((IAsset)crab).GetData<GameObjectData>().ExitPointCount);
        Assert.Equal(["AssetData.ExitPointCount"], project.Overrides.ProjectOverrideOf(crab)!.Override.Delta.Set.Keys);
        var graph = project.AssetManager.GetAsset<BehaviourGraph>(_graph.URI);
        Assert.Equal("behaviour COM_CRAB { state Walk {} }", ((IAsset)graph).GetData<BehaviourGraphData>().Graph);
        Assert.NotNull(project.Overrides.ReplacementPath(graph));

        // What was made in the game's beach is the project's addition to it, which the beach's override lists
        var moved = new LabURI($"res://Test/PS2/{Beach}/ObjectInstance/Layout_0/Crab 1");
        var crab1 = project.AssetManager.GetAsset<ObjectInstance>(moved);
        Assert.Equal(project.BasePackage.URI, crab1.Package);
        Assert.Equal(project.Ps2Package.URI, crab1.Extends);
        var beach = project.AssetManager.GetAsset<LevelChunk>(_beach.URI);
        Assert.Equal([_crab0.URI, moved], beach.ChunkResources);
        Assert.True(beach.Owns(crab1));
        Assert.False(project.AssetManager.DoesAssetExist(new LabURI($"res://PS2/{Beach}/ObjectInstance/Layout_0/Crab 1")));

        Assert.Empty(LegacyWrites.Of(project));
        Assert.False(File.Exists(LegacyWrites.PathOf(project)));
        Assert.False(Directory.Exists(Fresh));
        Assert.DoesNotContain(Directory.GetDirectories(Path.Combine(ProjectFolder, "build")), folder => Path.GetFileName(folder).StartsWith("legacy-backup", StringComparison.Ordinal));
        Assert.Null(await RetailState.WhyNotExportableAsync(project));
    }

    // What's made in a chunk in legacy mode and moved to another layout in the inspector stays there, its URI keeping its first layout, and goes
    // into the override of the chunk with what's changed of the chunk
    [Fact]
    public async Task AnInstanceMadeInLegacyModeKeepsTheLayoutItWasMovedTo()
    {
        UnpackAndChangeInPlace();
        var moved = _project.AssetManager.GetAsset<ObjectInstance>(new LabURI($"res://PS2/{Beach}/ObjectInstance/Layout_0/Crab 1"));
        moved.LayoutID = 3;
        moved.Serialize();
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);

        Assert.True(await LegacyConversion.TurnOffAsync(Manager));

        Assert.Equal(3, Opened.AssetManager.GetAllAssetsOf<ObjectInstance>().Single(instance => instance.InvariantName == "Crab 1").LayoutID);
        var overrides = Directory.GetFiles(Path.Combine(_project.AssetsPath, "Test", "PS2", Beach.Replace('/', Path.DirectorySeparatorChar)), "*.override");
        var file = OverrideFile.Read(Assert.Single(overrides));
        Assert.Single(file.Added);
        Assert.NotEmpty(file.Delta.Lists);
    }

    [Fact]
    public async Task TheDiscsMusicAndVideosDontKeepLegacyModeOn()
    {
        // The tree lists them as rows of no package, the project opened again as well
        var music = Path.Combine(ProjectFolder, "disc", "ps2", "Crash6");
        Directory.CreateDirectory(music);
        File.WriteAllBytes(Path.Combine(music, "Music.mh"), [1]);
        File.WriteAllBytes(Path.Combine(music, "Music.mb"), [2]);
        File.WriteAllBytes(Path.Combine(music, "Intro.pss"), [3]);
        foreach (var file in DiscFile.ListIn(ProjectFolder, new DirectoryInfo(music)))
        {
            _project.AssetManager.AddAsset(file);
        }

        UnpackAndChangeInPlace();
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);

        Assert.True(await LegacyConversion.TurnOffAsync(Manager));

        var project = Opened;
        Assert.False(project.LegacyMode);
        Assert.Equal(2, project.AssetManager.GetAssets().OfType<DiscFile>().Count());
        Assert.Equal((byte)4, ((IAsset)project.AssetManager.GetAsset<GameObject>(_crab.URI)).GetData<GameObjectData>().ExitPointCount);
        Assert.Equal(RetailFiles(_unpacked), RetailFiles(_project.AssetsPath));
    }

    // Legacy mode deletes the game's chunks' instances (Q6: its edits go straight into the game's packages), which frees their IDs for what's
    // made after: switched off, the deleted one is the game's again and taken out of its chunk, the one made in its place the project's
    // addition keeping the ID, the chunk's override operations on the game's list, and the build gives the addition the place the deleted one
    // had. Put back, the taken out one would have its ID twice in the chunk's layout, of which a build makes one: it's refused, saying why
    [Fact]
    public async Task AnInstanceMadeWhereOneWasDeletedKeepsItsIdNextToTheTakeOut()
    {
        var crab0 = AddInstance("Crab 0", 0);
        var crab1 = AddInstance("Crab 1", 1);
        var crab2 = AddInstance("Crab 2", 2);
        _beach = new LevelChunk(_project.Project.Ps2Package.URI, "beach") { AdditionalPath = Beach, ChunkResources = [crab0.URI, crab1.URI, crab2.URI] };
        _beach.RegenerateUri();
        _project.AssetManager.AddAsset(_beach);
        Unpack();
        _project.BuildProjectTree();

        Assert.True(await AssetDeletion.DeleteAsync(crab1));
        Assert.Equal([crab0.URI, crab2.URI], _beach.ChunkResources);
        var hermit = (ObjectInstance)AssetFactory.CreateAsset(typeof(ObjectInstance), _beach.GetChunkFolder(), "Hermit", string.Empty,
            TwinIdGeneratorServiceProvider.GetGeneratorForChunk(typeof(ObjectInstance), _beach, Enums.Layouts.LAYER_1), asset =>
            {
                var instance = (ObjectInstance)asset;
                instance.Chunk = Beach;
                instance.AdditionalPath = Beach;
                instance.RegenerateLinks();
                asset.SetData(new ObjectInstanceData(asset));
                return AssetCreationStatus.Success;
            }, Enums.Layouts.LAYER_1)!;
        Assert.Equal((_project.Project.Ps2Package.URI, 1U), (hermit.Package, hermit.ID));
        hermit.Serialize(SerializationFlags.SaveData);
        _beach.ChunkResources.Add(hermit.URI);
        _beach.Serialize();
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);

        Assert.True(await LegacyConversion.TurnOffAsync(Manager));

        var project = Opened;
        Assert.Equal(RetailFiles(_unpacked), RetailFiles(_project.AssetsPath));
        var beach = project.AssetManager.GetAsset<LevelChunk>(_beach.URI);
        var addition = project.AssetManager.GetAsset<ObjectInstance>(new LabURI($"res://Test/PS2/{Beach}/ObjectInstance/Layout_0/Hermit"));
        Assert.Equal((project.BasePackage.URI, project.Ps2Package.URI, 1U), (addition.Package, addition.Extends, addition.ID));
        Assert.Equal([crab0.URI, crab2.URI, addition.URI], beach.ChunkResources);
        var resources = project.Overrides.ProjectOverrideOf(beach)!.Override.Delta.Lists[nameof(LevelChunk.ChunkResources)];
        Assert.Equal([crab1.URI.ToString()], resources.Remove);
        Assert.Equal([addition.URI.ToString()], resources.Add.Select(element => (string)element["_uri"]!));
        var takenOut = project.AssetManager.GetAsset<ObjectInstance>(crab1.URI);
        Assert.True(ChunkTakeOut.IsTakenOut(takenOut));
        Assert.Equal(1U, takenOut.ID);
        // A layout's elements are numbered in the order of their IDs
        Assert.Equal(1U, new LayoutIndexes(Beach, beach.ChunkResources.Select(project.AssetManager.GetAsset)).IndexOf(addition));
        Assert.Equal(3U, TwinIdGeneratorServiceProvider.GetGeneratorForChunk<ObjectInstance>(beach, Enums.Layouts.LAYER_1).GenerateTwinId());

        Assert.Contains("Hermit has its ID (1)", ChunkTakeOut.WhyNotPutBack(takenOut));
        Assert.False(await ChunkTakeOut.PutBackAsync(takenOut));
        Assert.Equal([crab0.URI, crab2.URI, addition.URI], beach.ChunkResources);
    }

    [Fact]
    public async Task WhatWasWrittenInPlaceCanGo()
    {
        UnpackAndChangeInPlace();
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Discard);

        Assert.True(await LegacyConversion.TurnOffAsync(Manager));

        var project = Opened;
        Assert.False(project.LegacyMode);
        Assert.Equal(RetailFiles(_unpacked), RetailFiles(_project.AssetsPath));
        Assert.Equal(["Test.json"], OwnFiles().Keys.ToList());
        Assert.Equal((byte)2, ((IAsset)project.AssetManager.GetAsset<GameObject>(_crab.URI)).GetData<GameObjectData>().ExitPointCount);
        Assert.Equal([_crab0.URI], project.AssetManager.GetAsset<LevelChunk>(_beach.URI).ChunkResources);
        Assert.Empty(LegacyWrites.Of(project));
        Assert.False(Directory.Exists(Fresh));
    }

    // Anything failing once the project's files are being changed puts them back as they were, the project in legacy mode as before
    [Fact]
    public async Task AFailureLeavesTheProjectsFilesAsTheyWere()
    {
        UnpackAndChangeInPlace();
        LegacyWrites.Flush();
        var retail = RetailFiles(_project.AssetsPath);
        var own = OwnFiles();
        var legacy = await File.ReadAllTextAsync(LegacyWrites.PathOf(_project.Project));
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);
        LegacyConversion.Step = step =>
        {
            if (step == "swapped")
            {
                throw new IOException("A file of the game's packages is open in another program");
            }
        };

        Assert.False(await LegacyConversion.TurnOffAsync(Manager));

        Assert.Equal(retail, RetailFiles(_project.AssetsPath));
        Assert.Equal(own, OwnFiles());
        Assert.Equal(legacy, await File.ReadAllTextAsync(LegacyWrites.PathOf(_project.Project)));
        Assert.True(ProjectFileSaysLegacy(ProjectFolder));
        Assert.True(Opened.LegacyMode);
        Assert.Equal(4, LegacyWrites.Of(Opened).Count);
        Assert.False(Directory.Exists(Fresh));
        Assert.DoesNotContain(Directory.GetDirectories(Path.Combine(ProjectFolder, "build")), folder => Path.GetFileName(folder).StartsWith("legacy-backup", StringComparison.Ordinal));
    }

    // A chunk made in the game's packages can't be the project's addition: nothing changes, the project says why
    [Fact]
    public async Task AChunkMadeInTheGamesPackagesKeepsLegacyModeOn()
    {
        UnpackAndChangeInPlace();
        var reef = new LevelChunk(_project.Project.Ps2Package.URI, "reef") { AdditionalPath = "levels/earth/hub/reef" };
        reef.RegenerateUri();
        _project.AssetManager.AddAsset(reef);
        reef.Serialize();
        LegacyWrites.Flush();
        var retail = RetailFiles(_project.AssetsPath);
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);

        Assert.False(await LegacyConversion.TurnOffAsync(Manager));

        Assert.Equal(retail, RetailFiles(_project.AssetsPath));
        Assert.True(Opened.LegacyMode);
        Assert.False(Directory.Exists(Fresh));
    }

    // A project unpacked by an earlier TT Lab has files a fresh unpack writes otherwise: what the project didn't change of them is the game's
    // as unpacked again, no override of the project's (going by the fresh unpack, every one was)
    [Fact]
    public async Task WhatAFreshUnpackWritesOtherwiseIsntWhatTheProjectChanged()
    {
        var hermit = AddHermit("behaviour COM_HERMIT {}");
        UnpackAndChangeInPlace(() => File.WriteAllText(InPlace(hermit), "behaviour COM_HERMIT\n{\n}"));
        var asked = new List<int>();
        Manager.AskLegacySwitchOff = written =>
        {
            asked.Add(written);
            return Task.FromResult(LegacySwitchOff.Convert);
        };

        Assert.True(await LegacyConversion.TurnOffAsync(Manager));

        Assert.Equal([4], asked);
        var project = Opened;
        Assert.Equal(RetailFiles(_unpacked), RetailFiles(_project.AssetsPath));
        var reopened = project.AssetManager.GetAsset<BehaviourGraph>(hermit.URI);
        Assert.False(project.Overrides.HasProjectOverride(reopened));
        Assert.Equal("behaviour COM_HERMIT {}", ((IAsset)reopened).GetData<BehaviourGraphData>().Graph);
        Assert.True(project.Overrides.HasProjectOverride(project.AssetManager.GetAsset(_graph.URI)));
    }

    // One of the game's assets unpacked for the project under a name a fresh unpack doesn't give (an earlier TT Lab's unpack) and changed in
    // legacy mode would be a second one of the game's next to the fresh one as the project's addition: nothing changes, the project says why
    [Fact]
    public async Task AGamesAssetAFreshUnpackDoesntGiveKeepsLegacyModeOn()
    {
        GameObject hermit = null!;
        UnpackAndChangeInPlace(() =>
        {
            hermit = _project.Add(new GameObject(), "Hermit", 0x12);
            hermit.SetData(new GameObjectData(hermit) { Name = "HERMIT" });
            _project.WriteRetail();
        });
        ((IAsset)hermit).GetData<GameObjectData>().ExitPointCount = 3;
        hermit.Save();
        LegacyWrites.Flush();
        var retail = RetailFiles(_project.AssetsPath);
        var own = OwnFiles();
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);

        var (switchedOff, lines) = await Logged(() => LegacyConversion.TurnOffAsync(Manager));

        Assert.False(switchedOff);
        Assert.Contains(lines, line => line.Contains("Hermit was unpacked for the project under a name a fresh unpack of the game doesn't give", StringComparison.Ordinal));
        Assert.Equal(retail, RetailFiles(_project.AssetsPath));
        Assert.Equal(own, OwnFiles());
        Assert.True(Opened.LegacyMode);
        Assert.False(Directory.Exists(Fresh));
    }

    // The game's asset the project overrides already, written in place by another program in legacy mode (Blender exporting the model over
    // the game's file): the project's override of it takes what was written as well, which went with the game's package unpacked again
    [Fact]
    public async Task WhatWasWrittenInPlaceOfAnAssetTheProjectOverridesIsKept()
    {
        var hermit = AddHermit("behaviour COM_HERMIT {}");
        UnpackAndChangeInPlace(() =>
        {
            hermit.Alias = "Hermit";
            SaveOutsideLegacyMode(hermit);
        });
        await File.WriteAllTextAsync(InPlace(hermit), "behaviour COM_HERMIT { state Hide {} }");
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);

        Assert.True(await LegacyConversion.TurnOffAsync(Manager));

        var project = Opened;
        Assert.Equal(RetailFiles(_unpacked), RetailFiles(_project.AssetsPath));
        var reopened = project.AssetManager.GetAsset<BehaviourGraph>(hermit.URI);
        Assert.Equal("Hermit", reopened.Alias);
        Assert.Equal("behaviour COM_HERMIT { state Hide {} }", ((IAsset)reopened).GetData<BehaviourGraphData>().Graph);
        Assert.NotNull(project.Overrides.ReplacementPath(reopened));
    }

    // An override of the project's that the fresh unpack makes needless (a newer TT Lab unpacks the asset the way the project changed it)
    // goes with its data file. What another program wrote in place under the override's own data file goes with the game's package, which
    // is told
    [Fact]
    public async Task AnOverrideTheFreshUnpackMakesNeedlessGoes()
    {
        const string hidden = "behaviour COM_HERMIT { state Hide {} }";
        var hermit = AddHermit(hidden);
        UnpackAndChangeInPlace(() =>
        {
            File.WriteAllText(InPlace(hermit), "behaviour COM_HERMIT {}");
            ((IAsset)hermit).GetData<BehaviourGraphData>().Graph = hidden;
            SaveOutsideLegacyMode(hermit);
        });
        var store = _project.Project.Overrides;
        var overridePath = store.ProjectOverrideOf(hermit)!.FilePath;
        var replacement = store.ReplacementPath(hermit)!;
        await File.WriteAllTextAsync(InPlace(hermit), "behaviour COM_HERMIT { state Run {} }");
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);

        var (switchedOff, lines) = await Logged(() => LegacyConversion.TurnOffAsync(Manager));

        Assert.True(switchedOff);
        Assert.Contains(lines, line => line.Contains("COM_HERMIT's data file was written in place in legacy mode", StringComparison.Ordinal));
        var project = Opened;
        Assert.Equal(RetailFiles(_unpacked), RetailFiles(_project.AssetsPath));
        var reopened = project.AssetManager.GetAsset<BehaviourGraph>(hermit.URI);
        Assert.False(project.Overrides.HasProjectOverride(reopened));
        Assert.False(File.Exists(overridePath));
        Assert.False(File.Exists(replacement));
        Assert.Equal(hidden, ((IAsset)reopened).GetData<BehaviourGraphData>().Graph);
    }

    // An editor whose unsaved changes are saved as the editors close still writes the game's files in place: switching legacy mode off
    // takes what it wrote too
    [Fact]
    public async Task WhatAnEditorSavesAsItClosesIsTheProjectsToo()
    {
        _crab = _project.Add(new GameObject(), "Crab", 0x10);
        _crab.SetData(new GameObjectData(_crab) { Name = "CRAB", ExitPointCount = 2 });
        Unpack();
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);
        var before = EditorHost.Current;
        EditorHost.Current = new SavingEditors(() =>
        {
            ((IAsset)_crab).GetData<GameObjectData>().ExitPointCount = 4;
            _crab.Save();
        });
        try
        {
            Assert.True(await LegacyConversion.TurnOffAsync(Manager));
        }
        finally
        {
            EditorHost.Current = before;
        }

        var project = Opened;
        Assert.False(project.LegacyMode);
        Assert.Equal(RetailFiles(_unpacked), RetailFiles(_project.AssetsPath));
        var crab = project.AssetManager.GetAsset<GameObject>(_crab.URI);
        Assert.True(project.Overrides.HasProjectOverride(crab));
        Assert.Equal((byte)4, ((IAsset)crab).GetData<GameObjectData>().ExitPointCount);
    }

    // Editors whose unsaved changes are saved as they close, the first time they're asked to
    private sealed class SavingEditors(Action save) : IEditorHost
    {
        private Action? _save = save;

        public Task<bool> CloseEditorsReferencing(IReadOnlySet<LabURI> assets)
        {
            _save?.Invoke();
            _save = null;
            return Task.FromResult(true);
        }

        public void ForgetDeletedAssets(IReadOnlySet<LabURI> assets)
        {
        }

        public void FollowMovedAssets(IReadOnlyDictionary<LabURI, LabURI> moved)
        {
        }

        public IReadOnlyList<string> UnsavedEditorsReferencing(IReadOnlySet<LabURI> assets) => [];

        public bool? TryEdit(LabURI asset, string nodePath, Func<object?, object?> change) => null;

        public bool TryAddDependency(LabURI package, LabURI dependency) => false;

        public bool IsShown(LabURI asset) => false;

        public Task ShowChangedAssets(IReadOnlyCollection<IAsset> assets) => Task.CompletedTask;

        public IReadOnlySet<string> LinksKeptByHistory(IReadOnlySet<string> links) => new HashSet<string>();
    }

    // The project's game packages unpacked from a made-up disc (the Xbox version's empty, without its disc), the project opened again in legacy
    // mode with its file naming the disc's folder (or a folder that's gone), and the rat it has changed in place
    private GameObject UnpackFromDiscAndChangeInPlace(FakeDisc disc, string discFolder)
    {
        _project.WriteRetail();
        Manager.UnpackRetail(new RetailUnpack
        {
            Destination = ProjectFolder, Versions = [GamePlatform.PS2, GamePlatform.Xbox], DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = disc.Folder }
        });
        _project.Project.DiscContentPathPS2 = discFolder;
        var rat = _project.Reopen().AssetManager.GetAllAssetsOf<GameObject>().Single();
        ((IAsset)rat).GetData<GameObjectData>().ExitPointCount = 5;
        rat.Save();
        LegacyWrites.Flush();
        return rat;
    }

    private static FakeDisc RatsDisc()
    {
        var rat = new Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.PS2AnyObject { Name = "RAT", FloatProperties = [1], IntProperties = [0, 255] };
        rat.SetID(0x54);
        return new FakeDisc(GamePlatform.PS2).AddChunk("Levels\\Earth\\Hub\\Beach.rm2", rat);
    }

    // The game's packages are unpacked again from the project's game files, the folder its file names, into the build folder without copying
    // the disc there
    [Fact]
    public async Task TheGamesPackagesAreUnpackedAgainFromTheProjectsGameFiles()
    {
        LegacyConversion.Unpack = _unpack;
        using var disc = RatsDisc();
        var rat = UnpackFromDiscAndChangeInPlace(disc, disc.Folder);
        var unpacked = RetailFiles(_project.AssetsPath);
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);
        Manager.AskForRetailDiscs = _ => throw new InvalidOperationException("The project's game files are there");
        var freshDisc = new List<string>();
        LegacyConversion.Step = step =>
        {
            if (step == "written")
            {
                freshDisc.AddRange(Directory.GetFileSystemEntries(Fresh, "*", SearchOption.AllDirectories)
                    .Where(entry => Path.GetRelativePath(Fresh, entry).StartsWith("disc", StringComparison.Ordinal) && File.Exists(entry)));
                Assert.True(Directory.Exists(Path.Combine(Fresh, "assets", RetailPackages.Ps2)));
            }
        };

        var (switchedOff, lines) = await Logged(() => LegacyConversion.TurnOffAsync(Manager));

        Assert.True(switchedOff, string.Join("\n", lines));
        Assert.Empty(freshDisc);
        var project = Opened;
        Assert.False(project.LegacyMode);
        Assert.NotEqual(unpacked[RetailPackages.Ps2], RetailFiles(_project.AssetsPath)[RetailPackages.Ps2]);
        Assert.True((await RetailManifest.VerifyAsync(project, RetailPackages.Ps2)).IsUnchanged);
        var reopened = project.AssetManager.GetAsset<GameObject>(rat.URI);
        Assert.Equal(["AssetData.ExitPointCount"], project.Overrides.ProjectOverrideOf(reopened)!.Override.Delta.Set.Keys);
        Assert.Equal((byte)5, ((IAsset)reopened).GetData<GameObjectData>().ExitPointCount);
        Assert.False(Directory.Exists(Fresh));
    }

    // Game files the project's file names that aren't there any more are asked for: given, they're unpacked; not given, legacy mode stays on and
    // nothing changes
    [Fact]
    public async Task GameFilesThatArentThereAreAskedFor()
    {
        LegacyConversion.Unpack = _unpack;
        using var disc = RatsDisc();
        var rat = UnpackFromDiscAndChangeInPlace(disc, Path.Combine(_project.Root, "gone"));
        var retail = RetailFiles(_project.AssetsPath);
        Manager.AskLegacySwitchOff = _ => Task.FromResult(LegacySwitchOff.Convert);
        var asked = new List<RetailDiscsRequest>();
        Manager.AskForRetailDiscs = request =>
        {
            asked.Add(request);
            return Task.FromResult<IReadOnlyDictionary<GamePlatform, string>?>(null);
        };

        Assert.False(await LegacyConversion.TurnOffAsync(Manager));

        var request = Assert.Single(asked);
        Assert.Empty(request.Found);
        Assert.Contains(request.Check.Versions, version => version is { Platform: GamePlatform.PS2, Missing: true, Required: true });
        Assert.True(Opened.LegacyMode);
        Assert.Equal(retail, RetailFiles(_project.AssetsPath));
        Assert.False(Directory.Exists(Fresh));

        Manager.AskForRetailDiscs = _ => Task.FromResult<IReadOnlyDictionary<GamePlatform, string>?>(new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = disc.Folder });
        Assert.True(await LegacyConversion.TurnOffAsync(Manager));
        Assert.False(Opened.LegacyMode);
        Assert.True(Opened.Overrides.HasProjectOverride(Opened.AssetManager.GetAsset(rat.URI)));
    }

    // Nothing written in place: legacy mode goes off without asking or unpacking anything
    [Fact]
    public async Task NothingWrittenSwitchesOffWithoutAsking()
    {
        _crab = _project.Add(new GameObject(), "Crab", 0x10);
        _crab.SetData(new GameObjectData(_crab) { Name = "CRAB" });
        _project.WriteRetail();
        RetailManifest.Write(_project.Project, RetailPackages.Names);
        Manager.AskLegacySwitchOff = _ => throw new InvalidOperationException("Nothing to ask about");

        Assert.True(await LegacyConversion.TurnOffAsync(Manager));

        Assert.False(Opened.LegacyMode);
        Assert.Empty(_unpackedVersions);
        Assert.True(await LegacyConversion.TurnOnAsync(Manager));
        Assert.True(Opened.LegacyMode);
        Assert.True(ProjectFileSaysLegacy(ProjectFolder));
    }

    [Fact]
    public async Task WhatKeepsTheProjectsChangesFromBeingAMod()
    {
        _crab = _project.Add(new GameObject(), "Crab", 0x10);
        _crab.SetData(new GameObjectData(_crab) { Name = "CRAB" });
        _project.WriteRetail();
        Assert.Contains("legacy mode", await RetailState.WhyNotExportableAsync(_project.Project));

        _project.Project.LegacyMode = false;
        Assert.Contains("no record of what unpacking wrote", await RetailState.WhyNotExportableAsync(_project.Project));
        RetailManifest.Write(_project.Project, RetailPackages.Names);
        Assert.Null(await RetailState.WhyNotExportableAsync(_project.Project));

        var data = _crab.FullDataPath;
        var unpacked = await File.ReadAllTextAsync(data);
        await File.WriteAllTextAsync(data, unpacked.Replace("\"CRAB\"", "\"HERMIT\""));
        var changed = await RetailState.WhyNotExportableAsync(_project.Project);
        Assert.Contains("1 file of the game's package Global PS2 isn't what unpacking the game wrote", changed);
        Assert.Contains("GameObject/Crab.data", changed);
        await File.WriteAllTextAsync(data, unpacked);

        LegacyWrites.Record(_project.Project, _crab.URI);
        Assert.Contains("written in place", await RetailState.WhyNotExportableAsync(_project.Project));
        LegacyWrites.Clear(_project.Project);

        var store = _project.Project.Overrides;
        var gone = new LabURI("res://Global PS2/GameObject/Gone");
        var orphan = OverrideStore.PathOf(store.Layers.Single(layer => layer.IsWritable), gone);
        Directory.CreateDirectory(Path.GetDirectoryName(orphan)!);
        new OverrideFile { Asset = gone, Type = TypeKeys.KeyOf(typeof(GameObject)), Delta = new OverrideDelta { Set = { ["Alias"] = "Gone" } } }.Write(orphan);
        store.Refresh([orphan]);
        Assert.Contains("1 override of the project names an asset it doesn't have (Gone.override)", await RetailState.WhyNotExportableAsync(_project.Project));
    }
}
