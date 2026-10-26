using System.Collections.Concurrent;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Blueprints;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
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

// What scripts name goes into the chunk they're built into (Q35's R7): the objects an object's graphs, command sequences and commands make
// instances of (the definitions' spawns) with what those refer to, the graphs a graph runs, a template's graphs' too; the objects they only
// compare stay out. A name is written as what the build gives its asset, and a chunk is kept while the objects its scripts compare, the
// collision surfaces and default particle systems they name have the values it was built with
[Collection(ProjectCollection.Name)]
public sealed class ScriptReferenceBuildTests : IDisposable
{
    private const UInt32 CrateId = 0x12;
    private const UInt32 NestedId = 0x13;
    private const UInt32 ShellId = 0x14;
    private const UInt32 HealthId = 0x15;
    private const UInt32 FilteredId = 0x16;
    private const UInt32 SpawnerId = 0x40;
    private const UInt32 SpawnGraphId = 0x21;
    private const UInt32 ChildGraphId = 0x23;

    private readonly TestProject _project = new();
    private GameObject? _filtered;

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

    private BehaviourGraph AddGraph(string name, UInt32 id, string script, Package? package = null)
    {
        var graph = _project.Add(new BehaviourGraph(), name, id, package ?? Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script });
        // Building lets go of the data of what it resolved and reads it again when it needs it
        graph.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        return graph;
    }

    private GameObject AddObject(string name, UInt32 id, Func<GameObject, GameObjectData>? data = null, Package? package = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package ?? Project.Ps2Package);
        gameObject.SetData(data?.Invoke(gameObject) ?? new GameObjectData(gameObject));
        gameObject.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        return gameObject;
    }

    private Package AddPackage(string name, params Package[] dependencies)
    {
        var package = new Package(name);
        foreach (var dependency in dependencies)
        {
            package.AddDependency(dependency.URI);
        }

        package.RegenerateUri();
        _project.AssetManager.AddAsset(package);
        package.Serialize();
        return package;
    }

    // CRATE and HEALTH made by the spawner's graph and the graph it runs, SHELL shot by its commands; FILTERED only compared, by the graphs'
    // conditions and the commands' message; CRATE's slot has NESTED
    private GameObject AddSpawner(bool listsResources)
    {
        var nested = AddObject("NESTED", NestedId);
        AddObject("CRATE", CrateId, crate => new GameObjectData(crate) { ObjectSlots = [nested.URI] });
        AddObject("SHELL", ShellId);
        AddObject("HEALTH", HealthId);
        _filtered = AddObject("FILTERED", FilteredId);
        AddGraph("COM_CHILD", ChildGraphId, Script("COM_CHILD", "", "FILTERED", "         CreateCrateContents({first = HEALTH}, {});\n"));
        var graph = AddGraph("COM_SPAWN", SpawnGraphId, Script("COM_SPAWN", "COM_CHILD", "FILTERED", "         CreateCrateContents({first = CRATE}, {});\n"));
        return AddObject("SPAWNER", SpawnerId, spawner => new GameObjectData(spawner)
        {
            BehaviourSlots = [graph.URI],
            BehaviourPack = "Shoot(0.0, 0.0, 0.0, 1.0, {id = SHELL}, {}, 0.0);\nSendUserMessage({}, {object = FILTERED}, 0, 0);\n",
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
    public void TheObjectsAnObjectsScriptsMakeComeIntoTheChunkWithWhatTheyReferTo()
    {
        var spawner = AddSpawner(listsResources: true);
        var (factory, root) = NewChunk();
        var objects = Section(root, Constants.CODE_GAME_OBJECTS_SECTION);

        spawner.ResolveChunkResources(factory, objects);

        // CRATE's own slot comes in with it, and the spawner lists every one after what its slots bring, then itself like the game's (it had
        // the graph's objects in its list without putting them into the chunk); what the scripts only compare stays out
        Assert.Equal([HealthId, NestedId, CrateId, ShellId, SpawnerId], Ids(objects));
        Assert.Equal(new UInt16[] { (UInt16)ShellId, (UInt16)CrateId, (UInt16)HealthId, (UInt16)NestedId, (UInt16)SpawnerId },
            objects.GetItem<ITwinObject>(SpawnerId).RefObjects);
        var behaviours = Section(root, Constants.CODE_BEHAVIOURS_SECTION);
        Assert.Equal([SpawnGraphId, ChildGraphId], Ids(behaviours));
        Assert.Equal(new UInt16[] { (UInt16)SpawnGraphId, (UInt16)ChildGraphId }, objects.GetItem<ITwinObject>(SpawnerId).RefBehaviours);
        Assert.Equal(new Dictionary<string, string> { [$"{ScriptReferences.ObjectKeyPrefix}{_filtered!.URI}"] = FilteredId.ToString() },
            factory.Resolution.ReferenceValues());
    }

    // A startup object's copy in a level lists nothing and brings no behaviours, but the objects its scripts make are in the chunk
    [Fact]
    public void ACopyOfAStartupObjectBringsTheObjectsItsScriptsMakeAlone()
    {
        var spawner = AddSpawner(listsResources: false);
        var (factory, root) = NewChunk();
        var objects = Section(root, Constants.CODE_GAME_OBJECTS_SECTION);

        spawner.ResolveChunkResources(factory, objects);

        Assert.Equal([ShellId, NestedId, CrateId, HealthId, SpawnerId], Ids(objects));
        Assert.Empty(objects.GetItem<ITwinObject>(SpawnerId).RefObjects);
        Assert.Empty(Ids(Section(root, Constants.CODE_BEHAVIOURS_SECTION)));
    }

    // A package of the user's: the object its graph makes comes into the chunk with the graph's object, the one the graph compares stays out
    // and the chunk keeps its ID
    [Fact]
    public void AUserPackagesObjectAScriptMakesComesInAndOneItComparesDoesnt()
    {
        var mod = AddPackage("Mod", Project.Ps2Package);
        AddObject("MODCRATE", 0x70, package: mod);
        var compared = AddObject("MODFILTER", 0x71, package: mod);
        var graph = AddGraph("COM_MOD", 0x35, Script("COM_MOD", "", "MODFILTER", "         SpawnResidentAgent(0.0, 0.0, 0.0, 1.0, 0, {id = MODCRATE}, {}, {});\n"), mod);
        var spawner = AddObject("MODSPAWNER", 0x72, data => new GameObjectData(data) { BehaviourSlots = [graph.URI] }, mod);
        var (factory, root) = NewChunk();
        var objects = Section(root, Constants.CODE_GAME_OBJECTS_SECTION);

        spawner.ResolveChunkResources(factory, objects);

        Assert.Equal([0x70, 0x72], Ids(objects));
        Assert.Equal(new UInt16[] { 0x70, 0x72 }, objects.GetItem<ITwinObject>(0x72).RefObjects);
        Assert.Equal(new Dictionary<string, string> { [$"{ScriptReferences.ObjectKeyPrefix}{compared.URI}"] = "113" }, factory.Resolution.ReferenceValues());
    }

    // An object its slots have already isn't listed again when its scripts make it too
    [Fact]
    public void AnObjectsOwnSlotsKeepTheirPlaceInItsList()
    {
        var nested = AddObject("NESTED", NestedId);
        var crate = AddObject("CRATE", CrateId, data => new GameObjectData(data) { ObjectSlots = [nested.URI] });
        var health = AddObject("HEALTH", HealthId);
        var graph = AddGraph("COM_SPAWN", SpawnGraphId, Script("COM_SPAWN", "", "0", "         CreateCrateContents({first = CRATE, second = HEALTH}, {});\n"));
        var spawner = AddObject("SPAWNER", SpawnerId, data => new GameObjectData(data) { ObjectSlots = [crate.URI], BehaviourSlots = [graph.URI] });
        var (factory, root) = NewChunk();
        var objects = Section(root, Constants.CODE_GAME_OBJECTS_SECTION);

        spawner.ResolveChunkResources(factory, objects);

        Assert.Equal(new UInt16[] { (UInt16)CrateId, (UInt16)NestedId, (UInt16)HealthId, (UInt16)SpawnerId }, objects.GetItem<ITwinObject>(SpawnerId).RefObjects);
        Assert.True(objects.ContainsItem(health.ID));
    }

    // engine/agentlab.json's commands say where they make instances like the game's do: what's named there comes into the chunk, what's
    // named where they only compare doesn't
    [Fact]
    public void AnEngineCommandMakingInstancesBringsItsObjectIn()
    {
        var additions = Path.Combine(Project.ProjectPath, EngineFolder.FolderName, EngineFolder.AgentLabFile);
        Directory.CreateDirectory(Path.GetDirectoryName(additions)!);
        File.WriteAllText(additions, EngineAdditions);
        try
        {
            AddObject("MOONROCK", 0x17);
            var dust = AddObject("MOONDUST", 0x18);
            var graph = AddGraph("COM_MOON", 0x27, Script("COM_MOON", "", "0", "         SpawnMoonRock({object = MOONROCK, count = 2});\n         WaveAt(MOONDUST);\n"));
            var moon = AddObject("MOON", 0x43, data => new GameObjectData(data) { BehaviourSlots = [graph.URI] });
            var factory = new PS2ItemFactory
            {
                GlobalPackage = Project.GlobalPackagePS2, ChunkPath = "levels/test", ActionDefinitions = Project.AgentLab.DefinitionsFor(GamePlatform.PS2)
            };
            var objects = Section(factory.GenerateRM(), Constants.CODE_GAME_OBJECTS_SECTION);

            moon.ResolveChunkResources(factory, objects);

            Assert.Equal([0x17, 0x43], Ids(objects));
            Assert.Equal(new UInt16[] { 0x17, 0x43 }, objects.GetItem<ITwinObject>(0x43).RefObjects);
            Assert.Equal($"{ScriptReferences.ObjectKeyPrefix}{dust.URI}", Assert.Single(factory.Resolution.ReferenceValues()).Key);
        }
        finally
        {
            Project.AgentLab.Dispose();
        }
    }

    // A command making moon rocks and one waving at an object
    private const string EngineAdditions = """
        {
          "CommandMap": {
            "700": { "Name": "SpawnMoonRock", "Arguments": ["hex"], "ArgumentNames": ["what"],
                     "ArgumentFields": { "0": [ { "Name": "object", "Bit": 0, "Width": 16, "Type": "int", "Reference": { "Kind": "object", "None": "0xFFFF", "Spawns": true } },
                                                { "Name": "count", "Bit": 16, "Width": 16, "Type": "int" } ] },
                     "Description": "Moon rocks made" },
            "701": { "Name": "WaveAt", "Arguments": ["int32"], "ArgumentNames": ["object"], "ArgumentReferences": { "0": { "Kind": "object" } } }
          }
        }
        """;

    // A command sequence's commands make objects too, which come in with the object whose slot runs it
    [Fact]
    public void TheObjectsACommandSequenceMakesComeIntoTheChunk()
    {
        var shell = AddObject("SHELL", ShellId);
        var filtered = AddObject("FILTERED", FilteredId);
        var library = _project.Add(new BehaviourCommandsSequence(), "Library", 0x30, Project.Ps2Package);
        // An object's slot runs one of its packs through the pack's alias
        library.BehaviourGraphLinks[570] = new LabURI($"{Project.Ps2Package.URI}/{nameof(BehaviourGraph)}/570/{library.ID}");
        _project.AssetManager.TryAddAsset(library.BehaviourGraphLinks[570], library);
        library.SetData(new BehaviourCommandsSequenceData(library)
        {
            Code = "[InstanceType(Pickup)]\n[GlobalIndex(5)]\nlibrary L {\n   behaviour PUP_STATE_IDLE {\n      CreateCrateContents({first = SHELL}, {});\n" +
                   "      SendUserMessage({}, {object = FILTERED}, 0, 0);\n   }\n   SendUserMessage({}, {}, 0, 0);\n}\n"
        });
        library.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        var pickup = AddObject("PICKUP", 0x41, data => new GameObjectData(data) { BehaviourSlots = [library.BehaviourGraphLinks[570]] });
        var (factory, root) = NewChunk();
        var objects = Section(root, Constants.CODE_GAME_OBJECTS_SECTION);

        pickup.ResolveChunkResources(factory, objects);

        Assert.True(objects.ContainsItem(shell.ID));
        Assert.False(objects.ContainsItem(filtered.ID));
        Assert.Equal(new UInt16[] { (UInt16)ShellId, 0x41 }, objects.GetItem<ITwinObject>(0x41).RefObjects);
    }

    // A template's graphs bring the graphs they run and the objects their scripts make, its object isn't brought twice
    [Fact]
    public void ATemplatesGraphsBringWhatTheyRunAndMake()
    {
        var nested = AddObject("NESTED", NestedId);
        AddObject("CRATE", CrateId, crate => new GameObjectData(crate) { ObjectSlots = [nested.URI] });
        AddObject("HEALTH", HealthId);
        AddObject("FILTERED", FilteredId);
        AddGraph("COM_CHILD", ChildGraphId, Script("COM_CHILD", "", "FILTERED", "         CreateCrateContents({first = HEALTH}, {});\n"));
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
            "      if FocusActorEquals(FILTERED) > 0.5 {\n" +
            "         CreateCrateContents({first = CRATE}, {});\n" +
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
        Assert.Contains($"if FocusActorEquals({FilteredId}) > 0.5 {{", written);
        Assert.Contains($"CreateCrateContents({{first = {CrateId}}}, {{}});", written);

        AddObject("FAR", 0x8012);
        var far = AddGraph("COM_FAR", 0x25, Script("COM_FAR", "", "0", "         SendUserMessage({}, {object = FAR}, 0, 0);\n"));
        var farSpawner = AddObject("FARSPAWNER", 0x42, data => new GameObjectData(data) { BehaviourSlots = [far.URI] });
        var (farFactory, farRoot) = NewChunk();
        var refused = Assert.Throws<InvalidOperationException>(() => farSpawner.ResolveChunkResources(farFactory, Section(farRoot, Constants.CODE_GAME_OBJECTS_SECTION)));
        Assert.StartsWith("COM_FAR's script doesn't compile:", refused.Message);
        Assert.Contains("0x8012", refused.Message);
    }

    // The chunks of a build share a script's compile, and a chunk reusing another's depends on what it runs and makes all the same, on what
    // it compares by its ID
    [Fact]
    public void AChunkReusingAnotherChunksCompileDependsOnWhatTheScriptNames()
    {
        var health = AddObject("HEALTH", HealthId);
        var filtered = AddObject("FILTERED", FilteredId);
        var child = AddGraph("COM_CHILD", ChildGraphId, Script("COM_CHILD", "", "0", ""));
        var graph = AddGraph("COM_SPAWN", SpawnGraphId, Script("COM_SPAWN", "COM_CHILD", "FILTERED", "         CreateCrateContents({first = HEALTH}, {});\n"));
        var spawner = AddObject("SPAWNER", SpawnerId, data => new GameObjectData(data) { BehaviourSlots = [graph.URI] });
        var build = new PS2ItemFactory { GlobalPackage = Project.GlobalPackagePS2, ChunkPath = "levels/test" };

        (List<IAsset> Read, IReadOnlyDictionary<string, string> Values) BuildFor(ITwinItemFactory chunk)
        {
            var accessed = new ConcurrentDictionary<IAsset, byte>();
            using (_project.AssetManager.RecordAccessedAssets(accessed))
            using (new AssetDataScope())
            {
                spawner.ResolveChunkResources(chunk, Section(chunk.GenerateRM(), Constants.CODE_GAME_OBJECTS_SECTION));
            }

            return (accessed.Keys.ToList(), chunk.Resolution.ReferenceValues());
        }

        var first = BuildFor(build.ForChunk());
        var second = BuildFor(build.ForChunk());

        Assert.Equal(2, build.CompiledBehaviours.Count);
        var compared = new Dictionary<string, string> { [$"{ScriptReferences.ObjectKeyPrefix}{filtered.URI}"] = FilteredId.ToString() };
        foreach (var (read, values) in new[] { first, second })
        {
            Assert.Contains(health, read);
            Assert.Contains(child, read);
            Assert.DoesNotContain(filtered, read);
            Assert.Equal(compared, values);
        }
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

    // A level whose object's graph makes MADE and compares FILTERED
    private (LevelChunk Beach, GameObject Made, GameObject Filtered) MakeSpawningLevel()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (_, levels) = chunks.Make("beach");
        var beach = levels["beach"];
        var made = AddObject("MADE", 0x50);
        var filtered = AddObject("FILTERED", FilteredId);
        var graph = AddGraph("COM_WATCH", 0x33, Script("COM_WATCH", "", "FILTERED", "         CreateCrateContents({first = MADE}, {});\n"));
        var watcher = AddObject("WATCHER", 0x61, data => new GameObjectData(data) { BehaviourSlots = [graph.URI] });
        var instance = _project.Add(new ObjectInstance { Chunk = beach.AdditionalPath, LayoutID = 0 }, "Instance 0", 0, Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = watcher.URI });
        beach.ChunkResources.Add(instance.URI);
        chunks.Saved();
        return (beach, made, filtered);
    }

    private ITwinSection BuiltCode(string level = "beach")
    {
        var rm2 = TestChunks.Read<PS2AnyTwinsanityRM2>(Path.Combine(Project.ProjectPath, "build", "archives", "Levels", "earth", $"{level}.rm2"));
        return rm2.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION);
    }

    private ITwinSection BuiltObjects(string level) => BuiltCode(level).GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION);

    private ObjectInstance Place(LevelChunk chunk, GameObject gameObject)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = chunk.AdditionalPath, LayoutID = 0 }, "Instance 0", 0, Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = gameObject.URI });
        chunk.ChunkResources.Add(instance.URI);
        return instance;
    }

    // Made the way unpacking makes the game's assets (WriteRetail): written without being recorded as legacy mode's writes
    private GameObject GameObjectOfTheDisc(string name, UInt32 id, Func<GameObject, GameObjectData>? data = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, Project.Ps2Package);
        gameObject.SetData(data?.Invoke(gameObject) ?? new GameObjectData(gameObject));
        return gameObject;
    }

    private BehaviourGraph GraphOfTheDisc(string name, UInt32 id, string script)
    {
        var graph = _project.Add(new BehaviourGraph(), name, id, Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script });
        return graph;
    }

    // A level of the game where DOOR's graph makes LOCK, which the disc had DOOR in, and one the disc didn't have DOOR in, the game's packages
    // read-only from then on
    private (LevelChunk Beach, LevelChunk Cave, GameObject Door, GameObject Lock, BehaviourGraph Graph, ObjectInstance Instance) MakeDoorLevels()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (_, levels) = chunks.Make("beach", "cave");
        var (beach, cave) = (levels["beach"], levels["cave"]);
        var lockObject = GameObjectOfTheDisc("LOCK", 0x51);
        var graph = GraphOfTheDisc("COM_DOOR", 0x37, Script("COM_DOOR", "", "0", "         CreateCrateContents({first = LOCK}, {});\n"));
        var door = GameObjectOfTheDisc("DOOR", 0x62, data => new GameObjectData(data) { BehaviourSlots = [graph.URI] });
        var instance = Place(beach, door);
        Place(cave, door);
        beach.ItemVersions = [door.URI];
        _project.WriteRetail();
        Project.LegacyMode = false;
        return (beach, cave, door, lockObject, graph, instance);
    }

    private string CacheManifest => Path.Combine(Project.ProjectPath, "build", "cache", "manifest.ttcache");

    private string BeachFile => Path.Combine(Project.ProjectPath, "build", "archives", "Levels", "earth", "beach.rm2");

    // An object the disc had in a chunk makes what the game arranged for it there while the chunk with everything in it, the object and its
    // script are the game's as the disc had them: the build brings nothing in for it and adds nothing to its lists (the game's own objects
    // find what they make in the chunks loaded with them, or only make it where it's there). In a chunk the disc didn't have it in, and with
    // an override of the project's of it or its script, it brings in what it makes
    [Fact]
    public void WhatTheDiscsObjectsMakeStaysWhereTheGameArrangedIt()
    {
        var (beach, cave, door, lockObject, graph, _) = MakeDoorLevels();

        Assert.Equal(["beach", "cave"], Build(beach, cave));
        Assert.False(BuiltObjects("beach").ContainsItem(lockObject.ID));
        Assert.Equal(new UInt16[] { 0x62 }, BuiltObjects("beach").GetItem<ITwinObject>(0x62).RefObjects);
        Assert.True(BuiltObjects("cave").ContainsItem(lockObject.ID));
        Assert.Equal(new UInt16[] { 0x51, 0x62 }, BuiltObjects("cave").GetItem<ITwinObject>(0x62).RefObjects);

        // The door changed by an override of the project's, then put back
        var exitPoints = ((IAsset)door).GetData<GameObjectData>().ExitPointCount;
        ChangeData(door, data => data.ExitPointCount = (Byte)(exitPoints + 7));
        Assert.True(Project.Overrides.HasProjectOverride(door));
        Assert.Equal(["beach"], Build(beach));
        Assert.True(BuiltObjects("beach").ContainsItem(lockObject.ID));
        ChangeData(door, data => data.ExitPointCount = exitPoints);
        Assert.False(Project.Overrides.HasProjectOverride(door));
        Assert.Equal(["beach"], Build(beach));
        Assert.False(BuiltObjects("beach").ContainsItem(lockObject.ID));

        // Its script changed, an override's data file
        ((IAsset)graph).GetData<BehaviourGraphData>().Graph = Script("COM_DOOR", "", "0", "         CreateCrateContents({first = LOCK, second = LOCK}, {});\n");
        graph.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        Assert.NotNull(Project.Overrides.ProjectOverrideOf(graph)!.ReplacementPath);
        Assert.Equal(["beach"], Build(beach));
        Assert.True(BuiltObjects("beach").ContainsItem(lockObject.ID));
        Assert.Equal(new UInt16[] { 0x51, 0x62 }, BuiltObjects("beach").GetItem<ITwinObject>(0x62).RefObjects);
    }

    // A blueprint's layout changes nothing that's built: the project's override of a graph of the game with nothing but its .blab leaves what
    // the disc's objects make where the game arranged it, the build cache keeps the chunk (OverrideFile.GameHash) and the chunk built again
    // from nothing is the same file
    [Fact]
    public void ABlueprintsLayoutLeavesWhatTheGameArrangedAlone()
    {
        var (beach, _, _, lockObject, graph, _) = MakeDoorLevels();
        Assert.Equal(["beach"], Build(beach));
        var built = File.ReadAllBytes(BeachFile);

        var data = ((IAsset)graph).GetData<BehaviourGraphData>();
        data.Blueprint = BehaviourGraphData.LayoutOf(data.Graph);
        graph.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);

        var layout = Project.Overrides.ProjectOverrideOf(graph)!.Override;
        Assert.True(layout.Delta.IsEmpty);
        Assert.Null(layout.Data);
        Assert.Equal([BlueprintLayoutFile.Extension], layout.Sidecars.Keys);
        Assert.False(layout.ChangesWhatsBuilt);
        Assert.Empty(Build(beach));
        File.Delete(CacheManifest);
        Assert.Equal(["beach"], Build(beach));
        Assert.False(BuiltObjects("beach").ContainsItem(lockObject.ID));
        Assert.Equal(built, File.ReadAllBytes(BeachFile));
    }

    // In legacy mode the game's packages are written in place and what the disc had can't be told (a layout written there is recorded like a
    // script): nothing is where the game arranged it. The chunk's file keeps the mode it was built in, built again when it's switched
    [Fact]
    public void InLegacyModeWhatTheDiscsObjectsMakeComesIn()
    {
        var (beach, _, _, lockObject, graph, _) = MakeDoorLevels();
        Assert.Equal(["beach"], Build(beach));
        Assert.False(BuiltObjects("beach").ContainsItem(lockObject.ID));

        Project.LegacyMode = true;
        Assert.Equal(["beach"], Build(beach));
        Assert.True(BuiltObjects("beach").ContainsItem(lockObject.ID));
        Assert.Equal(new UInt16[] { 0x51, 0x62 }, BuiltObjects("beach").GetItem<ITwinObject>(0x62).RefObjects);
        var data = ((IAsset)graph).GetData<BehaviourGraphData>();
        data.Blueprint = BehaviourGraphData.LayoutOf(data.Graph);
        graph.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        Assert.Contains(graph.URI, LegacyWrites.Of(Project));
        Assert.Empty(Build(beach));

        Project.LegacyMode = false;
        Assert.Equal(["beach"], Build(beach));
        Assert.False(BuiltObjects("beach").ContainsItem(lockObject.ID));
    }

    // The chunk's own values of what it shares are its own, which the project's override of the chunk keeps: the door changed in the beach
    // alone brings in what it makes there, and so does anything in the beach changed (the door's instance moved)
    [Fact]
    public void AChunksOwnValuesAndWhatsInItCount()
    {
        var (beach, _, door, lockObject, _, instance) = MakeDoorLevels();
        Assert.Equal(["beach"], Build(beach));

        beach.Overrides = [new AssetOverride { Asset = door.URI, Values = { ["AssetData.ExitPointCount"] = 7 } }];
        beach.Serialize();
        Assert.True(Project.Overrides.HasProjectOverride(beach));
        Assert.False(Project.Overrides.HasProjectOverride(door));
        Assert.Equal(["beach"], Build(beach));
        Assert.Equal(7, BuiltObjects("beach").GetItem<ITwinObject>(0x62).ExitPointCount);
        Assert.True(BuiltObjects("beach").ContainsItem(lockObject.ID));
        Assert.Equal(new UInt16[] { 0x51, 0x62 }, BuiltObjects("beach").GetItem<ITwinObject>(0x62).RefObjects);

        beach.Overrides = [];
        beach.Serialize();
        Assert.False(Project.Overrides.HasProjectOverride(beach));
        Assert.Equal(["beach"], Build(beach));
        Assert.False(BuiltObjects("beach").ContainsItem(lockObject.ID));

        ((IAsset)instance).GetData<ObjectInstanceData>().Position = new Vector3(1, 2, 3);
        instance.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        Assert.True(Project.Overrides.HasProjectOverride(instance));
        Assert.Equal(["beach"], Build(beach));
        Assert.True(BuiltObjects("beach").ContainsItem(lockObject.ID));
    }

    // A template's graphs make what the game arranged for its object in the chunk the disc had it in, until the project changes the template:
    // its starters set to another of the game's graphs bring in what that one makes
    [Fact]
    public void ATemplatesChangedStartersBringWhatTheyMake()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var beach = chunks.Make("beach").Levels["beach"];
        var lockObject = GameObjectOfTheDisc("LOCK", 0x51);
        var gateLock = GameObjectOfTheDisc("GATELOCK", 0x52);
        var doorGraph = GraphOfTheDisc("COM_DOOR", 0x29, StarterScript("COM_DOOR", "LOCK"));
        var gateGraph = GraphOfTheDisc("COM_GATE", 0x2B, StarterScript("COM_GATE", "GATELOCK"));
        var door = GameObjectOfTheDisc("DOOR", 0x62);
        var template = _project.Add(new InstanceTemplate { Chunk = beach.AdditionalPath, LayoutID = 0 }, "DOOR", 0x1, Project.Ps2Package);
        template.SetData(new InstanceTemplateData(template) { TemplateName = "DOOR", ObjectId = door.URI, BehaviourStarters = [doorGraph.URI] });
        beach.ChunkResources.Add(template.URI);
        beach.ItemVersions = [door.URI];
        _project.WriteRetail();
        Project.LegacyMode = false;

        Assert.Equal(["beach"], Build(beach));
        Assert.False(BuiltObjects("beach").ContainsItem(lockObject.ID));
        Assert.False(BuiltObjects("beach").ContainsItem(gateLock.ID));

        ((IAsset)template).GetData<InstanceTemplateData>().BehaviourStarters = [gateGraph.URI];
        template.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        Assert.True(Project.Overrides.HasProjectOverride(template));
        Assert.Equal(["beach"], Build(beach));
        Assert.True(BuiltObjects("beach").ContainsItem(gateLock.ID));
        Assert.False(BuiltObjects("beach").ContainsItem(lockObject.ID));
    }

    // A graph with a starter whose one state makes the object
    private static string StarterScript(string name, string made) =>
        "[StartFrom(S)]\n" +
        "[Priority(50)]\n" +
        $"behaviour {name} {{\n" +
        "   starter {\n" +
        "      assigner = {\n" +
        "         AssignType = ME;\n" +
        "         AssignLocality = ANYWHERE;\n" +
        "         AssignStatus = ANYSTATE;\n" +
        "         AssignPreference = ANYHOW;\n" +
        "      }\n" +
        "   }\n" +
        "   state S() {\n" +
        "      if FocusActorEquals(0) > 0.5 {\n" +
        $"         CreateCrateContents({{first = {made}}}, {{}});\n" +
        "         execute S;\n" +
        "      }\n" +
        "   }\n" +
        "}\n";

    // What the beach's file has of the graph, written with numbers
    private string WrittenGraph(LevelChunk beach, UInt32 id = 0x31)
    {
        var graph = BuiltCode().GetItem<ITwinSection>(Constants.CODE_BEHAVIOURS_SECTION).GetItem<ITwinBehaviourGraph>(id);
        return AgentLabDecompiler.Decompile(graph, new DefaultGraphResolver(new DefaultStarterResolver(null, null)));
    }

    private void ChangeData(GameObject gameObject, Action<GameObjectData> change)
    {
        change(((IAsset)gameObject).GetData<GameObjectData>());
        gameObject.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
    }

    // A chunk depends on an object its scripts compare by its ID alone: its data changed, the chunk is kept; its ID changed, the chunk is
    // built again with it. An object they make is in the chunk, whose file changes with it
    [Fact]
    public void AChunkIsBuiltAgainOnceAnObjectItsScriptsCompareHasAnotherIdAndKeptWhenItsDataChanges()
    {
        var (beach, made, filtered) = MakeSpawningLevel();

        Assert.Equal(["beach"], Build(beach));
        var objects = BuiltCode().GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION);
        Assert.True(objects.ContainsItem(made.ID));
        Assert.False(objects.ContainsItem(filtered.ID));
        Assert.Empty(Build(beach));

        ChangeData(filtered, data => data.FloatProperties.Add(1.5f));
        Assert.Empty(Build(beach));

        filtered.ID = 0x17;
        Assert.Equal(["beach"], Build(beach));
        Assert.Contains("if FocusActorEquals(23) > 0.5 {", WrittenGraph(beach, 0x33));
        Assert.Empty(Build(beach));

        ChangeData(made, data => data.FloatProperties.Add(1.5f));
        Assert.Equal(["beach"], Build(beach));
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
