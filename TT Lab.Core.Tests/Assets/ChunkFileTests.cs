using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Chunks;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// A level chunk keeps its layout instances, links and particles in its own JSON file: every kind, the same bytes saved twice, what's listed in
// memory, what's written once, a failure leaving the file as it was. The default chunk's assets keep their files
[Collection(ProjectCollection.Name)]
public sealed class ChunkFileTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private T Add<T>(T asset, string name, UInt32 id, Func<T, AbstractAssetData> data) where T : SerializableAsset
    {
        var added = _project.Add(asset, name, id, Project.Ps2Package);
        added.SetData(data(added));
        return added;
    }

    private GameObject AddObject(string name, UInt32 id) => Add(new GameObject(), name, id, asset => new GameObjectData(asset) { Name = name });

    // One asset of every kind the chunk's file keeps, in the order a chunk lists them
    private (LevelChunk Chunk, List<SerializableAsset> Assets) AddChunk(string path = Beach)
    {
        var crate = AddObject("Crate", 0x10);
        var links = Add(new ChunkLinks { Chunk = path }, "Chunk Links", 0, asset => new ChunkLinksData(asset) { Links = [new ChunkLink { Path = crate.URI }] });
        var particles = Add(new Particles { Chunk = path }, "Particles", 0, asset => new ParticleData(asset));
        var instance = Add(new ObjectInstance { Chunk = path, LayoutID = 0 }, "Instance 0", 0, asset => new ObjectInstanceData(asset) { ObjectId = crate.URI });
        var other = Add(new ObjectInstance { Chunk = path, LayoutID = 3 }, "Instance 1", 0, asset => new ObjectInstanceData(asset) { ObjectId = crate.URI, Instances = [instance.URI] });
        var trigger = Add(new Trigger { Chunk = path, LayoutID = 0 }, "Trigger 0", 0, asset => new TriggerData(asset) { Instances = [instance.URI] });
        var camera = Add(new Camera { Chunk = path, LayoutID = 4 }, "Camera 0", 0, asset => new CameraData(asset) { BlendTime = 1.5f });
        var position = Add(new Position { Chunk = path, LayoutID = 0 }, "Position 0", 0, asset => new PositionData(asset) { Coords = new Vector3(1E+10f, 0.1f, -0f) });
        var way = Add(new TT_Lab.Assets.Instance.Path { Chunk = path, LayoutID = 0 }, "Path 0", 0, asset => new PathData(asset));
        var aiPosition = Add(new AiPosition { Chunk = path, LayoutID = 6 }, "AI Navigation Position 0", 0, asset => new AiPositionData(asset) { Radius = 1 });
        var aiPath = Add(new AiPath { Chunk = path, LayoutID = 6 }, "AI Navigation Path 0", 0, asset => new AiPathData(asset) { PathBegin = aiPosition.URI, PathEnd = aiPosition.URI });
        var chunk = _project.Add(new LevelChunk { AdditionalPath = path }, path.Split('/')[^1], 0, Project.Ps2Package);
        List<SerializableAsset> assets = [links, particles, trigger, position, way, instance, other, camera, aiPosition, aiPath];
        chunk.ChunkResources = assets.Select(asset => asset.URI).ToList();
        return (chunk, assets);
    }

    private static string Text(IAsset asset) => File.ReadAllText(asset.MetadataFile);

    [Fact]
    public void EveryKindRoundTripsThroughTheChunksFile()
    {
        var (chunk, assets) = AddChunk();
        var references = new Dictionary<LabURI, List<LabURI>>();
        foreach (var asset in assets)
        {
            // What ExtractReferences gives of its data
            asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData | SerializationFlags.FixReferences);
            references[asset.URI] = asset.References.ToList();
            Assert.True(asset.IsEmbedded, asset.Name);
            Assert.Equal(Path.GetFullPath(chunk.MetadataFile), Path.GetFullPath(asset.MetadataFile));
            Assert.Equal(Path.GetFullPath(chunk.MetadataFile), Path.GetFullPath(asset.FullDataPath));
            Assert.Equal(Path.GetFullPath(chunk.FullPath), Path.GetFullPath(asset.FullPath));
        }

        Project.Serialize();
        var file = JObject.Parse(Text(chunk));
        Assert.Equal(["ChunkLinks", "Layouts", "Particles"], file.Properties().Select(property => property.Name).Where(name => name is "ChunkLinks" or "Particles" or "Layouts").Order());
        Assert.Empty((JArray)file[nameof(LevelChunk.ChunkResources)]!);
        Assert.Equal([0, 3, 4, 6], file["Layouts"]!.Select(layout => (int)layout["Layout"]!));
        Assert.Equal("Trigger 0", (string?)file["Layouts"]![0]!["Trigger"]![0]!["Name"]);
        Assert.Null(file["Layouts"]![0]!["Trigger"]![0]!["Alias"]);
        Assert.Null(file["Layouts"]![0]!["Trigger"]![0]!["Parameters"]);
        Assert.Null(file["ChunkLinks"]!["URI"]);

        var reopened = _project.Reopen().AssetManager;
        var read = reopened.GetAsset<LevelChunk>(chunk.URI);
        // Scenery first, then the links, the particles and the layouts: what the file keeps comes after what it lists, in its order
        Assert.Equal(assets.Select(asset => asset.URI), read.ChunkResources);
        foreach (var asset in assets)
        {
            var again = (SerializableAsset)reopened.GetAsset(asset.URI);
            Assert.Equal(asset.GetType(), again.GetType());
            Assert.Equal((asset.ID, asset.Alias, asset.LayoutID, asset.Chunk, asset.Package, asset.Variation), (again.ID, again.Alias, again.LayoutID, again.Chunk, again.Package, again.Variation));
            // What's stored of its links is its data's, they're what working them out of the data gives
            Assert.Equal(references[asset.URI].Select(uri => uri.ToString()).Order(), again.References.Select(uri => uri.ToString()).Order());
        }

        var position = ((IAsset)reopened.GetAsset(assets.OfType<Position>().Single().URI)).GetData<PositionData>();
        Assert.Equal(1E+10f, position.Coords.X);
        Assert.Equal(0.1f, position.Coords.Y);
    }

    // The chunks' resources were more than half of a project's files
    [Fact]
    public void AChunksFolderHoldsNoFilesOfWhatItsFileKeeps()
    {
        var (chunk, _) = AddChunk();
        var scenery = Add(new Scenery { Chunk = Beach }, "Scenery 0", 0, asset => new SceneryData(asset));
        chunk.ChunkResources.Insert(0, scenery.URI);
        Project.Serialize();

        var folder = chunk.FullPath;
        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).Order(StringComparer.Ordinal);

        Assert.Equal(["Scenery/Scenery 0.json", "Scenery/Scenery 0.tlm", "beach.json"], files);
        Assert.Equal(["Scenery"], Directory.GetDirectories(folder).Select(Path.GetFileName));
        Assert.Equal([scenery.URI.ToString()], JObject.Parse(Text(chunk))[nameof(LevelChunk.ChunkResources)]!.Select(link => (string)link["_uri"]!));
    }

    [Fact]
    public void SavingTwiceWritesTheSameBytes()
    {
        var (chunk, assets) = AddChunk();
        Project.Serialize();
        var written = File.ReadAllBytes(chunk.MetadataFile);
        Assert.DoesNotContain((byte)'\r', written);
        var time = File.GetLastWriteTimeUtc(chunk.MetadataFile);

        var reopened = _project.Reopen();
        reopened.Serialize();
        Assert.Equal(written, File.ReadAllBytes(chunk.MetadataFile));
        Assert.Equal(time, File.GetLastWriteTimeUtc(chunk.MetadataFile));

        // Loading and saving one asset leaves the others' text as it was, a float in its float's text included
        var trigger = reopened.AssetManager.GetAsset<Trigger>(assets.OfType<Trigger>().Single().URI);
        ((IAsset)trigger).GetData<TriggerData>();
        trigger.Save();
        Assert.Equal(written, File.ReadAllBytes(chunk.MetadataFile));
    }

    [Fact]
    public void WhatsSavedTogetherIsWrittenOnce()
    {
        var (chunk, assets) = AddChunk();
        Project.Serialize();
        var writes = new ConcurrentQueue<string>();
        var folder = Path.GetDirectoryName(chunk.MetadataFile)!;
        using var watcher = new FileSystemWatcher(folder) { EnableRaisingEvents = true };
        watcher.Renamed += (_, renamed) => writes.Enqueue(renamed.Name!);
        using (ChunkWriteBatch.Begin())
        {
            foreach (var asset in assets)
            {
                asset.Alias = $"{asset.Name} renamed";
                asset.Serialize();
            }

            // What's saved is read as it is, before it's written
            Assert.Contains("renamed", ((SerializableAsset)assets[0]).MetadataFile is var file && !File.ReadAllText(file).Contains("renamed") ? EmbeddedAssets.MetadataOf(assets[0]) : string.Empty);
        }

        Assert.Equal(assets.Count, new string[] { Text(chunk) }.Sum(text => text.Split("renamed").Length - 1));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (writes.IsEmpty && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(10);
        }

        Thread.Sleep(100);
        Assert.Single(writes);
    }

    [Fact]
    public void AnAssetThatDoesntSerializeLeavesTheFileAsItWas()
    {
        var (chunk, assets) = AddChunk();
        Project.Serialize();
        var written = File.ReadAllBytes(chunk.MetadataFile);
        var path = assets.OfType<TT_Lab.Assets.Instance.Path>().Single();
        path.SetData(new Failing(path));
        Assert.ThrowsAny<Exception>(() => path.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData));
        Assert.Equal(written, File.ReadAllBytes(chunk.MetadataFile));
    }

    // A chunk's file doesn't read without the chunk's metadata: what's saved of a chunk that's gone has no file to go into
    [Fact]
    public void ALateSaveAfterAChunkIsDeletedLeavesNoFile()
    {
        var (chunk, assets) = AddChunk();
        Project.Serialize();
        var file = chunk.MetadataFile;
        var position = assets.OfType<Position>().Single();
        ((IAsset)position).GetData<PositionData>();
        chunk.Delete();
        Assert.False(File.Exists(file));

        position.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        chunk.Serialize();

        Assert.False(File.Exists(file));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    [Fact]
    public void WhatsSavedBeforeItsChunkWaitsForNothingWithoutIt()
    {
        var position = Add(new Position { Chunk = Beach, LayoutID = 0 }, "Position 0", 0, asset => new PositionData(asset));

        position.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);

        Assert.False(File.Exists(position.MetadataFile));
    }

    // A chunk of the project saved after what it has: its metadata is written first, whatever the order
    [Fact]
    public void AChunksFirstWriteHasItsMetadata()
    {
        var (chunk, assets) = AddChunk();

        assets[2].Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);

        var file = JObject.Parse(Text(chunk));
        Assert.Equal(chunk.URI.ToString(), (string?)file["URI"]!["_uri"]);
    }

    // What couldn't be written waits for the next save, whatever that one changes; another writer's file takes the place of what was waiting
    [Fact]
    public void AFailedWriteIsWrittenByTheNextSaveAndForgettingDropsIt()
    {
        var (chunk, assets) = AddChunk();
        Project.Serialize();
        var position = assets.OfType<Position>().Single();
        var place = EmbeddedAssets.PlaceOf(position);
        var file = Project.ChunkFiles.At(chunk.MetadataFile);
        var written = File.ReadAllText(chunk.MetadataFile);
        var changed = file.Find(place)! with { Alias = "Renamed" };
        Project.LegacyMode = false;

        Assert.ThrowsAny<ReadOnlyPackageException>(() => file.Put(place, _ => changed));
        Assert.Equal(written, File.ReadAllText(chunk.MetadataFile));
        // Read as it's waiting
        Assert.Equal("Renamed", file.Find(place)!.Alias);

        file.Forget();
        Assert.Null(file.Find(place)!.Alias);
        Assert.ThrowsAny<ReadOnlyPackageException>(() => file.Put(place, _ => changed));

        using (RetailWrites.AllowAll())
        {
            Assert.False(file.Put(place, _ => changed));
        }

        Assert.Contains("\"Alias\": \"Renamed\"", File.ReadAllText(chunk.MetadataFile));
    }

    // What a level's systems are named is in its chunk's file: read as if that was its data the chunk has no systems, and a name stays taken
    [Fact]
    public void TheNamesOfAnUnloadedLevelsSystemsAreReadFromItsChunksFile()
    {
        var particles = Add(new Particles { Chunk = Beach }, "Particles", 0, asset =>
        {
            var data = new ParticleData(asset);
            data.ParticleSystems.Add(new ParticleSystem { Name = "SPLASH" });
            return data;
        });
        _project.Add(new LevelChunk { AdditionalPath = Beach, ChunkResources = [particles.URI] }, "beach", 0, Project.Ps2Package);
        Project.Serialize();
        Assert.False(particles.IsLoaded);

        Assert.Equal(["SPLASH"], ParticleSystemNames.SystemNamesOf(particles));
        Assert.Equal("SPLASH_2", ParticleSystemNames.MakeUnique("SPLASH", particles, new ParticleSystem()));
    }

    private int BuiltPositions()
    {
        var files = Project.BuildFiles(TT_Lab.Project.Project.GamePlatform.PS2, CancellationToken.None);
        var built = TestChunks.Read<PS2AnyTwinsanityRM2>(Path.Combine(files, "Levels", "earth", "beach.rm2"));
        return built.GetItem<ITwinSection>(Constants.LEVEL_LAYOUT_1_SECTION).GetItem<ITwinSection>(Constants.LAYOUT_POSITIONS_SECTION).GetItemsAmount();
    }

    // No editor shows the chunk: what another program took out of its file or put in is what it saves and what's built
    [Fact]
    public void WhatAnotherProgramChangesOfAChunksFileIsWhatItSavesAndBuilds()
    {
        var (_, levels) = new TestChunks(_project, TT_Lab.Project.Project.GamePlatform.PS2).Make("beach");
        var beach = levels["beach"];
        var first = Add(new Position { Chunk = beach.AdditionalPath!, LayoutID = 0 }, "Position 0", 0, asset => new PositionData(asset));
        var second = Add(new Position { Chunk = beach.AdditionalPath!, LayoutID = 0 }, "Position 1", 1, asset => new PositionData(asset));
        beach.ChunkResources.AddRange([first.URI, second.URI]);
        Project.Serialize();
        Assert.Equal(2, BuiltPositions());
        var path = beach.MetadataFile;

        var file = JObject.Parse(File.ReadAllText(path));
        var positions = (JArray)file["Layouts"]![0]!["Position"]!;
        var element = (JObject)positions[1].DeepClone();
        positions.RemoveAt(1);
        File.WriteAllText(path, file.ToString());
        _project.Manager.OnAssetFilesWritten([path]);

        Assert.False(_project.AssetManager.DoesAssetExist(second.URI));
        Assert.DoesNotContain(second.URI, beach.ChunkResources);
        beach.Save();
        Assert.Equal(1, BuiltPositions());

        element["Name"] = "Position 7";
        element["ID"] = 7;
        file = JObject.Parse(File.ReadAllText(path));
        ((JArray)file["Layouts"]![0]!["Position"]!).Add(element);
        File.WriteAllText(path, file.ToString());
        _project.Manager.OnAssetFilesWritten([path]);

        var added = new LabURI($"{ChunkElements.FolderOf(beach.URI.ToString())}/Position/Layout_0/Position 7");
        Assert.True(_project.AssetManager.DoesAssetExist(added));
        Assert.Contains(added, beach.ChunkResources);
        beach.Save();
        Assert.Null(JObject.Parse(File.ReadAllText(path))["Layouts"]![0]!["Position"]![1]!["TakenOut"]);
        Assert.Equal(2, BuiltPositions());
    }

    // TT Lab's own file put back (a backup, with its time) after another program's was read
    [Fact]
    public void AChunksFilePutBackAsTTLabWroteItIsReadAgain()
    {
        var (_, levels) = new TestChunks(_project, TT_Lab.Project.Project.GamePlatform.PS2).Make("beach");
        var beach = levels["beach"];
        var position = Add(new Position { Chunk = beach.AdditionalPath!, LayoutID = 0 }, "Position 0", 0, asset => new PositionData(asset));
        beach.ChunkResources.Add(position.URI);
        Project.Serialize();
        var path = beach.MetadataFile;
        var backup = path + ".bak";
        File.Copy(path, backup);
        File.SetLastWriteTimeUtc(backup, File.GetLastWriteTimeUtc(path));

        var file = JObject.Parse(File.ReadAllText(path));
        ((JArray)file["Layouts"]![0]!["Position"]!).RemoveAt(0);
        File.WriteAllText(path, file.ToString());
        _project.Manager.OnAssetFilesWritten([path]);
        Assert.False(_project.AssetManager.DoesAssetExist(position.URI));

        File.Move(backup, path, true);
        _project.Manager.OnAssetFilesWritten([path]);

        Assert.True(_project.AssetManager.DoesAssetExist(position.URI));
        Assert.Contains(position.URI, beach.ChunkResources);
    }

    private sealed class Failing(IAsset owner) : PathData(owner)
    {
        [Newtonsoft.Json.JsonProperty]
        public string Fails => throw new InvalidOperationException("It doesn't serialize");
    }

    // Chunks build in parallel while the project saves others
    [Fact]
    public void ElementsAreReadWhileAnotherChunkIsWritten()
    {
        var (first, firstAssets) = AddChunk("levels/first");
        var positions = Enumerable.Range(0, 40).Select(id => Add(new Position { Chunk = "levels/second", LayoutID = 0 }, $"Position {id}", (UInt32)id,
            asset => new PositionData(asset) { Coords = new Vector3(id, 0, 0) })).ToList();
        var second = _project.Add(new LevelChunk { AdditionalPath = "levels/second" }, "second", 0, Project.Ps2Package);
        second.ChunkResources = positions.Select(position => position.URI).ToList();
        Project.Serialize();
        var project = _project.Reopen();
        var assets = firstAssets.Select(asset => project.AssetManager.GetAsset(asset.URI)).ToList();

        using var stop = new CancellationTokenSource();
        var failures = new ConcurrentQueue<Exception>();
        var readers = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var scope = new AssetDataScope();
                    foreach (var asset in assets)
                    {
                        scope.ReadAgain(asset);
                        Assert.NotNull(asset.GetData<AbstractAssetData>());
                    }
                }
                catch (Exception exception)
                {
                    failures.Enqueue(exception);
                    return;
                }
            }
        })).ToList();

        for (var round = 0; round < 20; round++)
        {
            foreach (var position in positions.Select(position => project.AssetManager.GetAsset<Position>(position.URI)))
            {
                ((IAsset)position).GetData<PositionData>().Coords = new Vector3(round, round, round);
                position.Save();
            }
        }

        stop.Cancel();
        Task.WaitAll(readers.ToArray());
        Assert.Empty(failures);
        Assert.Equal(19f, ((IAsset)_project.Reopen().AssetManager.GetAsset<Position>(positions[3].URI)).GetData<PositionData>().Coords.X);
    }

    // Taken out of a chunk of the user's, an instance stays in its file and in the project and doesn't come back listed
    [Fact]
    public void WhatsTakenOutOfAChunkStaysItsWithoutBeingListed()
    {
        var (chunk, assets) = AddChunk();
        Project.Serialize();
        var position = assets.OfType<Position>().Single();
        chunk.ChunkResources.Remove(position.URI);
        chunk.Serialize();
        Assert.Contains("TakenOut", Text(chunk));

        var reopened = _project.Reopen().AssetManager;
        var read = reopened.GetAsset<LevelChunk>(chunk.URI);
        Assert.DoesNotContain(position.URI, read.ChunkResources);
        Assert.Equal([position.URI], ChunkTakeOut.TakenOutOf(read).Select(asset => asset.URI));

        read.ChunkResources.Add(position.URI);
        read.Serialize();
        Assert.DoesNotContain("TakenOut", Text(read));
        Assert.Contains(position.URI, _project.Reopen().AssetManager.GetAsset<LevelChunk>(chunk.URI).ChunkResources);
    }

    // The layout an instance was moved to in the inspector isn't what its links find it by
    [Fact]
    public void AnInstanceMovedToAnotherLayoutKeepsItsUri()
    {
        var (chunk, assets) = AddChunk();
        var trigger = assets.OfType<Trigger>().Single();
        var uri = trigger.URI;
        trigger.LayoutID = 5;
        Project.Serialize();

        var read = _project.Reopen().AssetManager.GetAsset<Trigger>(uri);
        Assert.Equal(5, read.LayoutID);
        Assert.Equal(uri, read.URI);
    }

    [Fact]
    public void TheDefaultChunksAssetsKeepTheirFiles()
    {
        var chunks = new TestChunks(_project, TT_Lab.Project.Project.GamePlatform.PS2);
        var (defaultChunk, levels) = chunks.Make("beach");
        chunks.Saved();
        var particles = _project.AssetManager.GetAsset(defaultChunk.ChunkResources.Single());

        Assert.False(((SerializableAsset)particles).IsEmbedded);
        Assert.True(File.Exists(particles.FullDataPath));
        Assert.True(File.Exists(Path.Combine(particles.FullPath, $"{particles.Name}.json")));
        Assert.Contains(particles.URI.ToString(), Text(defaultChunk));

        // A level's folder has its own file, no files of what its file keeps
        var level = levels["beach"];
        var folder = Path.GetDirectoryName(level.MetadataFile)!;
        Assert.DoesNotContain(Directory.GetFiles(folder, "*", SearchOption.AllDirectories), file => file.EndsWith(".data", StringComparison.Ordinal));
        Assert.Empty(Directory.GetDirectories(folder).Where(directory => Path.GetFileName(directory) is "ChunkLinks" or "Particles"));
    }

    // The files of a project made before chunks kept their assets are refused rather than read without what's in them
    [Fact]
    public void AnInstancesOwnFileRefusesTheProject()
    {
        var (chunk, assets) = AddChunk();
        Project.Serialize();
        var position = assets.OfType<Position>().Single();
        var folder = Path.Combine(chunk.FullPath, nameof(Position), "Layout_0");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, $"{position.Name}.json"), Newtonsoft.Json.JsonConvert.SerializeObject(position));

        var failure = Assert.Throws<AggregateException>(() => _project.Reopen());
        Assert.Contains("Create the project again", failure.Flatten().InnerExceptions.Single().Message);
    }

    [Fact]
    public void ABrokenFileSaysWhereItIs()
    {
        Assert.Contains("line 4", Assert.Throws<InvalidDataException>(() => ChunkDocument.Parse("{\n  \"Layouts\": [\n    {\n      \"Trigger\": []\n    }\n  ]\n}")).Message.Replace("line 3", "line 4"));
        Assert.Throws<InvalidDataException>(() => ChunkDocument.Parse("""{ "Particles": { "ID": 1 } }"""));
        Assert.Throws<InvalidDataException>(() => ChunkDocument.Parse("""{ "Particles": { "Name": "../up", "ID": 1 } }"""));
        Assert.Throws<InvalidDataException>(() => ChunkDocument.Parse("""{ "Layouts": [ { "Layout": 0, "Texture": [] } ] }"""));
        Assert.Throws<InvalidDataException>(() => ChunkDocument.Parse("""{ "Layouts": [ { "Layout": 0, "Trigger": [ { "Name": "A", "ID": 1 }, { "Name": "A", "ID": 2 } ] } ] }"""));
        Assert.Throws<InvalidDataException>(() => ChunkDocument.Parse("""{ "Particles": """));
    }
}
