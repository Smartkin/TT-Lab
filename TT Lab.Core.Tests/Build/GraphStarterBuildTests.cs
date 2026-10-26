using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Code.Object;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Mods;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Build;

// A graph's starter has the ID before the graph's but for two of the game's (AltEarth's 0xBFE of 0xBED, labext's 0xF6C of 0xF65), which the
// builds dropped: a graph of such a starter is built with it, its first assigner running the graph, and what names its starter names it
// (slots, trigger messages, an object's list, an instance's spawn script). An instance's spawn script and a template's graphs come in like an
// object's behaviours, with their starters, the graphs they run and what they make, but a level's instance or template leaves one of the
// default chunk there: no level of the game has the crates' outline its crates spawn with, docamok1 and docamok2 got it
[Collection(ProjectCollection.Name)]
public sealed class GraphStarterBuildTests : IDisposable
{
    private const UInt32 FurnitureId = 0x31;
    private const UInt32 FurnitureStarter = 0x3E;
    private const UInt32 SphereId = 0x61;

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    // A graph of a starter whose state runs the child and makes what the commands make
    private static string Script(string name, string child, string commands) =>
        $"behaviour {name} {{\n   starter {{\n      assigner = {{\n         AssignType = ME;\n      }}\n   }}\n   state S({child}) {{\n" +
        $"      if IsCollidable() > 0.5 {{\n{commands}         execute S;\n      }}\n   }}\n}}\n";

