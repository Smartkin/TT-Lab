using System.Collections.Concurrent;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Resolvers.Decompiler;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Build;

// What scripts name goes into the chunk they're built into (Q35's R7): the objects an object's graphs, command sequences and commands name
// with what those refer to, the graphs a graph runs, a template's graphs' too; a name is written as what the build gives its asset, and a
// chunk is kept while the collision surfaces and default particle systems its scripts name have the values it was built with
[Collection(ProjectCollection.Name)]
public sealed class ScriptReferenceBuildTests : IDisposable
{
    private const UInt32 CrateId = 0x12;
    private const UInt32 NestedId = 0x13;
    private const UInt32 ShellId = 0x14;
    private const UInt32 HealthId = 0x15;
    private const UInt32 SpawnerId = 0x40;
    private const UInt32 SpawnGraphId = 0x21;
    private const UInt32 ChildGraphId = 0x23;

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    // A graph of one state running the child, whose body is the commands given while the object is the focus
    private static string Script(string name, string child, string focus, string commands) =>
        $"behaviour {name} {{\n" +
        $"   state S({child}) {{\n" +
        $"      if FocusActorEquals({focus}) > 0.5 {{\n" +
        commands +
        "         execute S;\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    private BehaviourGraph AddGraph(string name, UInt32 id, string script)
    {
        var graph = _project.Add(new BehaviourGraph(), name, id, Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script });
        // Building lets go of the data of what it resolved and reads it again when it needs it
        graph.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        return graph;
    }

    private GameObject AddObject(string name, UInt32 id, Func<GameObject, GameObjectData>? data = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, Project.Ps2Package);
        gameObject.SetData(data?.Invoke(gameObject) ?? new GameObjectData(gameObject));
        gameObject.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        return gameObject;
    }

    // CRATE and HEALTH named by the spawner's graph and the graph it runs, SHELL by its commands; CRATE spawns NESTED
    private GameObject AddSpawner(bool listsResources)
    {
        var nested = AddObject("NESTED", NestedId);
        AddObject("CRATE", CrateId, crate => new GameObjectData(crate) { ObjectSlots = [nested.URI] });
        AddObject("SHELL", ShellId);
        AddObject("HEALTH", HealthId);
        var child = AddGraph("COM_CHILD", ChildGraphId, Script("COM_CHILD", "", "HEALTH", ""));
        var graph = AddGraph("COM_SPAWN", SpawnGraphId, Script("COM_SPAWN", "COM_CHILD", "CRATE", ""));
        return AddObject("SPAWNER", SpawnerId, spawner => new GameObjectData(spawner)
        {
            BehaviourSlots = [graph.URI],
            BehaviourPack = "SendUserMessage({}, {object = SHELL}, 0, 0);\n",
            ReferencesResources = listsResources
        });
    }

    private (ITwinItemFactory Factory, ITwinSection Root) NewChunk()
    {
        var factory = new PS2ItemFactory { GlobalPackage = Project.GlobalPackagePS2, ChunkPath = "levels/test" };
        return (factory, factory.GenerateRM());
    }

    private static ITwinSection Section(ITwinSection root, int id) => root.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>((UInt32)id);

    private static List<UInt32> Ids(ITwinSection section) => Enumerable.Range(0, section.GetItemsAmount()).Select(i => section.GetItem(i).GetID()).ToList();

    [Fact]
    public void TheObjectsAnObjectsScriptsNameComeIntoTheChunkWithWhatTheyReferTo()
    {
        var spawner = AddSpawner(listsResources: true);
        var (factory, root) = NewChunk();
        var objects = Section(root, Constants.CODE_GAME_OBJECTS_SECTION);

        spawner.ResolveChunkResources(factory, objects);

        // CRATE's own slot comes in with it, and the spawner lists every one after what its slots bring, then itself like the game's (it had
        // the graph's objects in its list without putting them into the chunk)
        Assert.Equal([HealthId, NestedId, CrateId, ShellId, SpawnerId], Ids(objects));
        Assert.Equal(new UInt16[] { (UInt16)ShellId, (UInt16)CrateId, (UInt16)HealthId, (UInt16)NestedId, (UInt16)SpawnerId },
            objects.GetItem<ITwinObject>(SpawnerId).RefObjects);
        var behaviours = Section(root, Constants.CODE_BEHAVIOURS_SECTION);
        Assert.Equal([SpawnGraphId, ChildGraphId], Ids(behaviours));
        Assert.Equal(new UInt16[] { (UInt16)SpawnGraphId, (UInt16)ChildGraphId }, objects.GetItem<ITwinObject>(SpawnerId).RefBehaviours);
    }

    // A startup object's copy in a level lists nothing and brings no behaviours, but the objects its scripts name are in the chunk
    [Fact]
    public void ACopyOfAStartupObjectBringsTheObjectsItsScriptsNameAlone()
    {
        var spawner = AddSpawner(listsResources: false);
        var (factory, root) = NewChunk();
        var objects = Section(root, Constants.CODE_GAME_OBJECTS_SECTION);

        spawner.ResolveChunkResources(factory, objects);

        Assert.Equal([ShellId, NestedId, CrateId, HealthId, SpawnerId], Ids(objects));
        Assert.Empty(objects.GetItem<ITwinObject>(SpawnerId).RefObjects);
        Assert.Empty(Ids(Section(root, Constants.CODE_BEHAVIOURS_SECTION)));
    }

    // A command sequence's commands name objects too, which come in with the object whose slot runs it
    [Fact]
    public void TheObjectsACommandSequenceNamesComeIntoTheChunk()
    {
        var shell = AddObject("SHELL", ShellId);
        var library = _project.Add(new BehaviourCommandsSequence(), "Library", 0x30, Project.Ps2Package);
        // An object's slot runs one of its packs through the pack's alias
        library.BehaviourGraphLinks[570] = new LabURI($"{Project.Ps2Package.URI}/{nameof(BehaviourGraph)}/570/{library.ID}");
        _project.AssetManager.TryAddAsset(library.BehaviourGraphLinks[570], library);
        library.SetData(new BehaviourCommandsSequenceData(library)
        {
            Code = "[InstanceType(Pickup)]\n[GlobalIndex(5)]\nlibrary L {\n   behaviour PUP_STATE_IDLE {\n      SendUserMessage({}, {object = SHELL}, 0, 0);\n   }\n   SendUserMessage({}, {}, 0, 0);\n}\n"
        });
        library.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        var pickup = AddObject("PICKUP", 0x41, data => new GameObjectData(data) { BehaviourSlots = [library.BehaviourGraphLinks[570]] });
        var (factory, root) = NewChunk();
        var objects = Section(root, Constants.CODE_GAME_OBJECTS_SECTION);

        pickup.ResolveChunkResources(factory, objects);

        Assert.True(objects.ContainsItem(shell.ID));
        Assert.Equal(new UInt16[] { (UInt16)ShellId, 0x41 }, objects.GetItem<ITwinObject>(0x41).RefObjects);
    }

    // A template's graphs bring the graphs they run and the objects their scripts name, its object isn't brought twice
    [Fact]
    public void ATemplatesGraphsBringWhatTheyRunAndName()
    {
        var nested = AddObject("NESTED", NestedId);
        AddObject("CRATE", CrateId, crate => new GameObjectData(crate) { ObjectSlots = [nested.URI] });
        AddObject("HEALTH", HealthId);
        AddGraph("COM_CHILD", ChildGraphId, Script("COM_CHILD", "", "HEALTH", ""));
        var crateGraph = AddGraph("COM_CRATE", 0x29,
            "[StartFrom(S)]\n" +
            "[Priority(50)]\n" +
            "behaviour COM_CRATE {\n" +
            "   starter {\n" +
            "      assigner = {\n" +
            "         AssignType = ME;\n" +
            "         AssignLocality = ANYWHERE;\n" +
            "         AssignStatus = ANYSTATE;\n" +
            "         AssignPreference = ANYHOW;\n" +
            "      }\n" +
            "   }\n" +
            "   state S(COM_CHILD) {\n" +
            "      if FocusActorEquals(CRATE) > 0.5 {\n" +
            "         execute S;\n" +
            "      }\n" +
            "   }\n" +
            "}\n");
        var basic = AddObject("BASICCRATE", 0x3);
        var template = _project.Add(new InstanceTemplate { Chunk = "levels/test", LayoutID = 0 }, "BASICCRATE", 0x1, Project.Ps2Package);
        template.SetData(new InstanceTemplateData(template) { TemplateName = "BASICCRATE", ObjectId = basic.URI, BehaviourStarters = [crateGraph.URI] });
        template.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        var (factory, root) = NewChunk();

        template.ResolveChunkResources(factory, root);

        Assert.Equal([0x3, NestedId, CrateId, HealthId], Ids(Section(root, Constants.CODE_GAME_OBJECTS_SECTION)));
        // The starter and its graph, then the graph it runs
        Assert.Equal([0x29, 0x28, ChildGraphId], Ids(Section(root, Constants.CODE_BEHAVIOURS_SECTION)));
    }

    // A name is written as what the build gives its asset, an object's ID in the 15 bits the game reads, a child its graph's; an object past
    // them can't be written
    [Fact]
    public void ANameIsWrittenAsWhatTheBuildGivesItsAsset()
    {
        var spawner = AddSpawner(listsResources: true);
        var (factory, root) = NewChunk();

        spawner.ResolveChunkResources(factory, Section(root, Constants.CODE_GAME_OBJECTS_SECTION));

        var graph = Section(root, Constants.CODE_BEHAVIOURS_SECTION).GetItem<ITwinBehaviourGraph>(SpawnGraphId);
        var written = AgentLabDecompiler.Decompile(graph, new DefaultGraphResolver(new DefaultStarterResolver(null, null)));
        Assert.Contains($"state State_0({ChildGraphId}) {{", written);
        Assert.Contains($"if FocusActorEquals({CrateId}) > 0.5 {{", written);

        AddObject("FAR", 0x8012);
        var far = AddGraph("COM_FAR", 0x25, Script("COM_FAR", "", "0", "         SendUserMessage({}, {object = FAR}, 0, 0);\n"));
        var farSpawner = AddObject("FARSPAWNER", 0x42, data => new GameObjectData(data) { BehaviourSlots = [far.URI] });
        var (farFactory, farRoot) = NewChunk();
        var refused = Assert.Throws<InvalidOperationException>(() => farSpawner.ResolveChunkResources(farFactory, Section(farRoot, Constants.CODE_GAME_OBJECTS_SECTION)));
        Assert.StartsWith("COM_FAR's script doesn't compile:", refused.Message);
        Assert.Contains("0x8012", refused.Message);
    }

    // The chunks of a build share a script's compile, and a chunk reusing another's depends on what it names all the same
    [Fact]
    public void AChunkReusingAnotherChunksCompileDependsOnWhatTheScriptNames()
    {
        var health = AddObject("HEALTH", HealthId);
        var child = AddGraph("COM_CHILD", ChildGraphId, Script("COM_CHILD", "", "0", ""));
        var graph = AddGraph("COM_SPAWN", SpawnGraphId, Script("COM_SPAWN", "COM_CHILD", "HEALTH", ""));
        var build = new PS2ItemFactory { GlobalPackage = Project.GlobalPackagePS2 };

        List<IAsset> ReadFor(ITwinItemFactory chunk)
        {
            var accessed = new ConcurrentDictionary<IAsset, byte>();
            using (_project.AssetManager.RecordAccessedAssets(accessed))
            using (new AssetDataScope())
            {
                ((IAsset)graph).GetData<BehaviourGraphData>().GetReferences(chunk);
            }

            return accessed.Keys.ToList();
        }

        var first = ReadFor(build.ForChunk());
        var second = ReadFor(build.ForChunk());

        Assert.Single(build.CompiledBehaviours);
        Assert.Contains(health, first);
        Assert.Contains(child, first);
        Assert.Contains(health, second);
        Assert.Contains(child, second);
    }

    // Which of the chunks were built and not kept as the last build left them
    private List<string> Build(params LevelChunk[] chunks)
    {
        var kept = new ConcurrentQueue<string>();
        void Listen(string line, Log.LogType type)
        {
            foreach (var chunk in chunks.Where(chunk => line.EndsWith($"{chunk.Alias} didn't change since the last build, keeping it", StringComparison.Ordinal)))
            {
                kept.Enqueue(chunk.Alias);
            }
        }

        Log.LineWritten += Listen;
        try
        {
            foreach (var chunk in chunks)
            {
                Project.PackChunk(chunk.URI);
            }
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        return chunks.Select(chunk => chunk.Alias).Except(kept).ToList();
    }

    // A level whose object's graph plays the default particle system and sets the surface, the default chunk's
    private (LevelChunk Beach, DefaultParticles Defaults, CollisionSurface Water, BehaviourGraph Graph) MakeLevel(string system, string surface)
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (_, levels) = chunks.Make("beach");
        var beach = levels["beach"];
        var defaults = _project.Add(new DefaultParticles { Chunk = "startup/default" }, "Default Particles", Constants.LEVEL_PARTICLES_ITEM, Project.GlobalPackagePS2);
        var data = new DefaultParticleData(defaults);
        data.ParticleSystems.AddRange(new[] { "RING", "SPARKS", "FLASH" }.Select(name => new ParticleSystem { Name = name }));
        defaults.SetData(data);
        var water = _project.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_WATER_1", 1, Project.GlobalPackagePS2);
        water.SetData(new CollisionSurfaceData(water));
        var graph = AddGraph("COM_SPARKLE", 0x31, Script("COM_SPARKLE", "", "0",
            $"         DoParticle({{system = {system}}}, {{}}, 0.0, 0.0, 0.0, 0.0);\n" +
            $"         SetSurface({{surface = {surface}}});\n"));
        var sparkler = AddObject("SPARKLER", 0x60, data => new GameObjectData(data) { BehaviourSlots = [graph.URI] });
        var instance = _project.Add(new ObjectInstance { Chunk = beach.AdditionalPath, LayoutID = 0 }, "Instance 0", 0, Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = sparkler.URI });
        beach.ChunkResources.Add(instance.URI);
        chunks.Saved();
        return (beach, defaults, water, graph);
    }

    // What the beach's file has of the graph, written with numbers
    private string WrittenGraph(LevelChunk beach)
    {
        var rm2 = TestChunks.Read<PS2AnyTwinsanityRM2>(Path.Combine(Project.ProjectPath, "build", "archives", "Levels", "earth", "beach.rm2"));
        var graph = rm2.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>(Constants.CODE_BEHAVIOURS_SECTION).GetItem<ITwinBehaviourGraph>(0x31);
        return AgentLabDecompiler.Decompile(graph, new DefaultGraphResolver(new DefaultStarterResolver(null, null)));
    }

    private void Change(DefaultParticles defaults, Action<DefaultParticleData> change)
    {
        change(((IAsset)defaults).GetData<DefaultParticleData>());
        defaults.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
    }

    // A chunk depends on the index of a default system its scripts name, not on the system: moved, the chunk is built again with its new
    // index; recoloured, it's kept; renamed away, the script names nothing and the chunk can't be built
    [Fact]
    public void AChunkIsBuiltAgainOnceADefaultSystemItsScriptsNameMovesAndKeptWhenItsRecoloured()
    {
        var (beach, defaults, _, _) = MakeLevel("SPARKS", "SURF_WATER_1");

        Assert.Equal(["beach"], Build(beach));
        Assert.Contains("DoParticle({system = 1}", WrittenGraph(beach));
        Assert.Empty(Build(beach));

        Change(defaults, data => (data.ParticleSystems[1], data.ParticleSystems[2]) = (data.ParticleSystems[2], data.ParticleSystems[1]));
        Assert.Equal(["beach"], Build(beach));
        Assert.Contains("DoParticle({system = 2}", WrittenGraph(beach));
        Assert.Empty(Build(beach));

        Change(defaults, data => data.ParticleSystems[2].ColorGradients[0] = new Vector4(1, 0, 0, 1));
        Assert.Empty(Build(beach));

        Change(defaults, data => data.ParticleSystems[2].Name = "SPARKLES");
        var refused = Assert.ThrowsAny<Exception>(() => Build(beach));
        Assert.Contains("SPARKS", refused.ToString());
    }

    // What a chunk's scripts name of collision surfaces and default particle systems is kept by its value: up to date while the surface
    // has the ID and the system's name the index it had (a surface's data changes the chunk's file through its collision, which reads
    // every surface)
    [Fact]
    public void TheSurfacesAndDefaultSystemsAChunksScriptsNameAreKeptByTheirValues()
    {
        var (_, defaults, water, graph) = MakeLevel("SPARKS", "SURF_WATER_1");
        var factory = new PS2ItemFactory { GlobalPackage = Project.GlobalPackagePS2 }.ForChunk();
        using (new AssetDataScope())
        {
            ((IAsset)graph).GetData<BehaviourGraphData>().GetReferences(factory);
        }

        var surfaceKey = $"{ScriptReferences.SurfaceKeyPrefix}{water.URI}";
        var particleKey = $"{ScriptReferences.ParticleKeyPrefix}{defaults.URI}:SPARKS";
        Assert.Equal(new Dictionary<string, string> { [particleKey] = "1", [surfaceKey] = "1" }, factory.Resolution.ReferenceValues());

        const string key = "chunk:beach";
        var output = Path.Combine(Project.ProjectPath, "build", "beach.rm2");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, "built");
        var cache = BuildCache.Load(Project.ProjectPath, _project.AssetManager);
        ScriptReferences.TrackValues(cache);
        cache.Record(key, [], [output], values: factory.Resolution.ReferenceValues());
        Assert.True(cache.IsUpToDate(key, [output]));

        Change(defaults, data => data.ParticleSystems[1].GenRate = 5);
        Assert.True(cache.IsUpToDate(key, [output]));
        Change(defaults, data => (data.ParticleSystems[1], data.ParticleSystems[2]) = (data.ParticleSystems[2], data.ParticleSystems[1]));
        Assert.False(cache.IsUpToDate(key, [output]));
        Change(defaults, data => (data.ParticleSystems[1], data.ParticleSystems[2]) = (data.ParticleSystems[2], data.ParticleSystems[1]));
        Assert.True(cache.IsUpToDate(key, [output]));
        // Repeated, a name compiles to nothing
        Change(defaults, data => data.ParticleSystems[0].Name = "SPARKS");
        Assert.False(cache.IsUpToDate(key, [output]));
        Change(defaults, data => data.ParticleSystems[0].Name = "RING");

        water.ID = 2;
        Assert.False(cache.IsUpToDate(key, [output]));
        water.ID = 1;
        Assert.True(cache.IsUpToDate(key, [output]));
        _project.AssetManager.RemoveAsset(water);
        Assert.False(cache.IsUpToDate(key, [output]));
    }
}
