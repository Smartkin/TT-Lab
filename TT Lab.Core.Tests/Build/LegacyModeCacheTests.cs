using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Build;

// Legacy mode decides what a chunk's objects of the disc make only where the game's arrangement keeps something out (in legacy mode it all
// comes in): only those chunks' entries of the build cache keep the mode, ref:legacy, and switching it builds them alone again. Every
// chunk with an object of the disc kept it, and switching legacy mode on built 129 of the PAL version's 135 levels again for the 7 it changes
[Collection(ProjectCollection.Name)]
public sealed class LegacyModeCacheTests : IDisposable
{
    private static readonly DateTime LongAgo = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private static string Script(string name, string commands) => $"behaviour {name} {{\n   state S() {{\n      if IsCollidable() > 0.5 {{\n{commands}         execute S;\n      }}\n   }}\n}}\n";

    // Made the way unpacking makes the game's assets, written by WriteRetail
    private GameObject ObjectOfTheDisc(string name, UInt32 id, BehaviourGraph? graph = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, Project.Ps2Package);
        gameObject.SetData(new GameObjectData(gameObject) { BehaviourSlots = graph != null ? [graph.URI] : [] });
        return gameObject;
    }

    private BehaviourGraph GraphOfTheDisc(string name, UInt32 id, string commands)
    {
        var graph = _project.Add(new BehaviourGraph(), name, id, Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = Script(name, commands) });
        return graph;
    }

    private void Place(LevelChunk chunk, GameObject gameObject)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = chunk.AdditionalPath, LayoutID = 0 }, "Instance 0", 0, Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = gameObject.URI });
        chunk.ChunkResources.Add(instance.URI);
        chunk.ItemVersions = [gameObject.URI];
    }

    private string FileOf(LevelChunk chunk) => Path.Combine(Project.ProjectPath, "build", "archives", "Levels", "earth", $"{chunk.Alias}.rm2");

    // The chunks whose entry of the build cache keeps the legacy mode, with the mode kept
    private Dictionary<string, string> ChunksKeepingTheMode(params LevelChunk[] chunks)
    {
        var entries = (JObject)JObject.Parse(File.ReadAllText(Path.Combine(Project.ProjectPath, "build", "cache", "manifest.ttcache")))["Entries"]!;
        return chunks.Where(chunk => entries[$"chunk:{chunk.URI}"]!["Dependencies"]![ScriptChunkResources.LegacyModeKey] != null)
            .ToDictionary(chunk => chunk.Alias, chunk => (string)entries[$"chunk:{chunk.URI}"]!["Dependencies"]![ScriptChunkResources.LegacyModeKey]!);
    }

    [Fact]
    public void OnlyTheChunksWhereTheGamesArrangementKeepsSomethingOutKeepTheMode()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (_, levels) = chunks.Make("beach", "hub");
        var (beach, hub) = (levels["beach"], levels["hub"]);
        // The beach's door makes LOCK, which the beach doesn't have; the hub's statue makes nothing
        ObjectOfTheDisc("LOCK", 0x51);
        Place(beach, ObjectOfTheDisc("DOOR", 0x62, GraphOfTheDisc("COM_DOOR", 0x37, "         CreateCrateContents({first = LOCK}, {});\n")));
        Place(hub, ObjectOfTheDisc("STATUE", 0x63, GraphOfTheDisc("COM_STATUE", 0x39, "         SetObject({}, {});\n")));
        _project.WriteRetail();
        Project.LegacyMode = false;

        Project.PackChunk(beach.URI);
        Project.PackChunk(hub.URI);

        Assert.Equal(new Dictionary<string, string> { ["beach"] = ScriptChunkResources.LegacyModeValue(false) }, ChunksKeepingTheMode(beach, hub));
        Assert.False(TestChunks.Read<PS2AnyTwinsanityRM2>(FileOf(beach)).GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION)
            .GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION).ContainsItem(0x51));

        // The cache tells a file kept from one built again by its contents, not its time
        File.SetLastWriteTimeUtc(FileOf(beach), LongAgo);
        File.SetLastWriteTimeUtc(FileOf(hub), LongAgo);
        Project.LegacyMode = true;
        Project.PackChunk(beach.URI);
        Project.PackChunk(hub.URI);

        Assert.NotEqual(LongAgo, File.GetLastWriteTimeUtc(FileOf(beach)));
        Assert.Equal(LongAgo, File.GetLastWriteTimeUtc(FileOf(hub)));
        Assert.Equal(new Dictionary<string, string> { ["beach"] = ScriptChunkResources.LegacyModeValue(true) }, ChunksKeepingTheMode(beach, hub));
        Assert.True(TestChunks.Read<PS2AnyTwinsanityRM2>(FileOf(beach)).GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION)
            .GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION).ContainsItem(0x51));
    }
}