    private BehaviourGraph AddGraph(string name, UInt32 id, Package package, UInt32? starterId = null, string? script = null)
    {
        var graph = _project.Add(new BehaviourGraph { StarterId = starterId }, name, id, package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script ?? Script(name, "", "") });
        // Building lets go of the data of what it resolved and reads it again when it needs it
        graph.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        return graph;
    }

    private GameObject AddObject(string name, UInt32 id, Func<GameObject, GameObjectData> data, Package? package = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package ?? Project.Ps2Package);
        gameObject.SetData(data(gameObject));
        gameObject.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        return gameObject;
    }

    private ObjectInstance AddInstance(GameObject gameObject, BehaviourGraph spawnScript)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = "levels/test", LayoutID = 0 }, "Instance 0", 0, Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = gameObject.URI, SpawnScript = spawnScript.URI, IntProperties = [0, 255] });
        instance.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        return instance;
    }

    private (ITwinItemFactory Factory, ITwinSection Root) NewChunk(bool isDefault = false)
    {
        var factory = new PS2ItemFactory { GlobalPackage = Project.GlobalPackagePS2, ChunkPath = isDefault ? "startup/default" : "levels/test", IsDefaultResolution = isDefault };
        return (factory, isDefault ? factory.GenerateDefault() : factory.GenerateRM());
    }

    private static ITwinSection Code(ITwinSection root, int id) => root.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION).GetItem<ITwinSection>((UInt32)id);

    // The section's items' IDs in the order they're written
    private static List<UInt32> InOrder(ITwinSection section) => Enumerable.Range(0, section.GetItemsAmount()).Select(i => section.GetItem(i).GetID()).ToList();

    private static List<UInt32> Ids(ITwinSection section) => InOrder(section).Order().ToList();

    private static ITwinInstance BuiltInstance(ITwinSection root) => root.GetItem<ITwinSection>(0).GetItem<ITwinSection>(Constants.LAYOUT_INSTANCES_SECTION).GetItem<ITwinInstance>(0);

    private static byte[] Bytes(ITwinSerializable item)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        writer.Flush();
        return stream.ToArray();
    }

    [Fact]
    public void AStarterOfTheGamesOtherIdIsBuiltWithItAndNamedByIt()
    {
        var furniture = AddGraph("COM_FURNITURE", FurnitureId, Project.Ps2Package, FurnitureStarter);
        var sphere = AddObject("SPHERE", SphereId, data => new GameObjectData(data)
        {
            BehaviourSlots = [furniture.URI], TriggerBehaviours = [new ObjectTriggerBehaviourData { TriggerBehaviour = furniture.URI, MessageID = 5 }],
            FloatProperties = [1], IntProperties = [0, 255]
        });
        var instance = AddInstance(sphere, furniture);
        var (factory, root) = NewChunk();

        instance.ResolveChunkResources(factory, root);

        var behaviours = Code(root, Constants.CODE_BEHAVIOURS_SECTION);
        Assert.Equal([FurnitureId, FurnitureStarter], Ids(behaviours));
        // Its assigner runs the graph, the ID two past the starter's of every other starter
        Assert.Equal((Int32)FurnitureId + 1, behaviours.GetItem<TwinBehaviourStarter>(FurnitureStarter).Assigners[0].Behaviour);
        var built = Code(root, Constants.CODE_GAME_OBJECTS_SECTION).GetItem<ITwinObject>(SphereId);
        Assert.Equal(new UInt16[] { (UInt16)FurnitureStarter }, built.BehaviourSlots);
        Assert.Equal((UInt16)FurnitureStarter, built.TriggerBehaviours[0].Starter);
        Assert.Equal(new UInt16[] { (UInt16)FurnitureStarter, (UInt16)FurnitureId }, built.RefBehaviours);
        Assert.Equal((UInt16)FurnitureStarter, BuiltInstance(root).SpawnScriptId);

        // Built with another ID (a later layer's of an earlier one's), its starter has the one before it
        var keeper = new LayerAsset(null, "the game", furniture.URI, "COM_FURNITURE");
        using (new IdRemap([new GivenId("behaviour", GamePlatform.PS2, FurnitureId, 0x45, keeper, keeper)]).Use())
        {
            (factory, root) = NewChunk();
            instance.ResolveChunkResources(factory, root);
        }

        Assert.Equal([0x44, 0x45], Ids(Code(root, Constants.CODE_BEHAVIOURS_SECTION)));
        Assert.Equal(new UInt16[] { 0x44 }, Code(root, Constants.CODE_GAME_OBJECTS_SECTION).GetItem<ITwinObject>(SphereId).BehaviourSlots);
        Assert.Equal((UInt16)0x44, BuiltInstance(root).SpawnScriptId);
    }

    // The chunks of a build share a graph's compile and its starter: the compile gives the starter its ID and the graph it runs, and nothing
    // changes it once it's shared. Given them by every chunk putting it in, the game's starters of other IDs ran the graph two past their own
    // for a moment, which a chunk written meanwhile got
    [Fact]
    public void AStarterHasItsValuesFromTheCompileOnAndNothingChangesThem()
    {
        var furniture = AddGraph("COM_FURNITURE", FurnitureId, Project.Ps2Package, FurnitureStarter);
        var data = ((IAsset)furniture).GetData<BehaviourGraphData>();
        var build = new PS2ItemFactory { GlobalPackage = Project.GlobalPackagePS2 };

        var starter = data.GetCompiledBehaviour(build).Get<TwinBehaviourStarter>();

        Assert.Equal(FurnitureStarter, starter.GetID());
        var compiled = Bytes(starter);
        Assert.Equal((UInt16)FurnitureStarter, BitConverter.ToUInt16(compiled, 0));
        Assert.Equal((Int32)FurnitureId + 1, BitConverter.ToInt32(compiled, 8));

        // What a chunk putting it in did to it would show: a value it's given once it's shared stays
        starter.Assigners[0].Behaviour = 0x7777;
        foreach (var chunk in new[] { build.ForChunk(), build.ForChunk() })
        {
            var behaviours = Code(chunk.GenerateRM(), Constants.CODE_BEHAVIOURS_SECTION);
            data.AddStarter(chunk, behaviours);
            Assert.Same(starter, behaviours.GetItem<TwinBehaviourStarter>(FurnitureStarter));
        }

        Assert.Equal(0x7777, starter.Assigners[0].Behaviour);
        Assert.Equal(compiled[..8], Bytes(starter)[..8]);
    }

    // An instance's spawn script comes in like an object's behaviours: with its starter, which the instance names, the graph it runs and what
    // its script makes
    [Fact]
    public void AnInstancesSpawnScriptComesInWithItsStarterAndWhatItRunsAndMakes()
    {
        var made = AddObject("MADE", 0x52, data => new GameObjectData(data) { FloatProperties = [1], IntProperties = [0, 255] });
        AddGraph("COM_CHILD", 0x45, Project.Ps2Package, script: Script("COM_CHILD", "", "         CreateCrateContents({first = MADE}, {});\n"));
        var spawn = AddGraph("COM_SPAWN", 0x47, Project.Ps2Package, script: Script("COM_SPAWN", "COM_CHILD", ""));
        var holder = AddObject("HOLDER", 0x70, data => new GameObjectData(data) { FloatProperties = [1], IntProperties = [0, 255] });
        var instance = AddInstance(holder, spawn);
        var (factory, root) = NewChunk();

        instance.ResolveChunkResources(factory, root);

        // The graph and its starter, then the graph it runs, without its starter: the way a template's graphs come in
        Assert.Equal([0x47, 0x46, 0x45], InOrder(Code(root, Constants.CODE_BEHAVIOURS_SECTION)));
        Assert.Equal([made.ID, holder.ID], Ids(Code(root, Constants.CODE_GAME_OBJECTS_SECTION)));
        Assert.Equal((UInt16)0x46, BuiltInstance(root).SpawnScriptId);
    }

    // The game's crates spawn with the default chunk's outline (starter 0x28), which no level has of its own: a level's instance names it there
    [Fact]
    public void ALevelsInstanceRunsTheDefaultChunksSpawnScriptFromThere()
    {
        var outline = AddGraph("COM_GENERIC_CRATE_OUTLINE", 0x29, Project.GlobalPackagePS2);
        var crate = AddObject("IRONCRATE", 0xF, data => new GameObjectData(data) { FloatProperties = [1], IntProperties = [0, 255] });
        var instance = AddInstance(crate, outline);

        var (factory, root) = NewChunk();
        instance.ResolveChunkResources(factory, root);

        Assert.Empty(Ids(Code(root, Constants.CODE_BEHAVIOURS_SECTION)));
        Assert.Equal((UInt16)0x28, BuiltInstance(root).SpawnScriptId);

        // The default chunk's own instance has it in the chunk with its starter
        (factory, root) = NewChunk(isDefault: true);
        instance.ResolveChunkResources(factory, root);
        Assert.Equal([0x28, 0x29], Ids(Code(root, Constants.CODE_BEHAVIOURS_SECTION)));
    }

    // A level's template leaves a graph of the default chunk there too, it only brings what the graph makes: naming the crates' outline it
    // brought the outline and its starter into the level (only the default chunk has templates on the discs)
    [Fact]
    public void ALevelsTemplateLeavesTheDefaultChunksGraphsThere()
    {
        var health = AddObject("HEALTH", 0x52, data => new GameObjectData(data) { FloatProperties = [1], IntProperties = [0, 255] }, Project.GlobalPackagePS2);
        var outline = AddGraph("COM_GENERIC_CRATE_OUTLINE", 0x29, Project.GlobalPackagePS2,
            script: Script("COM_GENERIC_CRATE_OUTLINE", "", "         CreateCrateContents({first = HEALTH}, {});\n"));
        var crate = AddObject("IRONCRATE", 0xF, data => new GameObjectData(data) { FloatProperties = [1], IntProperties = [0, 255] });
        var template = _project.Add(new InstanceTemplate { Chunk = "levels/test", LayoutID = 0 }, "IRONCRATE", 0x1, Project.Ps2Package);
        template.SetData(new InstanceTemplateData(template) { TemplateName = "IRONCRATE", ObjectId = crate.URI, BehaviourStarters = [outline.URI] });
        template.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);

        var (factory, root) = NewChunk();
        template.ResolveChunkResources(factory, root);

        Assert.Empty(Ids(Code(root, Constants.CODE_BEHAVIOURS_SECTION)));
        Assert.Equal([crate.ID, health.ID], Ids(Code(root, Constants.CODE_GAME_OBJECTS_SECTION)));
        var built = root.GetItem<ITwinSection>(0).GetItem<ITwinSection>(Constants.LAYOUT_TEMPLATES_SECTION).GetItem<ITwinTemplate>(0x1);
        Assert.Equal(new UInt16[] { 0x28 }, built.BehaviourStarters);

        // The default chunk's own template has it in the chunk with its starter
        (factory, root) = NewChunk(isDefault: true);
        template.ResolveChunkResources(factory, root);
        Assert.Equal([0x28, 0x29], Ids(Code(root, Constants.CODE_BEHAVIOURS_SECTION)));
    }
}
