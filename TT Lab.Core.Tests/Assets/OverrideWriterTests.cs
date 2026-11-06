using Newtonsoft.Json.Linq;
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
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// The game's packages read-only: what's saved of their assets goes into the project's overrides of them (the values that differ from the
// game's, data that isn't JSON as a file of its own when its bytes differ), never into the game's files, and reverting an override puts
// the game's asset back. In legacy mode the game's files are written in place and recorded, but for assets the project overrides
[Collection(ProjectCollection.Name)]
public sealed class OverrideWriterTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private TestProject? _project;

    public void Dispose() => _project?.Dispose();

    private TestProject Open(bool legacy = false)
    {
        _project?.Dispose();
        _project = new TestProject(legacy);
        return _project;
    }

    private TestProject Project => _project!;

    private OverrideStore Store => Project.Project.Overrides;

    private string OverridePath(LabURI asset) => OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), asset);

    private string ProjectLayer => Path.Combine(Project.AssetsPath, "Test");

    private GameObject AddCrab()
    {
        var crab = Project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2, JointIdCount = 1 });
        return crab;
    }

    private BehaviourGraph AddGraph(string script)
    {
        var graph = Project.Add(new BehaviourGraph(), "COM_CRAB", 0x11);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script });
        return graph;
    }

    private Position AddPosition(string name, UInt32 id, Vector3 coords)
    {
        var position = Project.Add(new Position { Chunk = Beach, LayoutID = 0 }, name, id, Project.Project.Ps2Package);
        position.SetData(new PositionData(position) { Coords = coords });
        return position;
    }

    private LevelChunk AddBeach(params IAsset[] resources)
    {
        var chunk = new LevelChunk(Project.Project.Ps2Package.URI, "beach") { AdditionalPath = Beach, ChunkResources = [..resources.Select(resource => resource.URI)] };
        chunk.RegenerateUri();
        Project.AssetManager.AddAsset(chunk);
        return chunk;
    }

    // Every file of the game's packages by its path, with its SHA-256
    private Dictionary<string, string> RetailFiles()
    {
        return RetailPackages.Names.Select(name => Path.Combine(Project.AssetsPath, name)).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            .ToDictionary(Path.GetFullPath, FileListing.Sha256OfFile);
    }

    // What the project's own package has besides its file
    private List<string> ProjectLayerFiles()
    {
        return Directory.GetFiles(ProjectLayer, "*", SearchOption.AllDirectories).Where(file => Path.GetFileName(file) != "Test.json")
            .Select(file => Path.GetRelativePath(ProjectLayer, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
    }

    private List<IReadOnlyCollection<IAsset>> TellsOfLayers()
    {
        var told = new List<IReadOnlyCollection<IAsset>>();
        Store.LayerChanged += told.Add;
        return told;
    }

    // Only the project's override of the asset is written, with the values that changed, and the game's files stay as they were
    [Fact]
    public void SavingAGamesAssetWritesOnlyItsOverride()
    {
        Open();
        var crab = AddCrab();
        var graph = AddGraph("behaviour COM_CRAB {}");
        Project.WriteRetail();
        var retail = RetailFiles();
        var told = TellsOfLayers();

        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;
        crab.Alias = "Big crab";
        crab.Save();
        // Loaded and saved without a change, it has nothing to override
        ((IAsset)graph).GetData<BehaviourGraphData>();
        graph.Save();

        Assert.Equal(retail, RetailFiles());
        Assert.Equal(["Global PS2/GameObject/Crab.override"], ProjectLayerFiles());
        var written = OverrideFile.Read(OverridePath(crab.URI));
        Assert.Equal(crab.URI, written.Asset);
        Assert.Equal(TypeKeys.KeyOf(typeof(GameObject)), written.Type);
        Assert.Equal(["Alias", "AssetData.ExitPointCount"], written.Delta.Set.Keys);
        Assert.Equal("Big crab", (string)written.Delta.Set["Alias"]!);
        Assert.Equal(5, (int)written.Delta.Set["AssetData.ExitPointCount"]);
        Assert.Empty(written.Delta.Unset);
        Assert.Empty(written.Delta.Lists);
        Assert.Null(written.Data);
        Assert.True(Store.HasProjectOverride(crab));
        Assert.Same(crab, Assert.Single(Assert.Single(told)));
        Assert.False(File.Exists(LegacyWrites.PathOf(Project.Project)));

        var opened = Project.Reopen().AssetManager.GetAsset<GameObject>(crab.URI);
        Assert.Equal("Big crab", opened.Alias);
        Assert.Equal((byte)5, ((IAsset)opened).GetData<GameObjectData>().ExitPointCount);
    }

    // Saving what the override has already writes nothing, neither the override nor its data file is opened for writing again
    [Fact]
    public void SavingAgainWithoutChangesWritesNothing()
    {
        Open();
        var crab = AddCrab();
        var graph = AddGraph("behaviour COM_CRAB {}");
        Project.WriteRetail();
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;
        crab.Save();
        ((IAsset)graph).GetData<BehaviourGraphData>().Graph = "behaviour COM_CRAB { state Walk {} }";
        graph.Save();
        var files = new[] { OverridePath(crab.URI), OverridePath(graph.URI), graph.FullDataPath };
        var then = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var file in files)
        {
            File.SetLastWriteTimeUtc(file, then);
        }

        var texts = files.Select(File.ReadAllText).ToList();
        var told = TellsOfLayers();

        crab.Save();
        crab.Serialize(SerializationFlags.FixReferences);
        graph.Save();

        Assert.All(files, file => Assert.Equal(then, File.GetLastWriteTimeUtc(file)));
        Assert.Equal(texts, files.Select(File.ReadAllText));
        Assert.Empty(told);
    }

    // An asset the game's package has no files of has nothing to override: it's refused, named, and nothing is written
    [Fact]
    public void AGamesAssetWithoutFilesIsRefused()
    {
        Open();
        Project.WriteRetail();
        var crab = AddCrab();

        var refused = Assert.Throws<ReadOnlyPackageException>(() => crab.Save());

        Assert.Contains("Crab", refused.Message);
        Assert.Equal(Project.Project.GlobalPackagePS2.URI, refused.Package);
        Assert.False(Directory.Exists(Path.Combine(ProjectLayer, "Global PS2")));
        Assert.False(File.Exists(Path.Combine(crab.FullPath, "Crab.json")));
    }

    // Values put back to the game's leave the override with nothing, it goes with the folders it was in
    [Fact]
    public void RevertingEveryValueDeletesTheOverride()
    {
        Open();
        var crab = AddCrab();
        Project.WriteRetail();
        var data = ((IAsset)crab).GetData<GameObjectData>();
        data.ExitPointCount = 5;
        crab.Alias = "Big crab";
        crab.Save();
        Assert.True(File.Exists(OverridePath(crab.URI)));

        data.ExitPointCount = 2;
        crab.Alias = "Crab";
        crab.Save();

        Assert.False(File.Exists(OverridePath(crab.URI)));
        Assert.False(Directory.Exists(Path.Combine(ProjectLayer, "Global PS2")));
        Assert.True(Directory.Exists(ProjectLayer));
        Assert.False(Store.HasProjectOverride(crab));
    }

    // Data that isn't JSON is a file next to the override when its bytes aren't the game's file's: the asset reads it in place of its
    // own. Saved with the game's bytes again, the file stays (Blender edits it) but says it's the game's
    [Fact]
    public void DataThatIsntJsonIsAFileOfItsOwnOnceItsBytesDiffer()
    {
        Open();
        var graph = AddGraph("behaviour COM_CRAB {}");
        Project.WriteRetail();
        var retail = RetailFiles();
        var retailData = graph.FullDataPath;
        var retailHash = FileListing.Sha256OfFile(retailData);

        ((IAsset)graph).GetData<BehaviourGraphData>().Graph = "behaviour COM_CRAB { state Walk {} }";
        graph.Save();

        Assert.Equal(retail, RetailFiles());
        Assert.Equal(["Global PS2/BehaviourGraph/COM_CRAB.lab", "Global PS2/BehaviourGraph/COM_CRAB.override"], ProjectLayerFiles());
        var written = OverrideFile.Read(OverridePath(graph.URI));
        Assert.True(written.Delta.IsEmpty);
        Assert.Equal(new OverrideReplacement("COM_CRAB.lab", retailHash), written.Data);
        var replacement = Path.Combine(ProjectLayer, "Global PS2", "BehaviourGraph", "COM_CRAB.lab");
        Assert.Equal("behaviour COM_CRAB { state Walk {} }", File.ReadAllText(replacement));
        Assert.Equal(Path.GetFullPath(replacement), Path.GetFullPath(graph.FullDataPath));

        var opened = Project.Reopen().AssetManager.GetAsset<BehaviourGraph>(graph.URI);
        // Saved without its data, the override keeps its data file
        opened.Alias = "Crab's behaviour";
        opened.Save();
        Assert.Equal(["Alias"], OverrideFile.Read(OverridePath(graph.URI)).Delta.Set.Keys);
        Assert.Equal(new OverrideReplacement("COM_CRAB.lab", retailHash), OverrideFile.Read(OverridePath(graph.URI)).Data);
        var data = ((IAsset)opened).GetData<BehaviourGraphData>();
        Assert.Equal("behaviour COM_CRAB { state Walk {} }", data.Graph);

        data.Graph = "behaviour COM_CRAB {}";
        opened.Save();
        Assert.Equal(retail, RetailFiles());
        Assert.Equal(new OverrideReplacement("COM_CRAB.lab", retailHash), OverrideFile.Read(OverridePath(graph.URI)).Data);
        Assert.Equal(retailHash, FileListing.Sha256OfFile(replacement));
    }

    // What edits the game's asset's file itself (Blender) edits a copy of it in the project's override: the game's bytes, nothing of the
    // project's own, made once and the asset's data file from then on. Data kept as JSON is overridden by its values, and legacy mode
    // writes the game's file in place
    [Fact]
    public void WhatEditsTheGamesFileEditsACopyInTheOverride()
    {
        Open();
        var graph = AddGraph("behaviour COM_CRAB {}");
        var crab = AddCrab();
        var hermit = Project.Add(new BehaviourGraph(), "COM_HERMIT", 0x13);
        hermit.SetData(new BehaviourGraphData(hermit) { Graph = "behaviour COM_HERMIT {}" });
        Project.WriteRetail();
        var retail = RetailFiles();
        var retailHash = FileListing.Sha256OfFile(graph.FullDataPath);
        // Its values first: the copy keeps them
        graph.Alias = "Crab's behaviour";
        graph.Save();
        var changed = new List<IAsset>();
        Store.LayerChanged += changed.AddRange;

        Assert.True(OverrideWriter.EnsureReplacement(graph));

        var replacement = Path.Combine(ProjectLayer, "Global PS2", "BehaviourGraph", "COM_CRAB.lab");
        Assert.Equal(Path.GetFullPath(replacement), Path.GetFullPath(graph.FullDataPath));
        Assert.Equal(retailHash, FileListing.Sha256OfFile(replacement));
        Assert.True(AssetFileStamps.IsAsRecorded(replacement));
        var written = OverrideFile.Read(OverridePath(graph.URI));
        Assert.Equal(new OverrideReplacement("COM_CRAB.lab", retailHash), written.Data);
        Assert.Equal(["Alias"], written.Delta.Set.Keys);
        Assert.Equal(retail, RetailFiles());
        Assert.Equal([graph], changed);
        Assert.Equal(OverrideKinds.Values, OverrideMarks.Of(graph));
        graph.UnloadData();
        Assert.Equal("behaviour COM_CRAB {}", ((IAsset)graph).GetData<BehaviourGraphData>().Graph);

        Assert.False(OverrideWriter.EnsureReplacement(graph));
        Assert.False(OverrideWriter.EnsureReplacement(crab));
        Project.Project.LegacyMode = true;
        Assert.False(OverrideWriter.EnsureReplacement(hermit));
        Assert.False(File.Exists(OverridePath(hermit.URI)));
        Assert.Equal([graph], changed);
    }

    // Data kept as JSON has all of its values against the game's once they're saved: a data file of the override, which would be read in
    // their place, goes
    [Fact]
    public void ADataFileOfDataKeptAsJsonGoesOnceItsValuesAreSaved()
    {
        Open();
        var crab = AddCrab();
        Project.WriteRetail();
        var path = OverridePath(crab.URI);
        var replacement = Path.Combine(Path.GetDirectoryName(path)!, "Crab.data");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(replacement, File.ReadAllText(crab.FullDataPath).Replace("\"CRAB\"", "\"HERMIT\""));
        new OverrideFile { Asset = crab.URI, Type = TypeKeys.KeyOf(typeof(GameObject)), Data = new OverrideReplacement("Crab.data", "0") }.Write(path);
        var project = Project.Reopen();
        var opened = project.AssetManager.GetAsset<GameObject>(crab.URI);
        var data = ((IAsset)opened).GetData<GameObjectData>();
        Assert.Equal("HERMIT", data.Name);

        data.ExitPointCount = 5;
        opened.Save();

        var written = OverrideFile.Read(path);
        Assert.Null(written.Data);
        Assert.Equal(["AssetData.ExitPointCount", "AssetData.Name"], written.Delta.Set.Keys);
        Assert.False(File.Exists(replacement));
        var reopened = Project.Reopen().AssetManager.GetAssetData<GameObjectData>(crab.URI);
        Assert.Equal("HERMIT", reopened.Name);
        Assert.Equal((byte)5, reopened.ExitPointCount);
    }

    // A game's chunk's resources taken out and added: the override has which ones, not the whole list
    [Fact]
    public void AChunksResourcesTakenOutAndAddedAreWhatItsOverrideHas()
    {
        Open();
        var first = AddPosition("Position 0", 0, new Vector3(1, 0, 0));
        var second = AddPosition("Position 1", 1, new Vector3(2, 0, 0));
        var third = AddPosition("Position 2", 2, new Vector3(3, 0, 0));
        var chunk = AddBeach(first, second);
        Project.WriteRetail();

        chunk.ChunkResources.Remove(first.URI);
        chunk.ChunkResources.Add(third.URI);
        chunk.Serialize();

        var written = OverrideFile.Read(OverridePath(chunk.URI));
        Assert.Empty(written.Delta.Set);
        var resources = Assert.Single(written.Delta.Lists);
        Assert.Equal("ChunkResources", resources.Key);
        Assert.Equal([first.URI.ToString()], resources.Value.Remove);
        Assert.Equal(third.URI.ToString(), (string)Assert.Single(resources.Value.Add)["_uri"]!);
        Assert.Empty(resources.Value.Change);

        Assert.Equal([second.URI, third.URI], Project.Reopen().AssetManager.GetAsset<LevelChunk>(chunk.URI).ChunkResources);
    }

    // A chunk's own value changed is a change of its entry, one of the game's put back a tombstone of the entry's value
    [Fact]
    public void AChunksOwnValueChangedAndAGamesOnePutBackAreAChangeOfItsEntry()
    {
        Open();
        var crab = AddCrab();
        var chunk = AddBeach();
        chunk.Overrides = [new AssetOverride { Asset = crab.URI, Values = { ["AssetData.ExitPointCount"] = 3, ["AssetData.JointIdCount"] = 2 } }];
        Project.WriteRetail();

        var own = chunk.GetOverride(crab.URI)!;
        own.Values["AssetData.ExitPointCount"] = 4;
        own.Values.Remove("AssetData.JointIdCount");
        chunk.Serialize();

        var written = OverrideFile.Read(OverridePath(chunk.URI));
        var overrides = Assert.Single(written.Delta.Lists);
        Assert.Equal("Overrides", overrides.Key);
        Assert.Empty(overrides.Value.Remove);
        Assert.Empty(overrides.Value.Add);
        var change = Assert.Single(overrides.Value.Change);
        Assert.Equal(crab.URI.ToString(), change.Key);
        Assert.Equal(4, (int)change.Value.Set["Values['AssetData.ExitPointCount']"]);
        Assert.Single(change.Value.Set);
        Assert.Equal(["Values['AssetData.JointIdCount']"], change.Value.Unset);

        var opened = Project.Reopen().AssetManager.GetAsset<LevelChunk>(chunk.URI).GetOverride(crab.URI)!;
        Assert.Equal(["AssetData.ExitPointCount"], opened.Values.Keys);
        Assert.Equal(4, (int)opened.Values["AssetData.ExitPointCount"]);
    }

    // A game's package keeps whether it's enabled in its override
    [Fact]
    public void AGamesPackageKeepsWhetherItsEnabledInItsOverride()
    {
        Open();
        Project.WriteRetail();
        var retail = RetailFiles();

        Project.Project.Ps2Package.Enabled = false;
        Project.Project.Ps2Package.Serialize();

        Assert.Equal(retail, RetailFiles());
        Assert.Equal(["PS2/PS2.override"], ProjectLayerFiles());
        Assert.False((bool)OverrideFile.Read(OverridePath(Project.Project.Ps2Package.URI)).Delta.Set["Enabled"]!);
        Assert.False(Project.Reopen().Ps2Package.Enabled);
    }

    // Built from the files, a chunk with the project's overrides is the chunk a legacy project writes with the same edits in place: an
    // instance's value, a resource taken out and a chunk's own value of an object it shares. The default chunk is built without a scenery
    [Fact]
    public void AChunkBuiltWithOverridesIsTheChunkOfTheSameEditsInPlace()
    {
        var withOverrides = BuildEditedDefaultChunk(false);
        var inPlace = BuildEditedDefaultChunk(true);

        Assert.Equal(inPlace, withOverrides);
        // The position's new place is built and the one taken out isn't
        Assert.True(Has(withOverrides, 7, 8, 9));
        Assert.False(Has(withOverrides, 4, 5, 6));
    }

    private static bool Has(byte[] file, params float[] values)
    {
        var bytes = values.SelectMany(BitConverter.GetBytes).ToArray();
        return Enumerable.Range(0, file.Length - bytes.Length + 1).Any(i => file.AsSpan(i, bytes.Length).SequenceEqual(bytes));
    }

    private byte[] BuildEditedDefaultChunk(bool legacy)
    {
        const string path = "startup/default";
        Open(legacy);
        var chunk = Project.Add(new LevelChunk { AdditionalPath = path }, "default");
        var particles = Project.Add(new Particles { Chunk = path }, "Global Particles", Constants.LEVEL_PARTICLES_ITEM);
        particles.SetData(new ParticleData(particles));
        var crate = Project.Add(new GameObject(), "Crate", 0x10);
        crate.SetData(new GameObjectData(crate) { Name = "CRATE", Type = ITwinObject.ObjectType.Crate });
        var instance = Project.Add(new ObjectInstance { Chunk = path, LayoutID = 0 }, "Instance 0", 0);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = crate.URI });
        var kept = Project.Add(new Position { Chunk = path, LayoutID = 0 }, "Position 0", 0);
        kept.SetData(new PositionData(kept) { Coords = new Vector3(1, 2, 3) });
        var taken = Project.Add(new Position { Chunk = path, LayoutID = 0 }, "Position 1", 1);
        taken.SetData(new PositionData(taken) { Coords = new Vector3(4, 5, 6) });
        chunk.ChunkResources = [particles.URI, instance.URI, kept.URI, taken.URI];
        Project.WriteRetail();

        ((IAsset)kept).GetData<PositionData>().Coords = new Vector3(7, 8, 9);
        kept.Save();
        chunk.ChunkResources.Remove(taken.URI);
        chunk.Overrides.Add(new AssetOverride { Asset = crate.URI, Values = { ["AssetData.ExitPointCount"] = 4 } });
        chunk.Serialize();
        Assert.Equal(legacy, !Directory.Exists(Path.Combine(ProjectLayer, "Global PS2")));

        var project = Project.Reopen();
        var outputs = new[] { Path.Combine(Project.Root, "out", "Default.rm2") };
        var cache = BuildCache.Load(project.ProjectPath, project.AssetManager);
        project.WriteChunk(new PS2ItemFactory(), cache, project.AssetManager.GetAsset<LevelChunk>(chunk.URI), outputs, true);
        return File.ReadAllBytes(outputs[0]);
    }

    // Legacy mode writes the game's files in place and records the assets it changed, nothing it saved as it was
    [Fact]
    public void LegacyModeWritesTheGamesFilesInPlaceAndRecordsThem()
    {
        Open(true);
        var crab = AddCrab();
        var graph = AddGraph("behaviour COM_CRAB {}");
        Project.WriteRetail();
        var retail = RetailFiles();

        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;
        crab.Save();
        ((IAsset)graph).GetData<BehaviourGraphData>();
        graph.Save();

        Assert.Empty(ProjectLayerFiles());
        var crabData = Path.GetFullPath(crab.FullDataPath);
        var graphData = Path.GetFullPath(graph.FullDataPath);
        Assert.NotEqual(retail[crabData], RetailFiles()[crabData]);
        Assert.Equal(retail[graphData], RetailFiles()[graphData]);
        Assert.Equal([crab.URI], LegacyWrites.Of(Project.Project));
        LegacyWrites.Flush();
        var file = JObject.Parse(File.ReadAllText(LegacyWrites.PathOf(Project.Project)));
        Assert.Equal([crab.URI.ToString()], file["Written"]!.Select(uri => (string)uri!));

        var opened = Project.Reopen();
        Assert.True(opened.LegacyMode);
        Assert.Equal([crab.URI], LegacyWrites.Of(opened));
        Assert.Equal((byte)5, opened.AssetManager.GetAssetData<GameObjectData>(crab.URI).ExitPointCount);
    }

    // An asset the project overrides keeps saving into its override in legacy mode
    [Fact]
    public void LegacyModeSavesIntoAnOverrideTheProjectHas()
    {
        Open();
        var crab = AddCrab();
        Project.WriteRetail();
        var retail = RetailFiles();
        var data = ((IAsset)crab).GetData<GameObjectData>();
        data.ExitPointCount = 5;
        crab.Save();

        Project.Project.LegacyMode = true;
        data.JointIdCount = 3;
        crab.Save();

        Assert.Equal(retail, RetailFiles());
        Assert.Equal(["AssetData.ExitPointCount", "AssetData.JointIdCount"], OverrideFile.Read(OverridePath(crab.URI)).Delta.Set.Keys);
        Assert.Empty(LegacyWrites.Of(Project.Project));
    }

    // Reverting takes the override away and reads the game's asset again: its metadata in place, its data from its file once it's read
    [Fact]
    public async Task RevertingPutsTheGamesAssetBack()
    {
        Open();
        var crab = AddCrab();
        var graph = AddGraph("behaviour COM_CRAB {}");
        Project.WriteRetail();
        var retail = RetailFiles();
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;
        crab.Alias = "Big crab";
        crab.Parameters["Added"] = "by the project";
        crab.Save();
        ((IAsset)graph).GetData<BehaviourGraphData>().Graph = "behaviour COM_CRAB { state Walk {} }";
        graph.Save();
        var told = TellsOfLayers();

        Assert.True(await Store.RevertAsync(crab));
        Assert.True(await Store.RevertAsync(graph));

        Assert.Empty(ProjectLayerFiles());
        Assert.Equal(retail, RetailFiles());
        Assert.Equal("Crab", crab.Alias);
        Assert.False(crab.Parameters.ContainsKey("Added"));
        Assert.False(crab.IsLoaded);
        Assert.Equal((byte)2, ((IAsset)crab).GetData<GameObjectData>().ExitPointCount);
        Assert.Equal("behaviour COM_CRAB {}", ((IAsset)graph).GetData<BehaviourGraphData>().Graph);
        Assert.Equal(Path.GetFullPath(Path.Combine(graph.FullPath, graph.Data)), Path.GetFullPath(graph.FullDataPath));
        Assert.Equal(2, told.Count);
        Assert.Same(crab, Assert.Single(told[0]));
        Assert.Same(graph, Assert.Single(told[1]));
        Assert.False(await Store.RevertAsync(crab));
    }

    // The editors showing the asset close before anything is reverted, asking about their unsaved changes: the metadata read again under
    // an editor keeping them lost what they changed of it, and its lists were others than the editor's. Cancelled, nothing changes
    [Fact]
    public async Task RevertingClosesTheEditorsShowingTheAssetFirst()
    {
        Open();
        var crab = AddCrab();
        Project.WriteRetail();
        var data = ((IAsset)crab).GetData<GameObjectData>();
        data.ExitPointCount = 5;
        crab.Alias = "Big crab";
        crab.Save();
        var told = TellsOfLayers();
        var before = EditorHost.Current;
        try
        {
            var kept = new FakeEditors(crab.URI, closes: false);
            EditorHost.Current = kept;

            Assert.False(await Store.RevertAsync(crab));

            Assert.Equal([crab.URI], Assert.Single(kept.Closed));
            Assert.True(File.Exists(OverridePath(crab.URI)));
            Assert.Equal("Big crab", crab.Alias);
            Assert.Same(data, crab.AssetData);
            Assert.Empty(told);
            Assert.Empty(kept.Changed);

            var closed = new FakeEditors(crab.URI, closes: true);
            var whileClosing = new List<(bool OverrideThere, string Alias, bool Loaded)>();
            closed.WhileClosing = () => whileClosing.Add((File.Exists(OverridePath(crab.URI)), crab.Alias, crab.IsLoaded));
            EditorHost.Current = closed;

            Assert.True(await Store.RevertAsync(crab));

            Assert.Equal([(true, "Big crab", true)], whileClosing);
            Assert.False(File.Exists(OverridePath(crab.URI)));
            Assert.Equal("Crab", crab.Alias);
            Assert.False(crab.IsLoaded);
            Assert.Same(crab, Assert.Single(Assert.Single(told)));
            // What drew it without showing it (a scene drawing a texture) draws it again
            Assert.Same(crab, Assert.Single(Assert.Single(closed.Changed)));
            Assert.Equal((byte)2, ((IAsset)crab).GetData<GameObjectData>().ExitPointCount);
        }
        finally
        {
            EditorHost.Current = before;
        }
    }

    // An editor that opened on the asset while the others closed keeps its data, the editors showing the asset again let go of it
    [Fact]
    public async Task AnEditorOpenedMeanwhileKeepsTheDataUntilTheEditorsShowTheAssetAgain()
    {
        Open();
        var crab = AddCrab();
        Project.WriteRetail();
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;
        crab.Save();
        var data = ((IAsset)crab).GetData<GameObjectData>();
        var before = EditorHost.Current;
        try
        {
            var editors = new FakeEditors(crab.URI, closes: true, showsAfterClosing: true);
            EditorHost.Current = editors;

            Assert.True(await Store.RevertAsync(crab));

            Assert.Same(data, crab.AssetData);
            Assert.Same(crab, Assert.Single(Assert.Single(editors.Changed)));
            Assert.False(File.Exists(OverridePath(crab.URI)));
        }
        finally
        {
            EditorHost.Current = before;
        }
    }

    // The open editors as the core asks them: showing the asset until they're closed, which they answer as told
    private sealed class FakeEditors(LabURI shown, bool closes, bool showsAfterClosing = false) : IEditorHost
    {
        private bool _shows = true;

        public List<IReadOnlySet<LabURI>> Closed { get; } = [];

        public List<IReadOnlyCollection<IAsset>> Changed { get; } = [];

        public Action? WhileClosing { get; set; }

        public Task<bool> CloseEditorsReferencing(IReadOnlySet<LabURI> assets)
        {
            Closed.Add(assets);
            WhileClosing?.Invoke();
            _shows = !closes || showsAfterClosing;
            return Task.FromResult(closes);
        }

        public bool IsShown(LabURI asset) => _shows && asset == shown;

        public Task ShowChangedAssets(IReadOnlyCollection<IAsset> assets)
        {
            Changed.Add(assets);
            return Task.CompletedTask;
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

        public IReadOnlySet<string> LinksKeptByHistory(IReadOnlySet<string> links) => new HashSet<string>();
    }

    // The game's assets can't be deleted while their packages are read-only, in legacy mode they can and get recorded
    [Fact]
    public async Task DeletingAGamesAssetIsRefused()
    {
        Open();
        var crab = AddCrab();
        var own = Project.Add(new GameObject(), "Mine", 0x20, Project.Project.BasePackage);
        own.SetData(new GameObjectData(own) { Name = "MINE" });
        Project.WriteRetail();
        var retail = RetailFiles();

        Assert.False(await AssetDeletion.DeleteAsync(crab));
        Assert.Contains("retail assets can't be deleted", Assert.Throws<ReadOnlyPackageException>(() => crab.Delete()).Message);
        Assert.False(crab.MarkedForDeletion);
        Assert.True(Project.AssetManager.DoesAssetExist(crab.URI));
        Assert.False(await AssetDeletion.DeleteAsync(Project.Project.Ps2Package));
        Assert.Equal(retail, RetailFiles());
        Assert.True(await AssetDeletion.DeleteAsync(own));

        Project.Project.LegacyMode = true;
        Assert.True(await AssetDeletion.DeleteAsync(crab));
        Assert.False(File.Exists(Path.Combine(crab.FullPath, "Crab.json")));
        Assert.Equal([crab.URI], LegacyWrites.Of(Project.Project));
    }

    // Deleting a game's asset in legacy mode deletes the project's override of it and its data file too, which is told: they stayed and
    // overrode nothing once the project was opened again
    [Fact]
    public async Task DeletingInLegacyModeDeletesTheProjectsOverrideOfTheAsset()
    {
        Open();
        var crab = AddCrab();
        var graph = AddGraph("behaviour COM_CRAB {}");
        Project.WriteRetail();
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;
        crab.Save();
        ((IAsset)graph).GetData<BehaviourGraphData>().Graph = "behaviour COM_CRAB { state Walk {} }";
        graph.Save();
        Assert.Equal(["Global PS2/BehaviourGraph/COM_CRAB.lab", "Global PS2/BehaviourGraph/COM_CRAB.override", "Global PS2/GameObject/Crab.override"],
            ProjectLayerFiles());
        var gameFiles = new[] { Path.Combine(crab.FullPath, "Crab.json"), Path.Combine(Project.Project.ProjectPath, crab.RetailDataLoadPath),
            Path.Combine(graph.FullPath, "COM_CRAB.json"), Path.Combine(Project.Project.ProjectPath, graph.RetailDataLoadPath) };
        Assert.All(gameFiles, file => Assert.True(File.Exists(file)));
        Project.Project.LegacyMode = true;
        var told = TellsOfLayers();

        Assert.True(await AssetDeletion.DeleteAsync(crab));
        Assert.True(await AssetDeletion.DeleteAsync(graph));

        Assert.Empty(ProjectLayerFiles());
        Assert.All(gameFiles, file => Assert.False(File.Exists(file)));
        Assert.Equal([crab, graph], told.Select(assets => Assert.Single(assets)));
        Assert.Equal([graph.URI, crab.URI], LegacyWrites.Of(Project.Project));
        var opened = Project.Reopen();
        Assert.Empty(opened.Overrides.Orphans);
        Assert.False(opened.AssetManager.DoesAssetExist(crab.URI));
        Assert.False(opened.AssetManager.DoesAssetExist(graph.URI));
    }

    // Legacy mode records a game's chunk and package written in place like any of the game's assets, a chunk saved as it was not
    [Fact]
    public void LegacyModeRecordsAGamesChunkAndPackageWrittenInPlace()
    {
        Open(true);
        var first = AddPosition("Position 0", 0, new Vector3(1, 0, 0));
        var second = AddPosition("Position 1", 1, new Vector3(2, 0, 0));
        var chunk = AddBeach(first);
        Project.WriteRetail();
        var retail = RetailFiles();

        chunk.Serialize();
        Assert.Empty(LegacyWrites.Of(Project.Project));

        chunk.ChunkResources.Add(second.URI);
        chunk.Serialize();
        Project.Project.Ps2Package.Enabled = false;
        Project.Project.Ps2Package.Serialize();

        Assert.Empty(ProjectLayerFiles());
        var chunkFile = Path.GetFullPath(Path.Combine(chunk.FullPath, "beach.json"));
        var packageFile = Path.GetFullPath(Path.Combine(Project.AssetsPath, Project.Project.Ps2Package.SavePath, "PS2.json"));
        Assert.NotEqual(retail[chunkFile], RetailFiles()[chunkFile]);
        Assert.NotEqual(retail[packageFile], RetailFiles()[packageFile]);
        Assert.Equal([Project.Project.Ps2Package.URI, chunk.URI], LegacyWrites.Of(Project.Project));
        LegacyWrites.Flush();
        var file = JObject.Parse(File.ReadAllText(LegacyWrites.PathOf(Project.Project)));
        Assert.Equal([Project.Project.Ps2Package.URI.ToString(), chunk.URI.ToString()], file["Written"]!.Select(uri => (string)uri!));
    }

    // A new resource of a game's chunk (its package's, which the game's files don't have) is refused before anything is written: the
    // chunk's override listed it, and the project opened again had a chunk listing an asset it didn't have
    [Fact]
    public void ANewResourceOfAGamesChunkIsRefusedBeforeTheChunkIsWritten()
    {
        Open();
        var first = AddPosition("Position 0", 0, new Vector3(1, 0, 0));
        var chunk = AddBeach(first);
        Project.WriteRetail();
        Project.BuildProjectTree();
        var retail = RetailFiles();
        var added = AddPosition("Position 1", 1, new Vector3(2, 0, 0));
        added.IsUnsaved = true;
        chunk.ChunkResources.Add(added.URI);

        var refused = Assert.Throws<ReadOnlyPackageException>(() => chunk.Save());

        Assert.Contains("Position 1", refused.Message);
        Assert.Equal(Project.Project.Ps2Package.URI, refused.Package);
        Assert.Empty(ProjectLayerFiles());
        Assert.Equal(retail, RetailFiles());
        Assert.False(Store.HasProjectOverride(chunk));
        Assert.Equal([first.URI], Project.Reopen().AssetManager.GetAsset<LevelChunk>(chunk.URI).ChunkResources);
    }

    // Saving a game's chunk leaves its game's resources to the documents that changed them: their overrides aren't worked out for nothing
    [Fact]
    public void SavingAGamesChunkLeavesItsResourcesToTheirDocuments()
    {
        Open();
        var position = AddPosition("Position 0", 0, new Vector3(1, 2, 3));
        var chunk = AddBeach(position);
        Project.WriteRetail();
        Project.BuildProjectTree();

        ((IAsset)position).GetData<PositionData>().Coords = new Vector3(7, 8, 9);
        chunk.Save();
        Assert.Empty(ProjectLayerFiles());

        position.Save();
        Assert.Equal(["PS2/levels/earth/hub/beach/beach.override"], ProjectLayerFiles());
        Assert.Equal([position.URI.ToString()], OverrideFile.Read(Path.Combine(ProjectLayer, "PS2", "levels", "earth", "hub", "beach", "beach.override")).Resources.Keys);
    }

    // A new project keeps what it changes of the game's assets in its overrides, and a project's file without the setting is of a project
    // that wrote the game's packages in place
    [Fact]
    public void LegacyModeIsKeptInTheProjectsFile()
    {
        Open();
        Project.WriteRetail();
        Assert.False(new TT_Lab.Project.Project("New", Project.Root, null, null).LegacyMode);
        Assert.False(Project.Reopen().LegacyMode);

        var file = JObject.Parse(File.ReadAllText(Project.ProjectFile));
        Assert.False((bool)file["LegacyMode"]!);
        file.Remove("LegacyMode");
        File.WriteAllText(Project.ProjectFile, file.ToString());
        TT_Lab.Project.Project.Deserialize(Project.ProjectFile, Project.Manager);
        Assert.True(Project.Manager.OpenedProject!.LegacyMode);
    }

    // Metadata read again in place (an editor's changes discarded, an override reverted) is what the link index reads of the asset
    [Fact]
    public async Task MetadataReadAgainInPlaceTellsTheLinkIndex()
    {
        Open();
        var first = AddPosition("Position 0", 0, new Vector3(1, 0, 0));
        var second = AddPosition("Position 1", 1, new Vector3(2, 0, 0));
        var chunk = AddBeach(first);
        Project.WriteRetail();
        chunk.ChunkResources.Add(second.URI);
        var index = LinkIndex.Start(Project.Manager, Project.Project, new LinkIndexOptions
        {
            Debounce = TimeSpan.FromMilliseconds(20),
            MostDelay = TimeSpan.FromMilliseconds(200),
            PersistDelay = TimeSpan.FromMilliseconds(200),
        });
        try
        {
            await index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal([chunk.URI.ToString()], (await index.HoldersOf([second.URI]).WaitAsync(TimeSpan.FromSeconds(30))).Select(link => link.Holder));

            chunk.ReadSaved();

            for (var waited = 0; waited < 15000 && (await index.HoldersOf([second.URI])).Count > 0; waited += 50)
            {
                await Task.Delay(50);
            }

            Assert.Empty(await index.HoldersOf([second.URI]));
        }
        finally
        {
            index.Stop();
        }
    }
}
