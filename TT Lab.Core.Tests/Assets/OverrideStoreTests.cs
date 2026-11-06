using System.Collections.Concurrent;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// The project's overrides of the game's assets as they're read: the assets the project has and the data they load are the game's files with
// the overrides' values in them, a replacement takes the place of the data file, and what reads the files without loading the data reads the
// overrides too. Nothing writes overrides yet, the tests write their files and open the project again
[Collection(ProjectCollection.Name)]
public sealed class OverrideStoreTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private string ProjectFile => Path.Combine(_project.Project.ProjectPath, "Test.tson");

    private static LabURI Resource(string name) => new($"res://PS2/{Beach}/ObjectInstance/Layout_0/{name}");

    private static JObject Link(LabURI uri) => new() { ["_uri"] = uri.ToString() };

    // The project written and read again the way opening it reads it, its overrides before its assets
    private TT_Lab.Project.Project Reopen()
    {
        TT_Lab.Project.Project.Deserialize(ProjectFile, _project.Manager);
        return (TT_Lab.Project.Project)_project.Manager.OpenedProject!;
    }

    private string OverridePath(LabURI asset) => OverrideStore.PathOf(_project.Project.Overrides.Layers.Single(layer => layer.IsWritable), asset);

    private static readonly LabURI BeachUri = new($"res://PS2/{Beach}/beach");

    // An override file where the project's override of the asset goes, or elsewhere
    private string WriteOverride(LabURI asset, Type type, OverrideDelta delta, OverrideReplacement? data = null, string? path = null)
    {
        path ??= OverridePath(asset);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        new OverrideFile { Asset = asset, Type = TypeKeys.KeyOf(type), Delta = delta, Data = data }.Write(path);
        return path;
    }

    private string WriteOverride(IAsset asset, OverrideDelta delta, OverrideReplacement? data = null)
    {
        if (asset is not SerializableAsset { IsEmbedded: true })
        {
            return WriteOverride(asset.URI, asset.GetType(), delta, data);
        }

        // A chunk's override file has what it changes of the chunk's assets
        var path = OverridePath(BeachUri);
        var file = File.Exists(path) ? OverrideFile.Read(path) : new OverrideFile { Asset = BeachUri, Type = TypeKeys.KeyOf(typeof(LevelChunk)) };
        file.Resources[asset.URI.ToString()] = new OverrideFile { Asset = asset.URI, Type = TypeKeys.KeyOf(asset.GetType()), Delta = delta };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        file.Write(path);
        return path;
    }

    private static OverrideDelta Values(params (string Path, JToken Value)[] values)
    {
        var delta = new OverrideDelta();
        foreach (var (path, value) in values)
        {
            delta.Set[path] = value;
        }

        return delta;
    }

    private GameObject AddCrab(byte exitPoints = 2, byte jointIds = 1)
    {
        var crab = _project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = exitPoints, JointIdCount = jointIds });
        return crab;
    }

    private LevelChunk AddBeach(params LabURI[] resources)
    {
        var chunk = new LevelChunk(_project.Project.Ps2Package.URI, "beach") { AdditionalPath = Beach, ChunkResources = [..resources] };
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        return chunk;
    }

    private static List<string> Logged(Action action)
    {
        var lines = new ConcurrentQueue<string>();
        void Listener(string line, Log.LogType type) => lines.Enqueue(line);
        Log.LineWritten += Listener;
        try
        {
            action();
        }
        finally
        {
            Log.LineWritten -= Listener;
        }

        return lines.ToList();
    }

    // A chunk's values, a dictionary's key it doesn't have any more, its resources taken out and added and its own value of a shared asset
    // changed with one of them gone: what opening the project reads is the asset with all of it
    [Fact]
    public void AnOverridesMetadataValuesAreTheAssets()
    {
        var bird = new LabURI("res://Global PS2/GameObject/Bird");
        var sky = new LabURI($"res://PS2/{Beach}/Skydome/Sky");
        var added = new LabURI($"res://Test/PS2/{Beach}/ObjectInstance/Layout_0/New ObjectInstance 1234");
        var chunk = AddBeach(Resource("Crate"), Resource("Rat"), Resource("Tiki"));
        chunk.Overrides = [new AssetOverride { Asset = bird, Values = { ["AssetData.Kept"] = 1, ["AssetData.Gone"] = 2 } }];
        chunk.Parameters["Kept"] = "kept";
        chunk.Parameters["Gone"] = "gone";
        _project.Project.Serialize();
        var retailFile = File.ReadAllText(Path.Combine(chunk.FullPath, "beach.json"));
        var delta = Values(("Alias", "The project's beach"), ("Skydome", Link(sky)));
        delta.Unset.Add("Parameters.Gone");
        var resources = new ListDelta();
        resources.Remove.Add(Resource("Rat").ToString());
        resources.Add.Add(Link(added));
        delta.Lists["ChunkResources"] = resources;
        var ownValues = new ListDelta();
        var birdValues = Values(("Values['AssetData.Kept']", 9));
        birdValues.Unset.Add("Values['AssetData.Gone']");
        ownValues.Change[bird.ToString()] = birdValues;
        delta.Lists["Overrides"] = ownValues;
        WriteOverride(chunk, delta);

        var opened = Reopen().AssetManager.GetAsset<LevelChunk>(chunk.URI);

        Assert.Equal("The project's beach", opened.Alias);
        Assert.Equal(sky, opened.Skydome);
        Assert.Equal(["Kept"], opened.Parameters.Keys);
        Assert.Equal([Resource("Crate"), Resource("Tiki"), added], opened.ChunkResources);
        var own = Assert.Single(opened.Overrides);
        Assert.Equal(bird, own.Asset);
        Assert.Equal(["AssetData.Kept"], own.Values.Keys);
        Assert.Equal(9, (int)own.Values["AssetData.Kept"]);
        // The game's file stays as it is
        Assert.Equal(retailFile, File.ReadAllText(Path.Combine(chunk.FullPath, "beach.json")));
    }

    // A trigger's header and instances, a camera's values and its trigger's header: the data's read with them, and what's done once it's
    // read sees them (the fields shown of the header, the camera's trigger made the camera's)
    [Fact]
    public void DataValuesAreReadIntoTheDataBeforeWhatsDoneOnceItsRead()
    {
        var trigger = _project.Add(new Trigger { Chunk = Beach, LayoutID = 0 }, "Box", 1, _project.Project.Ps2Package);
        trigger.SetData(new TriggerData(trigger));
        var camera = _project.Add(new Camera { Chunk = Beach, LayoutID = 1 }, "Camera", 2, _project.Project.Ps2Package);
        camera.SetData(new CameraData(camera) { BlendTime = 1 });
        AddBeach(trigger.URI, camera.URI);
        _project.Project.Serialize();
        var triggerValues = Values(("AssetData.Header", 0x950));
        var instances = new ListDelta();
        instances.Add.Add(Link(Resource("Rat")));
        triggerValues.Lists["AssetData.Instances"] = instances;
        WriteOverride(trigger, triggerValues);
        WriteOverride(camera, Values(("AssetData.BlendTime", 2.5), ("AssetData.Trigger.Header", 0x140051)));

        var assets = Reopen().AssetManager;

        var triggerData = ((IAsset)assets.GetAsset<Trigger>(trigger.URI)).GetData<TriggerData>();
        Assert.Equal(0x950U, triggerData.Header);
        Assert.Equal((byte)0x50, triggerData.Kind);
        Assert.True(triggerData.OnEnterEnabled);
        Assert.Equal([Resource("Rat")], triggerData.Instances);
        var openedCamera = assets.GetAsset<Camera>(camera.URI);
        var cameraData = ((IAsset)openedCamera).GetData<CameraData>();
        Assert.Equal(2.5f, cameraData.BlendTime);
        Assert.Equal((byte)0x51, cameraData.Trigger.Kind);
        Assert.Same(openedCamera, cameraData.Trigger.GetOwner());
    }

    // The references of the game's assets aren't in their overrides: what a layer links to is among them, so deleting it finds the asset
    [Fact]
    public void ReferencesHoldWhatOnlyAnOverrideLinksTo()
    {
        var trigger = _project.Add(new Trigger { Chunk = Beach, LayoutID = 0 }, "Box", 1, _project.Project.Ps2Package);
        trigger.SetData(new TriggerData(trigger));
        AddBeach(trigger.URI);
        _project.Project.Serialize();
        var values = new OverrideDelta();
        var instances = new ListDelta();
        instances.Add.Add(Link(Resource("Rat")));
        values.Lists["AssetData.Instances"] = instances;
        WriteOverride(trigger, values);

        var opened = Reopen().AssetManager.GetAsset<Trigger>(trigger.URI);

        Assert.Contains(Resource("Rat"), opened.References);
        Assert.True(opened.IsReferencingAny(new HashSet<LabURI> { Resource("Rat") }));
    }

    // A data file next to the override takes the place of the game's: the asset reads it, its metadata stays where it is
    [Fact]
    public void AReplacementTakesThePlaceOfTheDataFile()
    {
        var text = new TextFile(_project.Project.GlobalPackagePS2.URI, false, string.Empty, "Strings", "The game's") { GlobalPath = "Text" };
        text.RegenerateUri();
        _project.AssetManager.AddAsset(text);
        _project.Project.Serialize();
        var retailFolder = text.FullPath;
        var retailData = text.FullDataPath;
        var overridePath = OverridePath(text.URI);
        var replacement = Path.Combine(Path.GetDirectoryName(overridePath)!, "Strings.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(replacement)!);
        File.WriteAllText(replacement, "The project's");
        WriteOverride(text, new OverrideDelta(), new OverrideReplacement("Strings.txt", "0"));

        var project = Reopen();
        var opened = project.AssetManager.GetAsset<TextFile>(text.URI);

        Assert.Equal(Path.GetFullPath(replacement), Path.GetFullPath(opened.FullDataPath));
        Assert.Equal(Path.GetFullPath(replacement), project.Overrides.ReplacementPath(opened));
        Assert.Equal(Path.GetFullPath(retailFolder), Path.GetFullPath(opened.FullPath));
        Assert.Equal("The project's", ((IAsset)opened).GetData<TextFileData>().Text);
        Assert.Equal([overridePath, replacement], project.Overrides.FilesOf(opened));
        Assert.Equal("The game's", File.ReadAllText(retailData));
    }

    // The build makes a chunk's views of what it shares of the effective assets, with the chunk's own values over the project's
    [Fact]
    public void AChunksViewIsMadeOverTheEffectiveAsset()
    {
        var crab = AddCrab();
        var chunk = AddBeach();
        chunk.Overrides = [new AssetOverride { Asset = crab.URI, Values = { ["AssetData.JointIdCount"] = 5 } }];
        _project.Project.Serialize();
        WriteOverride(crab, Values(("AssetData.ExitPointCount", 7), ("AssetData.Name", "THE PROJECT'S CRAB")));

        var assets = Reopen().AssetManager;
        var opened = assets.GetAsset<GameObject>(crab.URI);
        var view = new ChunkOverrides(assets.GetAsset<LevelChunk>(chunk.URI).Overrides).GetView(opened)!;

        var data = view.GetData<GameObjectData>();
        Assert.Equal((byte)7, data.ExitPointCount);
        Assert.Equal((byte)5, data.JointIdCount);
        Assert.Equal("THE PROJECT'S CRAB", data.Name);
        Assert.Equal((byte)1, ((IAsset)opened).GetData<GameObjectData>().JointIdCount);
    }

    // An override changed without the project being opened again is a change of the asset it overrides
    [Fact]
    public void TheBuildCacheSeesAChangedOverride()
    {
        const string key = "chunk:res://PS2/levels/earth/hub/beach";
        var crab = AddCrab();
        _project.Project.Serialize();
        var overridePath = WriteOverride(crab, Values(("AssetData.ExitPointCount", 7)));
        var project = Reopen();
        var output = Path.Combine(project.ProjectPath, "build", "archives", "beach.rm2");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, "built chunk");
        var cache = BuildCache.Load(project.ProjectPath, project.AssetManager);
        cache.Record(key, [project.AssetManager.GetAsset(crab.URI)], [output]);
        cache.Save();
        Assert.True(BuildCache.Load(project.ProjectPath, project.AssetManager).IsUpToDate(key, [output]));

        WriteOverride(crab, Values(("AssetData.ExitPointCount", 17)));
        Assert.Equal(overridePath, project.Overrides.FilesOf(project.AssetManager.GetAsset(crab.URI)).Single());

        Assert.False(BuildCache.Load(project.ProjectPath, project.AssetManager).IsUpToDate(key, [output]));
    }

    // An asset whose ID is its data's hash gets its effective data's: the game's file hashes the game's values. Read from its files whatever is
    // loaded: the loaded data, unsaved edits included, was hashed while it was loaded
    [Fact]
    public void TheDataHashOfDataWithValuesIsntTheGameFiles()
    {
        var crab = AddCrab();
        _project.Project.Serialize();
        // Data that isn't loaded hashes its file
        var fileHash = ((IAsset)Reopen().AssetManager.GetAsset(crab.URI)).GetDataHash();
        WriteOverride(crab, Values(("AssetData.ExitPointCount", 7)));
        var opened = Reopen().AssetManager.GetAsset<GameObject>(crab.URI);

        var hash = ((IAsset)opened).GetDataHash();

        // Nothing is loaded for the hash
        Assert.False(opened.IsLoaded);
        Assert.NotEqual(fileHash, hash);
        var data = ((IAsset)opened).GetData<GameObjectData>();
        Assert.Equal((byte)7, data.ExitPointCount);
        Assert.Equal(SerializableAsset.HashOf(data.GetStringified() + opened.HashSalt), hash);
        // Loaded with an edit of its own
        var edited = Reopen().AssetManager.GetAsset<GameObject>(crab.URI);
        ((IAsset)edited).GetData<GameObjectData>().ExitPointCount = 9;
        Assert.Equal(hash, ((IAsset)edited).GetDataHash());

        // Other values give another, every time
        WriteOverride(crab, Values(("AssetData.ExitPointCount", 17)));
        var other = ((IAsset)Reopen().AssetManager.GetAsset(crab.URI)).GetDataHash();
        Assert.NotEqual(hash, other);
        Assert.NotEqual(fileHash, other);
        Assert.Equal(other, ((IAsset)Reopen().AssetManager.GetAsset(crab.URI)).GetDataHash());
    }

    // A project shared without the game's packages needs the version of an asset its package only overrides
    [Fact]
    public void TheGamesPackagesAreNeededForTheAssetsTheProjectOverrides()
    {
        _project.Project.Serialize();
        var crab = new LabURI("res://PS2/levels/earth/hub/beach/GameObject/Crab");
        WriteOverride(crab, typeof(GameObject), Values(("AssetData.ExitPointCount", 7)));
        foreach (var package in RetailPackages.Names)
        {
            Directory.Delete(Path.Combine(_project.AssetsPath, package), true);
        }

        var check = RetailAssets.Of(ProjectFile, "Test");

        Assert.Null(check.Problem);
        Assert.True(check.Versions.Single(version => version.Platform == GamePlatform.PS2) is { Missing: true, Required: true });
        Assert.True(check.Versions.Single(version => version.Platform == GamePlatform.Xbox) is { Missing: true, Required: false });
    }

    // What's applied from another place than its own, of an asset the project doesn't have, twice for an asset or of the project's own asset
    // is told when the project opens; an override of something the project doesn't have or of the project's own asset is applied to nothing
    [Fact]
    public void OrphanedAndMisplacedOverridesAreTold()
    {
        var crab = AddCrab();
        var trigger = _project.Add(new Trigger { Chunk = Beach, LayoutID = 0 }, "Box", 1, _project.Project.Ps2Package);
        trigger.SetData(new TriggerData(trigger));
        var own = _project.Add(new GameObject(), "Own", 0x11, _project.Project.BasePackage);
        own.SetData(new GameObjectData(own) { Name = "OWN" });
        AddBeach(trigger.URI);
        _project.Project.Serialize();
        var layerRoot = _project.Project.Overrides.Layers.Single().Root;
        var misplaced = WriteOverride(crab.URI, typeof(GameObject), Values(("Alias", "Moved crab")), path: Path.Combine(layerRoot, "Elsewhere", "Crab.override"));
        var nobody = new LabURI("res://PS2/levels/earth/hub/beach/GameObject/Nobody");
        var orphan = WriteOverride(nobody, typeof(GameObject), Values(("Alias", "Nobody")));
        var unlayered = WriteOverride(own.URI, typeof(GameObject), Values(("Alias", "Not the game's")));
        var expected = WriteOverride(trigger.URI, typeof(Trigger), Values(("Alias", "The project's box")));
        var duplicate = WriteOverride(trigger.URI, typeof(Trigger), Values(("Alias", "Another box")), path: Path.Combine(layerRoot, "Copy of Box.override"));

        TT_Lab.Project.Project? project = null;
        var lines = Logged(() => project = Reopen());

        var assets = project!.AssetManager;
        Assert.Equal("Moved crab", assets.GetAsset(crab.URI).Alias);
        Assert.Equal("The project's box", assets.GetAsset(trigger.URI).Alias);
        Assert.Equal("Own", assets.GetAsset(own.URI).Alias);
        Assert.False(assets.DoesAssetExist(nobody));
        Assert.Contains(lines, line => line.Contains(misplaced) && line.Contains(OverridePath(crab.URI)) && line.Contains("applied from where it is"));
        Assert.Contains(lines, line => line.Contains(orphan) && line.Contains("which the project doesn't have"));
        Assert.Contains(lines, line => line.Contains(unlayered) && line.Contains("isn't an asset of the game's packages"));
        Assert.Contains(lines, line => line.Contains(duplicate) && line.Contains("another override") && line.Contains(expected));
        Assert.Equal(new HashSet<string> { orphan, unlayered }, project.Overrides.Orphans.ToHashSet());
    }

    // The type an override names is the asset's: one of another type is an orphan
    [Fact]
    public void AnOverrideOfAnotherTypeIsntApplied()
    {
        var crab = AddCrab();
        _project.Project.Serialize();
        var path = WriteOverride(crab.URI, typeof(Trigger), Values(("Alias", "A trigger crab")));

        TT_Lab.Project.Project? project = null;
        var lines = Logged(() => project = Reopen());

        var opened = project!.AssetManager.GetAsset(crab.URI);
        Assert.Equal("Crab", opened.Alias);
        Assert.Contains(lines, line => line.Contains(path) && line.Contains("it's kept and not applied"));
        Assert.Equal([path], project.Overrides.Orphans);
        // It's no override of the asset
        Assert.False(project.Overrides.HasProjectOverride(opened));
        Assert.Empty(project.Overrides.FilesOf(opened));
        Assert.Empty(project.Overrides.DeltasOf(crab.URI));
    }

    // An override is applied to the project's asset of its URI and type whenever the project has it: an asset file that appears while the
    // project is open (the project tree's sync reads it) takes its override's values, like opening the project again would give them
    [Fact]
    public void AnAssetFileThatAppearsTakesItsOverridesValues()
    {
        var crab = AddCrab(exitPoints: 2);
        _project.Project.Serialize();
        var json = Path.Combine(crab.FullPath, "Crab.json");
        var away = Path.Combine(_project.Root, "Crab.json");
        File.Move(json, away);
        var path = WriteOverride(crab, Values(("Alias", "The project's crab"), ("AssetData.ExitPointCount", 7)));
        var project = Reopen();
        _project.Manager.BuildProjectTree();
        _project.Manager.StopTreeWatcher();
        Assert.False(project.AssetManager.DoesAssetExist(crab.URI));
        Assert.Equal([path], project.Overrides.Orphans);

        File.Move(away, json);
        _project.Manager.SyncProjectTree();

        var opened = project.AssetManager.GetAsset<GameObject>(crab.URI);
        Assert.Equal("The project's crab", opened.Alias);
        Assert.Equal((byte)7, ((IAsset)opened).GetData<GameObjectData>().ExitPointCount);
        Assert.Empty(project.Overrides.Orphans);
        Assert.True(project.Overrides.HasProjectOverride(opened));
    }

    // The orphans are the files applied to nothing as the project's assets and the override files are now
    [Fact]
    public void OrphansFollowTheFilesReadAgain()
    {
        var crab = AddCrab();
        _project.Project.Serialize();
        var nobody = WriteOverride(new LabURI($"res://PS2/{Beach}/GameObject/Nobody"), typeof(GameObject), Values(("Alias", "Nobody")));
        var store = Reopen().Overrides;
        Assert.Equal([nobody], store.Orphans);

        File.Delete(nobody);
        store.Refresh([nobody]);
        Assert.Empty(store.Orphans);

        var ghost = WriteOverride(new LabURI($"res://PS2/{Beach}/GameObject/Ghost"), typeof(GameObject), Values(("Alias", "Ghost")));
        var trigger = WriteOverride(crab.URI, typeof(Trigger), Values(("Alias", "A trigger crab")), path: Path.Combine(Path.GetDirectoryName(OverridePath(crab.URI))!, "Trigger crab.override"));
        var lines = Logged(() => store.Refresh([ghost, trigger]));

        Assert.Equal(new HashSet<string> { ghost, trigger }, store.Orphans.ToHashSet());
        Assert.Contains(lines, line => line.Contains(ghost) && line.Contains("which the project doesn't have"));
        Assert.Contains(lines, line => line.Contains(trigger) && line.Contains("it's kept and not applied"));
    }

    // An override file is anyone's text: what makes the asset an asset of its package (its URI, references) isn't a value an override
    // changes, and a link to no asset isn't applied either; both are told, the rest of the file applies
    [Fact]
    public void WhatNoOverrideChangesIsLeftOutAndTold()
    {
        var sky = new LabURI($"res://PS2/{Beach}/Skydome/Sky");
        var bird = new LabURI("res://Global PS2/GameObject/Bird");
        var chunk = AddBeach(Resource("Crate"));
        chunk.Skydome = sky;
        chunk.Overrides = [new AssetOverride { Asset = bird, Values = { ["AssetData.Kept"] = 1 } }];
        _project.Project.Serialize();
        var references = chunk.References.ToList();
        var delta = Values(("URI", Link(new LabURI($"res://PS2/{Beach}/Elsewhere"))), ("Alias", "The project's beach"), ("Skydome", new JObject { ["_uri"] = "x" }));
        delta.Unset.Add("References");
        var resources = new ListDelta();
        resources.Add.Add(new JObject { ["_uri"] = 5 });
        resources.Add.Add(Link(Resource("Rat")));
        delta.Lists["ChunkResources"] = resources;
        var ownValues = new ListDelta();
        ownValues.Change[bird.ToString()] = Values(("Values['AssetData.Model']", new JObject { ["_uri"] = "Model" }));
        delta.Lists["Overrides"] = ownValues;
        var path = WriteOverride(chunk, delta);

        TT_Lab.Project.Project? project = null;
        var lines = Logged(() => project = Reopen());

        var opened = project!.AssetManager.GetAsset<LevelChunk>(chunk.URI);
        Assert.Equal("The project's beach", opened.Alias);
        Assert.Equal(sky, opened.Skydome);
        Assert.Equal([Resource("Crate"), Resource("Rat")], opened.ChunkResources);
        Assert.Equal(references.Append(Resource("Rat")), opened.References);
        Assert.Equal(["AssetData.Kept"], Assert.Single(opened.Overrides).Values.Keys);
        var told = Assert.Single(lines, line => line.Contains(path) && line.Contains("left out"));
        Assert.Contains("URI", told);
        Assert.Contains("References", told);
        Assert.Contains("Skydome", told);
        Assert.Contains("an element added to ChunkResources", told);
        Assert.Contains($"of {bird} in Overrides", told);
        // Nothing else was told: what's left out doesn't come back as something the layer can't do
        Assert.DoesNotContain(lines, line => line.Contains("The override of"));
        Assert.Contains("Skydome", project.Overrides.DeltasOf(chunk.URI).Single().Override.Delta.Set.Keys);
        Assert.DoesNotContain("Skydome", project.Overrides.DeltasOf(chunk.URI).Single().Metadata.Set.Keys);
    }

    // A value the asset or its data can't take fails reading it naming the override's file, not the game's file, which reads; a game's file
    // that doesn't read on its own is the one named
    [Fact]
    public void AValueTheAssetCantTakeNamesItsOverride()
    {
        var crab = AddCrab();
        _project.Project.Serialize();
        var path = WriteOverride(crab, Values(("LayoutID", "x")));

        var exception = Assert.ThrowsAny<Exception>(Reopen);

        var reason = Assert.IsType<OverrideValuesException>(exception is AggregateException aggregate ? aggregate.Flatten().InnerExceptions[0] : exception);
        Assert.Equal(path, reason.OverrideFile);
        Assert.Contains(path, reason.Message);
        Assert.Contains("LayoutID", reason.Message);
        Assert.DoesNotContain("Crab.json", reason.Message);
        Assert.DoesNotContain(", line ", reason.Message);

        WriteOverride(crab, Values(("AssetData.ExitPointCount", "seven")));
        var opened = Reopen().AssetManager.GetAsset<GameObject>(crab.URI);
        var dataReason = Assert.Throws<OverrideValuesException>(() => ((IAsset)opened).GetData<GameObjectData>());
        Assert.Contains(path, dataReason.Message);
        Assert.Contains("ExitPointCount", dataReason.Message);
        Assert.DoesNotContain(", line ", dataReason.Message);

        var retail = JObject.Parse(File.ReadAllText(crab.FullDataPath));
        retail["JointIdCount"] = "nine";
        File.WriteAllText(crab.FullDataPath, retail.ToString(Formatting.Indented));
        WriteOverride(crab, Values(("AssetData.ExitPointCount", 7)));
        opened = Reopen().AssetManager.GetAsset<GameObject>(crab.URI);
        var fileReason = Assert.Throws<JsonSerializationException>(() => ((IAsset)opened).GetData<GameObjectData>());
        Assert.Contains("Crab.data", fileReason.Message);
        Assert.DoesNotContain(path, fileReason.Message);
    }

    // Reading an asset's file again replaces what it keeps, what an edit put into a dictionary or list goes, and the overrides' values come
    // back like opening the project reads them
    [Fact]
    public void ReadingTheSavedAssetReplacesEveryValue()
    {
        var crab = AddCrab();
        crab.Parameters["Kept"] = "saved";
        var own = _project.Add(new GameObject(), "Own", 0x11, _project.Project.BasePackage);
        own.SetData(new GameObjectData(own) { Name = "OWN" });
        _project.Project.Serialize();
        WriteOverride(crab, Values(("Alias", "The project's crab")));
        var assets = Reopen().AssetManager;
        var opened = assets.GetAsset<GameObject>(crab.URI);
        var savedReferences = opened.References.ToList();

        foreach (var asset in new[] { opened, assets.GetAsset<GameObject>(own.URI) })
        {
            asset.Alias = "Edited";
            asset.Parameters["Added"] = 1;
            asset.Parameters.Remove("Kept");
            asset.References.Add(Resource("Rat"));
            asset.ReadSaved();
        }

        Assert.Equal("The project's crab", opened.Alias);
        Assert.Equal(["Kept"], opened.Parameters.Keys);
        Assert.Equal("saved", opened.Parameters["Kept"]);
        Assert.Equal(savedReferences, opened.References);
        var ownOpened = assets.GetAsset<GameObject>(own.URI);
        Assert.Equal("Own", ownOpened.Alias);
        Assert.Empty(ownOpened.Parameters);
        Assert.DoesNotContain(Resource("Rat"), ownOpened.References);
    }

    // A camera's file keeps its subtypes' types as text the camera reads back as types
    [Fact]
    public void ReadingASavedCameraGivesItsSubtypesTypes()
    {
        var camera = _project.Add(new Camera { Chunk = Beach, LayoutID = 1 }, "Camera", 2, _project.Project.Ps2Package);
        camera.SetData(new CameraData(camera) { CameraPositioning = new Twinsanity.TwinsanityInterchange.Common.CameraSubtypes.CameraPoint() });
        AddBeach(camera.URI);
        _project.Project.Serialize();
        WriteOverride(camera, Values(("Alias", "The project's camera")));
        var opened = Reopen().AssetManager.GetAsset<Camera>(camera.URI);
        opened.Parameters["CameraPositioningType"] = null;

        opened.ReadSaved();

        Assert.Equal("The project's camera", opened.Alias);
        Assert.Equal(typeof(Twinsanity.TwinsanityInterchange.Common.CameraSubtypes.CameraPoint), opened.Parameters["CameraPositioningType"]);
    }

    // The names of a chunk's particle systems nobody has loaded are read from its file, with the project's override's names
    [Fact]
    public void ParticleSystemNamesAreTheOverridesOnes()
    {
        var particles = _project.Add(new Particles { Chunk = Beach }, "Beach Particles", package: _project.Project.Ps2Package);
        var data = new ParticleData(particles);
        data.ParticleSystems.AddRange([new ParticleSystem { Name = "SMOKE" }, new ParticleSystem { Name = "DUST" }]);
        particles.SetData(data);
        AddBeach(particles.URI);
        _project.Project.Serialize();
        WriteOverride(particles, Values(("AssetData.ParticleSystems[1].Name", "SAND")));
        ParticleSystemNames.Clear();

        var opened = Reopen().AssetManager.GetAsset<Particles>(particles.URI);

        Assert.False(opened.IsLoaded);
        Assert.Same(opened, ParticleSystemNames.FindOther("SAND", opened, new ParticleSystem()));
        Assert.Null(ParticleSystemNames.FindOther("DUST", opened, new ParticleSystem()));
        Assert.Equal(["SMOKE", "SAND"], _project.Manager.OpenedProject!.Overrides.EffectiveDataDocument(opened)![nameof(ParticleData.ParticleSystems)]!.Select(system => (string)system["Name"]!));
    }

    // What the project's override is worked out against is the game's asset as its files have it, made again once they change
    [Fact]
    public void TheBaselineIsTheGamesAsset()
    {
        var crab = AddCrab(exitPoints: 2);
        _project.Project.Serialize();
        WriteOverride(crab, Values(("Alias", "The project's crab"), ("AssetData.ExitPointCount", 7)));
        var project = Reopen();
        var opened = project.AssetManager.GetAsset<GameObject>(crab.URI);

        var baseline = project.Overrides.Baseline(opened, true);

        Assert.Equal("Crab", (string)baseline["Alias"]!);
        Assert.Equal(2, (int)baseline[AssetOverrides.DataProperty]!["ExitPointCount"]!);
        Assert.Null(project.Overrides.Baseline(opened, false)[AssetOverrides.DataProperty]);
        Assert.True(JToken.DeepEquals(baseline, project.Overrides.Baseline(opened, true)));
        // The effective document is the baseline with the project's values
        Assert.Equal((byte)7, ((IAsset)opened).GetData<GameObjectData>().ExitPointCount);

        var retail = JObject.Parse(File.ReadAllText(crab.FullDataPath));
        retail["ExitPointCount"] = 23;
        File.WriteAllText(crab.FullDataPath, retail.ToString(Formatting.Indented));
        Assert.Equal(23, (int)project.Overrides.Baseline(opened, true)[AssetOverrides.DataProperty]!["ExitPointCount"]!);
    }

    // An override file written, changed or deleted while the project is open is read again when asked to
    [Fact]
    public void OverrideFilesAreReadAgain()
    {
        var crab = AddCrab();
        var trigger = _project.Add(new Trigger { Chunk = Beach, LayoutID = 0 }, "Box", 1, _project.Project.Ps2Package);
        trigger.SetData(new TriggerData(trigger));
        AddBeach(trigger.URI);
        _project.Project.Serialize();
        var crabPath = WriteOverride(crab, Values(("Alias", "First")));
        var store = Reopen().Overrides;
        Assert.True(store.HasProjectOverride(crab));
        Assert.False(store.HasProjectOverride(trigger));

        WriteOverride(crab, Values(("Alias", "Second")));
        var triggerPath = WriteOverride(trigger, Values(("Alias", "Box")));
        Assert.Equal(new HashSet<LabURI> { crab.URI, trigger.URI }, store.Refresh([crabPath, triggerPath]).ToHashSet());
        Assert.Equal("Second", (string?)store.DeltasOf(crab.URI).Single().Override.Delta.Set["Alias"]);
        Assert.True(store.HasProjectOverride(trigger));

        File.Delete(crabPath);
        Assert.Equal([crab.URI], store.Refresh([crabPath]));
        Assert.Empty(store.DeltasOf(crab.URI));
        Assert.False(store.HasProjectOverride(crab));
    }

    // Without override files the assets are read as their files have them, nothing else is looked at
    [Fact]
    public void AProjectWithoutOverridesReadsItsFilesAsTheyAre()
    {
        var crab = AddCrab();
        _project.Project.Serialize();

        var project = Reopen();
        var opened = project.AssetManager.GetAsset<GameObject>(crab.URI);

        Assert.True(project.Overrides.IsEmpty);
        Assert.Empty(project.Overrides.Orphans);
        Assert.Null(project.Overrides.ReplacementPath(opened));
        Assert.Empty(project.Overrides.FilesOf(opened));
        Assert.Equal(Path.GetFullPath(Path.Combine(crab.FullPath, crab.Data)), Path.GetFullPath(opened.FullDataPath));
        Assert.Equal((byte)2, ((IAsset)opened).GetData<GameObjectData>().ExitPointCount);
    }

    // An override file that isn't one fails the opening and names itself, like an asset's file that doesn't read
    [Fact]
    public void AnUnreadableOverrideFileIsNamed()
    {
        var crab = AddCrab();
        _project.Project.Serialize();
        var path = OverridePath(crab.URI);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not an override");

        var exception = Assert.ThrowsAny<Exception>(Reopen);

        var reason = Assert.IsType<ProjectException>(exception is AggregateException aggregate ? aggregate.Flatten().InnerExceptions[0] : exception);
        Assert.Contains(path, reason.Message);
    }
}
