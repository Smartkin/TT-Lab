using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Chunks;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Build;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// A chunk of a read-only package has one override file a layer: what the layer changes of the assets the chunk's file keeps are entries of it
// and what it adds to the chunk elements of it. The engine stays per asset, an entry of it is what a file of its own was
[Collection(ProjectCollection.Name)]
public sealed class ChunkOverrideTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";
    private const string ModId = "smartkin.beach";

    private readonly TestProject _project = new(legacy: false);
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = AssetRelocation.Ask;
    private string _said = string.Empty;

    public ChunkOverrideTests()
    {
        AssetRelocation.Ask = (title, message, answers) =>
        {
            _said += $"{title}: {message}\n";
            return Task.FromResult<int?>(answers.Count == 0 ? null : 0);
        };
    }

    public void Dispose()
    {
        AssetRelocation.Ask = _ask;
        AssetRelocation.BeforeRewrite = null;
        LinkIndex.Current?.Stop();
        _project.Dispose();
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private OverrideStore Store => Project.Overrides;

    private string ProjectLayer => Path.Combine(_project.AssetsPath, "Test");

    private List<string> OverrideFiles() => Directory.Exists(ProjectLayer) ? Directory.GetFiles(ProjectLayer, $"*{OverrideFile.Extension}", SearchOption.AllDirectories).ToList() : [];

    private string OverridePath(IAsset asset) => OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), asset);

    private Position AddPosition(string name, UInt32 id, Single x)
    {
        var position = _project.Add(new Position { Chunk = Beach, AdditionalPath = Beach, LayoutID = 0 }, name, id, Project.Ps2Package);
        position.SetData(new PositionData(position) { Coords = new Vector3(x, 0, 0) });
        return position;
    }

    private LevelChunk AddBeach(params IAsset[] resources)
    {
        return _project.Add(new LevelChunk { AdditionalPath = Beach, ChunkResources = [..resources.Select(resource => resource.URI)] }, "beach", 0, Project.Ps2Package);
    }

    // The game's chunk of two positions, written the way unpacking writes it
    private (LevelChunk Chunk, Position First, Position Second) GameChunk()
    {
        var first = AddPosition("Position 0", 0, 1);
        var second = AddPosition("Position 1", 1, 2);
        var chunk = AddBeach(first, second);
        _project.WriteRetail();
        _project.Manager.BuildProjectTree(follows: false);
        return (chunk, first, second);
    }

    private static void MoveTo(IAsset position, Single x)
    {
        position.GetData<PositionData>().Coords = new Vector3(x, 0, 0);
        position.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
    }

    private Single XOf(LabURI position) => ((IAsset)Project.AssetManager.GetAsset(position)).GetData<PositionData>().Coords.X;

    private Position MakeIn(LevelChunk chunk, string name)
    {
        return (Position)AssetFactory.CreateAsset(typeof(Position), chunk.GetChunkFolder(), name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGeneratorForChunk(typeof(Position), chunk, Enums.Layouts.LAYER_1), asset =>
            {
                var instance = (Position)asset;
                instance.Chunk = chunk.AdditionalPath!;
                instance.AdditionalPath = chunk.AdditionalPath;
                instance.RegenerateLinks();
                asset.SetData(new PositionData(asset) { Coords = new Vector3(9, 0, 0) });
                return AssetCreationStatus.Success;
            }, Enums.Layouts.LAYER_1)!;
    }

    private static OverrideDelta Coords(Single x)
    {
        var delta = new OverrideDelta();
        delta.Set["AssetData.Coords.X"] = x;
        return delta;
    }

    [Fact]
    public void AnEditedInstanceIsAnEntryOfItsChunksOneFile()
    {
        var (chunk, first, second) = GameChunk();
        var game = File.ReadAllBytes(chunk.MetadataFile);

        MoveTo(first, 5);

        var path = Assert.Single(OverrideFiles());
        Assert.Equal(Path.GetFullPath(OverridePath(chunk)), Path.GetFullPath(path));
        var file = OverrideFile.Read(path);
        Assert.Equal(chunk.URI, file.Asset);
        Assert.False(file.ChangesItsAsset);
        Assert.Equal([first.URI.ToString()], file.Resources.Keys);
        Assert.Equal(game, File.ReadAllBytes(chunk.MetadataFile));

        MoveTo(second, 6);
        file = OverrideFile.Read(Assert.Single(OverrideFiles()));
        Assert.Equal(new[] { first.URI.ToString(), second.URI.ToString() }.Order(StringComparer.Ordinal), file.Resources.Keys);

        var opened = _project.Reopen();
        Assert.Equal(5f, XOf(first.URI));
        Assert.Equal(6f, XOf(second.URI));
        Assert.Equal(chunk.URI, opened.Overrides.ProjectOverrideOf(opened.AssetManager.GetAsset(first.URI))!.Chunk);
        Assert.Equal(OverrideKinds.Values, OverrideMarks.Of(opened.AssetManager.GetAsset(first.URI)));
        Assert.Equal([first.URI, second.URI], opened.AssetManager.GetAsset<LevelChunk>(chunk.URI).ChunkResources);
        var session = new LayerSession();
        Assert.True(session.Marks(opened.AssetManager.GetAsset(first.URI), "AssetData.Coords.X"));
        Assert.False(session.Marks(opened.AssetManager.GetAsset(first.URI), "AssetData.Coords.Y"));
    }

    [Fact]
    public async Task RevertingAnInstanceTakesItsEntryOut()
    {
        var (chunk, first, second) = GameChunk();
        MoveTo(first, 5);
        MoveTo(second, 6);

        Assert.True(await Store.RevertAsync(first));

        Assert.Equal([second.URI.ToString()], OverrideFile.Read(OverridePath(chunk)).Resources.Keys);
        Assert.Equal(1f, XOf(first.URI));
        Assert.Equal(6f, XOf(second.URI));

        Assert.True(await Store.RevertAsync(second));

        Assert.Empty(OverrideFiles());
        Assert.Equal(2f, XOf(second.URI));
    }

    // What's added stays: its assets are in the file, and the project may be using them
    [Fact]
    public async Task RevertingAChunkTakesWhatItChangedAwayAndKeepsWhatWasAdded()
    {
        var (chunk, first, _) = GameChunk();
        MoveTo(first, 5);
        chunk.Alias = "The project's beach";
        var added = MakeIn(chunk, "Position 2");
        chunk.ChunkResources.Add(added.URI);
        chunk.Save();
        Assert.True(Store.HasProjectOverride(chunk));

        Assert.True(await Store.RevertAsync(chunk));

        Assert.Equal("beach", Project.AssetManager.GetAsset(chunk.URI).Alias);
        Assert.Equal(1f, XOf(first.URI));
        var file = OverrideFile.Read(Assert.Single(OverrideFiles()));
        Assert.False(file.ChangesItsAsset);
        Assert.Empty(file.Resources);
        Assert.Equal([added.URI], file.Added.Select(element => element.Uri));
    }

    [Fact]
    public void WhatsAddedToAChunkIsAnElementOfItsOverrideAcrossReopening()
    {
        var (chunk, _, _) = GameChunk();
        var game = File.ReadAllBytes(chunk.MetadataFile);
        var added = MakeIn(chunk, "Position 2");
        chunk.ChunkResources.Add(added.URI);
        using (ChunkWriteBatch.Begin())
        {
            added.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
            chunk.Save();
        }

        Assert.False(File.Exists(Path.Combine(added.FullPath, $"{added.Name}.json")));
        Assert.Equal(game, File.ReadAllBytes(chunk.MetadataFile));
        var element = Assert.Single(OverrideFile.Read(Assert.Single(OverrideFiles())).Added);
        Assert.Equal((nameof(Position), 0, added.Name, added.ID, added.URI), (element.Kind, element.Layout, element.Name, element.Id, element.Uri));
        Assert.Equal((Project.BasePackage.URI, Project.Ps2Package.URI), (element.Package, element.Extends));
        Assert.Equal(9f, (Single)element.Data!["Coords"]!["X"]!);
        Assert.Equal(Path.GetFullPath(OverridePath(chunk)), Path.GetFullPath(added.MetadataFile));

        var opened = _project.Reopen();
        var reopened = opened.AssetManager.GetAsset<Position>(added.URI);
        Assert.Equal((Project.BasePackage.URI, Project.Ps2Package.URI, 9f), (reopened.Package, reopened.Extends, XOf(added.URI)));

        // Its edits change its element, nothing of them is an override of it
        MoveTo(reopened, 7);
        var file = OverrideFile.Read(Assert.Single(OverrideFiles()));
        Assert.Empty(file.Resources);
        Assert.Equal(7f, (Single)Assert.Single(file.Added).Data!["Coords"]!["X"]!);
        _project.Reopen();
        Assert.Equal(7f, XOf(added.URI));
    }

    [Fact]
    public void SavingAChunksOverridesTogetherWritesItsFileOnce()
    {
        var (chunk, first, second) = GameChunk();
        MoveTo(first, 5);
        var path = OverridePath(chunk);
        var written = new List<DateTime>();
        var data = new[] { first, second }.Select(position => ((IAsset)position).GetData<PositionData>()).ToList();
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        using (ChunkWriteBatch.Begin())
        {
            foreach (var (position, each) in new[] { first, second }.Zip(data))
            {
                each.Coords = new Vector3(each.Coords.X + 10, 0, 0);
                position.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
                written.Add(File.GetLastWriteTimeUtc(path));
            }
        }

        Assert.Equal(2020, written[0].Year);
        Assert.Equal(2020, written[1].Year);
        Assert.NotEqual(2020, File.GetLastWriteTimeUtc(path).Year);
        Assert.Equal(2, OverrideFile.Read(path).Resources.Count);
    }

    // Saved again before the batch wrote the file, the asset's data's values aren't the store's yet
    [Fact]
    public void AnAssetSavedTwiceInABatchKeepsWhatItsFirstSaveHad()
    {
        var (chunk, first, _) = GameChunk();
        using (ChunkWriteBatch.Begin())
        {
            MoveTo(first, 5);
            first.Alias = "Moved";
            first.Serialize();
        }

        var entry = OverrideFile.Read(OverridePath(chunk)).Resources[first.URI.ToString()];
        Assert.Contains("AssetData.Coords.X", entry.Delta.Set.Keys);
        Assert.Equal("Moved", (string?)entry.Delta.Set["Alias"]);
    }

    // A game's chunk, an instance of it the project pointed at a crate of its own and one the project added linking the crate: one file, both links
    private (ObjectInstance Game, ObjectInstance Added, GameObject Crate, Folder Moved) ChunkLinkingACrate()
    {
        var crate = _project.Add(new GameObject(), "Crate", 0x50, Project.BasePackage);
        crate.SetData(new GameObjectData(crate) { Name = "CRATE" });
        var game = _project.Add(new ObjectInstance { Chunk = Beach, AdditionalPath = Beach, LayoutID = 0 }, "Instance 0", 0, Project.Ps2Package);
        game.SetData(new ObjectInstanceData(game));
        var chunk = AddBeach(game);
        _project.WriteRetail();
        Directory.CreateDirectory(Path.Combine(ProjectLayer, "Crates"));
        Directory.CreateDirectory(Path.Combine(ProjectLayer, "Moved"));
        _project.Manager.BuildProjectTree(follows: false);
        _project.Manager.WorkableProject = true;
        ((IAsset)game).GetData<ObjectInstanceData>().ObjectId = crate.URI;
        game.Save();
        var added = (ObjectInstance)AssetFactory.CreateAsset(typeof(ObjectInstance), chunk.GetChunkFolder(), "Added", string.Empty,
            TwinIdGeneratorServiceProvider.GetGeneratorForChunk(typeof(ObjectInstance), chunk, Enums.Layouts.LAYER_1), asset =>
            {
                var instance = (ObjectInstance)asset;
                instance.Chunk = chunk.AdditionalPath!;
                instance.AdditionalPath = chunk.AdditionalPath;
                instance.RegenerateLinks();
                asset.SetData(new ObjectInstanceData(asset) { ObjectId = crate.URI });
                return AssetCreationStatus.Success;
            }, Enums.Layouts.LAYER_1)!;
        chunk.ChunkResources.Add(added.URI);
        chunk.Save();
        added.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
        return (game, added, crate, _project.GetFolder(Project.BasePackage, "Moved"));
    }

    private void CheckAllLinkTo(ObjectInstance game, ObjectInstance added, LabURI crate, string file)
    {
        Assert.Contains(crate.ToString(), Store.AddedOf(added.URI)!.Element.Data!.ToString());
        Assert.Equal(crate, ((IAsset)added).GetData<ObjectInstanceData>().ObjectId);
        Assert.Equal(crate, ((IAsset)game).GetData<ObjectInstanceData>().ObjectId);
        Assert.Contains(crate, added.References);

        // Saved again it keeps the link
        added.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData | SerializationFlags.FixReferences);
        game.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var text = File.ReadAllText(file);
        Assert.Contains(crate.ToString(), text);
        Assert.DoesNotContain("res://Test/GameObject/Crate", text);

        var opened = _project.Reopen();
        foreach (var instance in new IAsset[] { game, added })
        {
            var link = ((IAsset)opened.AssetManager.GetAsset(instance.URI)).GetData<ObjectInstanceData>().ObjectId;
            Assert.Equal(crate, link);
            Assert.True(opened.AssetManager.DoesAssetExist(link));
        }
    }

    // A chunk's override rewritten as text by a move: the store and what reads it follow, whichever of what it holds was remapped first
    [Fact]
    public async Task WhatAChunksOverrideLinksFollowsAMove()
    {
        var (game, added, crate, moved) = ChunkLinkingACrate();
        var file = added.MetadataFile;

        Assert.True(await AssetRelocation.MoveAsync(crate, moved), _said);

        Assert.Equal("res://Test/Moved/Crate", crate.URI.ToString());
        CheckAllLinkTo(game, added, crate.URI, file);
    }

    [Fact]
    public async Task WhatAChunksOverrideLinksFollowsARenamedFolder()
    {
        var (game, added, crate, moved) = ChunkLinkingACrate();
        Assert.True(await AssetRelocation.MoveAsync(crate, _project.GetFolder(Project.BasePackage, "Crates")), _said);
        var file = added.MetadataFile;

        Assert.True(await AssetRelocation.RenameAsync(_project.GetFolder(Project.BasePackage, "Crates"), "Boxes"), _said);

        Assert.Equal("res://Test/Boxes/Crate", crate.URI.ToString());
        CheckAllLinkTo(game, added, crate.URI, file);
        _ = moved;
    }

    // A move failing once the override was rewritten: the journal puts the file back, the store has what's in it
    [Fact]
    public async Task AFailedMoveLeavesTheStoreWithWhatsPutBack()
    {
        var (game, added, crate, moved) = ChunkLinkingACrate();
        var old = crate.URI;
        var file = added.MetadataFile;
        var written = File.ReadAllText(file);
        Directory.CreateDirectory(Path.Combine(Project.ProjectPath, "prefabs"));
        var prefab = Path.Combine(Project.ProjectPath, "prefabs", "Crate.json");
        File.WriteAllText(prefab, $$"""{ "Data": { "ObjectId": { "_uri": "{{old}}" } } }""");
        AssetRelocation.BeforeRewrite = rewritten =>
        {
            if (rewritten == prefab)
            {
                Assert.Contains("res://Test/Moved/Crate", File.ReadAllText(file));
                throw new IOException("The disk is full");
            }
        };

        Assert.False(await AssetRelocation.MoveAsync(crate, moved));

        Assert.Contains("The disk is full", _said);
        Assert.Equal(written, File.ReadAllText(file));
        Assert.Equal(old, crate.URI);
        Assert.Contains(old.ToString(), Store.AddedOf(added.URI)!.Element.Data!.ToString());
        Assert.Equal(old, ((IAsset)added).GetData<ObjectInstanceData>().ObjectId);
        Assert.Equal(old, ((IAsset)game).GetData<ObjectInstanceData>().ObjectId);
    }

    // The writes of the file while the work runs
    private static async Task<int> WritesOf(string path, Func<Task> work)
    {
        var writes = 0;
        AtomicFile.Written = written =>
        {
            if (AssetFileStamps.PathComparer.Equals(Path.GetFullPath(written), Path.GetFullPath(path)))
            {
                Interlocked.Increment(ref writes);
            }
        };

        try
        {
            await work();
        }
        finally
        {
            AtomicFile.Written = null;
        }

        return writes;
    }

    // The game's chunk of instances that link to the crate through the chunk's override, the same file holding them all
    private (LevelChunk Chunk, List<ObjectInstance> Instances, GameObject Crate) ChunkOfInstancesLinkingACrate(int count)
    {
        var crate = _project.Add(new GameObject(), "Crate", 0x50, Project.BasePackage);
        crate.SetData(new GameObjectData(crate) { Name = "CRATE" });
        var instances = new List<ObjectInstance>();
        for (var i = 0; i < count; i++)
        {
            var instance = _project.Add(new ObjectInstance { Chunk = Beach, AdditionalPath = Beach, LayoutID = 0 }, $"Instance {i}", (UInt32)i, Project.Ps2Package);
            instance.SetData(new ObjectInstanceData(instance));
            instances.Add(instance);
        }

        var chunk = AddBeach([..instances]);
        _project.WriteRetail();
        _project.Manager.BuildProjectTree(follows: false);
        _project.Manager.WorkableProject = true;
        using (ChunkWriteBatch.Begin())
        {
            foreach (var instance in instances)
            {
                ((IAsset)instance).GetData<ObjectInstanceData>().ObjectId = crate.URI;
                instance.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
            }
        }

        return (chunk, instances, crate);
    }

    // Each holder of a chunk's override written alone was the whole file for each
    [Fact]
    public async Task ReplacingALinkOfManyOfAChunksAssetsWritesItsFileOnce()
    {
        var (chunk, instances, crate) = ChunkOfInstancesLinkingACrate(6);
        var box = _project.Add(new GameObject(), "Box", 0x51, Project.BasePackage);
        box.SetData(new GameObjectData(box) { Name = "BOX" });
        box.Serialize(SerializationFlags.SaveData);
        var index = await ProjectLinks.IndexAsync();
        await index.HoldersOf([crate.URI]);
        var plan = await TT_Lab.Assets.Replace.ReplacePlan.MakeAsync(crate.URI, box.URI);

        var writes = await WritesOf(OverridePath(chunk), () => TT_Lab.Assets.Replace.ReplaceExecutor.RunAsync(plan, plan.Usages));

        Assert.Equal(1, writes);
        Assert.All(instances, instance => Assert.Equal(box.URI, ((IAsset)instance).GetData<ObjectInstanceData>().ObjectId));
        Assert.All(instances, instance => Assert.Contains(box.URI, instance.References));
    }

    [Fact]
    public async Task DeletingWhatManyOfAChunksAssetsLinkToWritesItsFileOnce()
    {
        var (chunk, instances, crate) = ChunkOfInstancesLinkingACrate(6);
        await ProjectLinks.IndexAsync();

        var writes = await WritesOf(OverridePath(chunk), () => AssetDeletion.DeleteAsync(crate));

        Assert.Equal(1, writes);
        Assert.All(instances, instance => Assert.NotEqual(crate.URI, ((IAsset)instance).GetData<ObjectInstanceData>().ObjectId));
    }

    [Fact]
    public async Task TakingOutWhatManyOfAChunksAssetsLinkToWritesItsFileOnce()
    {
        var (chunk, instances, _) = ChunkOfInstancesLinkingACrate(6);
        var target = instances[0];
        using (ChunkWriteBatch.Begin())
        {
            foreach (var instance in instances.Skip(1))
            {
                ((IAsset)instance).GetData<ObjectInstanceData>().Instances = [target.URI];
                instance.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
            }
        }

        await ProjectLinks.IndexAsync();

        var writes = await WritesOf(OverridePath(chunk), () => ChunkTakeOut.TakeOutAsync([target]));

        Assert.Equal(1, writes);
        Assert.All(instances.Skip(1), instance => Assert.DoesNotContain(target.URI, ((IAsset)instance).GetData<ObjectInstanceData>().Instances));
    }

    // A chunk's scene open for Play has its resources loaded: what's added to the chunk is what its override has once the project is opened, like
    // what's read of a data file, and the chunk isn't built again for nothing
    [Fact]
    public void AChunkWithAdditionsIsntBuiltAgainWithNothingChanged()
    {
        Dictionary<string, LevelChunk> levels;
        using (RetailWrites.AllowAll())
        {
            (_, levels) = new TestChunks(_project, TT_Lab.Project.Project.GamePlatform.PS2).Make("beach");
        }

        _project.WriteRetail();
        levels["beach"].GetChunkFolder().Mark |= FolderMark.IsChunk;
        var added = MakeIn(levels["beach"], "Position 2");
        levels["beach"].ChunkResources.Add(added.URI);
        levels["beach"].Save();
        AssetFileStamps.Clear();
        var opened = _project.Reopen();
        _project.Manager.BuildProjectTree(follows: false);
        var chunk = opened.AssetManager.GetAsset<LevelChunk>(levels["beach"].URI);
        var addition = opened.AssetManager.GetAsset(added.URI);
        addition.GetData<PositionData>();
        using var editors = BuildCacheTests.ShowingEditors.Show(added.URI);

        Assert.Equal(["beach"], BuiltChunks.Packing(opened, chunk));
        Assert.True(addition.IsLoaded);
        Assert.Empty(BuiltChunks.Packing(opened, chunk));
    }

    // Another flow saving what this batch doesn't, its file written while the batch is on: the batch's write keeps what that one wrote
    [Fact]
    public void ParallelSavesKeepEachOthersEntries()
    {
        var (chunk, first, second) = GameChunk();
        using (ChunkWriteBatch.Begin())
        {
            MoveTo(first, 5);
            Task elsewhere;
            using (ExecutionContext.SuppressFlow())
            {
                elsewhere = Task.Run(() => MoveTo(second, 6));
            }

            elsewhere.GetAwaiter().GetResult();
            Assert.Equal([second.URI.ToString()], OverrideFile.Read(OverridePath(chunk)).Resources.Keys);
        }

        Assert.Equal(new[] { first.URI.ToString(), second.URI.ToString() }.Order(StringComparer.Ordinal), OverrideFile.Read(OverridePath(chunk)).Resources.Keys);
        _project.Reopen();
        Assert.Equal((5f, 6f), (XOf(first.URI), XOf(second.URI)));
    }

    // A mod's values under the project's, each in its layer's one file of the chunk. What the mod added is the mod's: the project's edit of it is
    // the project's override of it
    [Fact]
    public async Task AModsChunkOverrideAndTheProjectsOverIt()
    {
        var first = AddPosition("Position 0", 0, 1);
        var second = AddPosition("Position 1", 1, 2);
        var chunk = AddBeach(first, second);
        var mod = new TestMod(_project, ModId).OverrideInChunk(chunk.URI, first.URI, typeof(Position), Coords(3)).OverrideInChunk(chunk.URI, second.URI, typeof(Position), Coords(4));
        var addition = new LabURI($"res://{ModId}/PS2/{Beach}/Position/Layout_0/Position 2");
        mod.AddToChunk(chunk.URI, package => new AddedElement
        {
            Kind = nameof(Position), Layout = 0, Name = "Position 2", Id = 2, Uri = addition, Package = new LabURI(package), Extends = Project.Ps2Package.URI,
            Data = JObject.Parse(JsonConvert.SerializeObject(new PositionData(first) { Coords = new Vector3(8, 0, 0) }))
        });
        mod.Install();
        Assert.Empty(OverrideFiles());

        var opened = _project.Reopen();

        Assert.Equal(3f, XOf(first.URI));
        Assert.Equal(4f, XOf(second.URI));
        Assert.Equal(8f, XOf(addition));
        var added = opened.AssetManager.GetAsset<Position>(addition);
        Assert.Equal((new LabURI($"res://{ModId}"), Project.Ps2Package.URI), (added.Package, added.Extends));
        Assert.True(added.IsEmbedded);
        Assert.Equal(Path.Combine(mod.Root, "assets", ModId, "PS2", Beach.Replace('/', Path.DirectorySeparatorChar), "beach.override"), Path.GetFullPath(added.MetadataFile));

        MoveTo(opened.AssetManager.GetAsset(first.URI), 5);
        MoveTo(added, 6);

        var path = OverridePath(opened.AssetManager.GetAsset<LevelChunk>(chunk.URI));
        Assert.Equal(Path.GetFullPath(path), Path.GetFullPath(Assert.Single(OverrideFiles())));
        var file = OverrideFile.Read(path);
        Assert.Equal(new[] { first.URI.ToString(), addition.ToString() }.Order(StringComparer.Ordinal), file.Resources.Keys);
        Assert.Empty(file.Added);
        Assert.Equal(8f, (Single)OverrideFile.Read(added.MetadataFile).Added.Single().Data!["Coords"]!["X"]!);

        opened = _project.Reopen();
        var layers = opened.Overrides.LayersOf(first.URI, typeof(Position));
        Assert.Equal([ModId, "Test"], layers.Select(layer => layer.Layer.Name));
        Assert.All(layers, layer => Assert.Equal(chunk.URI, layer.Chunk));
        Assert.Equal((5f, 4f, 6f), (XOf(first.URI), XOf(second.URI), XOf(addition)));

        Assert.True(await opened.Overrides.RevertAsync(opened.AssetManager.GetAsset(first.URI)));
        Assert.Equal(3f, XOf(first.URI));
        Assert.True(await opened.Overrides.RevertAsync(opened.AssetManager.GetAsset(addition)));
        Assert.Equal(8f, XOf(addition));
        Assert.Empty(OverrideFiles());
    }

    [Fact]
    public void EntriesOfWhatTheProjectDoesntHaveAreOrphansOfTheirFile()
    {
        var (chunk, first, _) = GameChunk();
        MoveTo(first, 5);
        var path = OverridePath(chunk);
        var gone = new LabURI($"res://PS2/{Beach}/Position/Layout_0/Position 7");
        var other = new LabURI($"res://PS2/{Beach}/Position/Layout_0/Position 8");
        var file = OverrideFile.Read(path);
        foreach (var uri in new[] { gone, other })
        {
            file.Resources[uri.ToString()] = new OverrideFile { Asset = uri, Type = TypeKeys.KeyOf(typeof(Position)), Delta = Coords(1) };
        }

        file.Write(path);

        var opened = _project.Reopen();

        Assert.Equal(Path.GetFullPath(path), Path.GetFullPath(Assert.Single(opened.Overrides.Orphans)));
        Assert.Equal(5f, XOf(first.URI));
    }

    // A chunk's override holds much else, deleting it isn't what's to be done about one thing it names
    [Fact]
    public async Task WhyNotExportableSaysNotToDeleteAChunksOverrideWhole()
    {
        var (chunk, first, _) = GameChunk();
        RetailManifest.Write(Project, RetailPackages.Names);
        MoveTo(first, 5);
        var path = OverridePath(chunk);
        var gone = new LabURI($"res://PS2/{Beach}/Position/Layout_0/Position 7");
        var file = OverrideFile.Read(path);
        file.Resources[gone.ToString()] = new OverrideFile { Asset = gone, Type = TypeKeys.KeyOf(typeof(Position)), Delta = Coords(1) };
        file.Write(path);
        _project.Reopen();

        var why = await RetailState.WhyNotExportableAsync(_project.Project);

        Assert.Contains("beach.override", why);
        Assert.Contains("take what names them out of it", why);
        Assert.DoesNotContain("delete it", why);
    }

    [Fact]
    public void AnEntryOutsideTheChunkIsNotApplied()
    {
        var (chunk, first, _) = GameChunk();
        var elsewhere = _project.Add(new Position { Chunk = "levels/earth/hub/other", AdditionalPath = "levels/earth/hub/other", LayoutID = 0 }, "Position 0", 0, Project.Ps2Package);
        elsewhere.SetData(new PositionData(elsewhere) { Coords = new Vector3(1, 0, 0) });
        _project.Add(new LevelChunk { AdditionalPath = "levels/earth/hub/other", ChunkResources = [elsewhere.URI] }, "other", 0, Project.Ps2Package);
        _project.WriteRetail();
        MoveTo(first, 5);
        var path = OverridePath(chunk);
        var file = OverrideFile.Read(path);
        file.Resources[elsewhere.URI.ToString()] = new OverrideFile { Asset = elsewhere.URI, Type = TypeKeys.KeyOf(typeof(Position)), Delta = Coords(9) };
        file.Write(path);

        var opened = _project.Reopen();

        Assert.Equal(1f, XOf(elsewhere.URI));
        Assert.Equal(Path.GetFullPath(path), Path.GetFullPath(Assert.Single(opened.Overrides.Orphans)));
    }

    [Fact]
    public void AnEntryGivenTwiceIsAMistake()
    {
        const string text = """
            { "Format": 2, "Asset": "res://PS2/a/a", "Type": "t",
              "Resources": { "res://PS2/a/P/b": { "Type": "t" }, "res://PS2/a/P/b": { "Type": "t" } } }
            """;
        Assert.ThrowsAny<JsonException>(() => OverrideFile.Parse(text));
    }

    // Files of the shape before chunks kept their assets, a project made by an earlier build
    [Fact]
    public void AnOverrideOfAnEarlierFormatRefusesTheProject()
    {
        var (chunk, first, _) = GameChunk();
        MoveTo(first, 5);
        var path = OverridePath(chunk);
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Format\": 2", "\"Format\": 1"));

        var refused = Assert.ThrowsAny<Exception>(() => _project.Reopen());

        Assert.Contains("Create the project again", refused.ToString());
    }
}
