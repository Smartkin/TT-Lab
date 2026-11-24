using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Path = System.IO.Path;

namespace TT_Lab.Pc.Tests;

// The levels' files: what each uses of the package, its scenery's parts, and what's its own
[Collection(ProjectCollection.Name)]
public sealed class LevelTests : IDisposable
{
    private readonly PackagedProject _project = new("beach", "hub");

    public void Dispose() => _project.Dispose();

    private LevelChunk Beach => _project.Levels["beach"];

    private LevelChunk Hub => _project.Levels["hub"];

    private GameObject AddCrab()
    {
        var texture = _project.AddTexture("Shell", 0x1234, 0xFFFF0000);
        var ogi = _project.AddOgi("Crab Model", 0x5, _project.AddMaterial("Shell", 0x4321, texture.URI).URI);
        var graph = _project.AddGraph("COM_CRAB", 0x11);
        var sound = _project.AddSound<SoundEffect>("Splash", 0x30);
        return _project.AddObject("CRAB", 0x10, crab =>
        {
            crab.BehaviourSlots.Add(graph.URI);
            crab.SoundSlots.Add(sound.URI);
            crab.ModelSlots.Add(new ModelSlot { Ogi = ogi.URI });
        });
    }

    [Fact]
    public void ALevelsTableIsWhatItUsesByItsIds()
    {
        _project.Place(Beach, AddCrab());
        var package = _project.Saved();
        var level = package.Level("earth/beach");
        Assert.Equal(["ID", "Name", "Path", "Resources", "Scenery", "ChunkLinks", "Particles", "Layouts"], level.Properties().Select(property => property.Name));
        Assert.Equal(("beach", "earth/beach"), ((string?)level["Name"], (string?)level["Path"]));
        var table = (JObject)level["Resources"]!;
        Assert.Equal("GameObject/CRAB.json", (string?)table["Objects"]!["16"]);
        Assert.Equal("OGI/Crab Model.tlm", (string?)table["Models"]!["5"]);
        Assert.Equal("BehaviourGraph/COM_CRAB.bin", (string?)table["Behaviours"]!["17"]);
        Assert.Equal("BehaviourGraph/COM_CRAB.starter.bin", (string?)table["Starters"]!["16"]);
        Assert.Equal("SoundEffect/Splash.wav", (string?)table["Sounds"]!["48"]);
        Assert.Equal(["Material/Shell.json"], table["Materials"]!.Texts());
        Assert.Equal(["Texture/Shell.png"], table["Textures"]!.Texts());
        Assert.Equal("Collision/earth/beach.tlm", (string?)table["Collision"]);
        Assert.Equal(JTokenType.Null, table["DynamicScenery"]!.Type);
        Assert.Equal(JTokenType.Null, table["Skydome"]!.Type);

        // What another level uses isn't in this one's
        var hub = package.Table("earth/hub");
        Assert.Empty(hub["Objects"]!);
        Assert.Empty(hub["Textures"]!);
    }

    // The game finds elements by their places, what's made of their IDs, which a level that lost one has gaps in
    [Fact]
    public void ElementsHaveTheirPlacesAsTheirIdsAndLinkEachOtherByThem()
    {
        var crab = AddCrab();
        _project.Place(Beach, crab, "Instance 3", 3);
        var second = _project.Place(Beach, crab, "Instance 5", 5);
        var other = _project.Place(Beach, crab, "Instance 7", 7, layout: 1);
        _project.AddInstance<Trigger>(Beach, "Trigger 0", 0, asset => new TriggerData(asset) { Instances = [second.URI] });
        _project.AddInstance<Trigger>(Beach, "Trigger 1", 1, asset => new TriggerData(asset) { Instances = [other.URI] }, layout: 1);

        var layouts = _project.Saved().Level("earth/beach")["Layouts"]!;
        Assert.Equal([0, 1], layouts.Select(layout => (int)layout["Layout"]!));
        Assert.Equal([("Instance 3", 0), ("Instance 5", 1)], layouts[0]!["ObjectInstance"]!.Select(element => ((string)element["Name"]!, (int)element["ID"]!)));
        Assert.Equal("GameObject/CRAB.json", (string?)layouts[0]!["ObjectInstance"]![0]!["Data"]!["ObjectId"]);
        var link = layouts[0]!["Trigger"]![0]!["Data"]!["Instances"]!.Single();
        Assert.Equal((0, 1), ((int)link["Layout"]!, (int)link["ID"]!));
        link = layouts[1]!["Trigger"]![0]!["Data"]!["Instances"]!.Single();
        Assert.Equal((1, 0), ((int)link["Layout"]!, (int)link["ID"]!));
    }

    [Fact]
    public void AChunkLinkLeadsToItsLevelsFile()
    {
        var links = Beach.ChunkResources.Select(_project.Test.AssetManager.GetAsset).OfType<ChunkLinks>().Single();
        ((IAsset)links).GetData<ChunkLinksData>().Links.Add(new ChunkLink { Path = Hub.URI });
        var level = _project.Saved().Level("earth/beach");
        Assert.Equal("Levels/earth/hub.json", (string?)level["ChunkLinks"]!["Data"]!["Links"]![0]!["Path"]);
    }

    [Fact]
    public void TheDefaultChunkIsItsTableAlone()
    {
        var template = _project.Test.Add(new InstanceTemplate { Chunk = "startup/default", LayoutID = 0 }, "Crate_Check", 0, _project.Global);
        template.SetData(new InstanceTemplateData(template) { ObjectId = _project.AddObject("CRATE", 0x15, package: _project.Global).URI });
        var surface = _project.Test.Add(new CollisionSurface { Chunk = "startup/default", LayoutID = 7 }, "SURF_FLOOR", 0, _project.Global);
        surface.SetData(new CollisionSurfaceData(surface));
        // The game's code finds the default chunk's meshes by their IDs, the shapes it draws shadows with
        var mesh = _project.AddMesh("Circle", _project.AddMaterial("Shadow", 0x9, _project.AddTexture("Shadow", 0x8, 0xFF000000).URI).URI);
        mesh.ID = 3;
        _project.Default.ChunkResources.AddRange([template.URI, surface.URI, mesh.URI]);

        var package = _project.Saved();
        var level = package.Level("default");
        Assert.Equal(["ID", "Name", "Path", "Resources"], level.Properties().Select(property => property.Name));
        Assert.Equal("InstanceTemplate/Crate_Check.json", (string?)level["Resources"]!["Templates"]!["0"]);
        Assert.Equal("CollisionSurface/SURF_FLOOR.json", (string?)level["Resources"]!["CollisionSurfaces"]!["0"]);
        Assert.Equal("Mesh/Circle.tlm", (string?)level["Resources"]!["CodeMeshes"]!["3"]);
        Assert.Empty(level["Resources"]!["Meshes"]!);
        Assert.Equal(["Material/Shadow.json"], level["Resources"]!["Materials"]!.Texts());
        Assert.Equal([3u], package.Json(PcFormat.IndexEntry)["Entries"]!["Mesh/Circle.tlm"]!["IDs"]!.Values<uint>());
        Assert.Empty(package.Table("earth/beach")["CodeMeshes"]!);
    }

    // The game's default chunk has no elements. A project's can, and a build writes them
    [Fact]
    public void TheDefaultChunksElementsAreInItsFile()
    {
        var chunk = _project.Default;
        var position = _project.Test.Add(new Position { Chunk = chunk.AdditionalPath!, LayoutID = 0 }, "Position 0", 0, _project.Global);
        position.SetData(new PositionData(position));
        var crab = _project.AddObject("CRAB", 0x10, package: _project.Global);
        var instance = _project.Test.Add(new ObjectInstance { Chunk = chunk.AdditionalPath!, LayoutID = 0 }, "Instance 0", 0, _project.Global);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = crab.URI, Positions = [position.URI] });
        chunk.ChunkResources.AddRange([position.URI, instance.URI]);
        var package = _project.Saved();
        var element = package.Level("default")["Layouts"]![0]!["ObjectInstance"]![0]!;
        Assert.Equal("GameObject/CRAB.json", (string?)element["Data"]!["ObjectId"]);
        Assert.Equal((0, 0), ((int)element["Data"]!["Positions"]![0]!["Layout"]!, (int)element["Data"]!["Positions"]![0]!["ID"]!));
        Assert.DoesNotContain(package.Entries.Keys, path => path.Contains("Position") || path.Contains("Instance 0"));
        Assert.Empty(package.Table("default")["Other"]!);
    }

    [Fact]
    public void AnElementListedTwiceIsThereOnce()
    {
        var instance = _project.Place(Beach, _project.AddObject("CRAB", 0x10));
        Beach.ChunkResources.Add(instance.URI);
        Assert.Single(_project.Saved().Level("earth/beach")["Layouts"]![0]!["ObjectInstance"]!);
    }

    // The same sound in the languages it's spoken in: an entry each, one link
    [Fact]
    public void ASpokenSoundHasAPathPerLanguageAndOneLink()
    {
        var english = _project.AddSound<SoundEffectEN>("Hello", 0x40);
        _project.AddSound<SoundEffectFR>("Hello", 0x40);
        _project.Place(Beach, _project.AddObject("CRAB", 0x10, crab => crab.SoundSlots.Add(english.URI)));
        // The French one is in the chunk with the English one
        Beach.ItemVersions.AddRange(_project.Test.AssetManager.GetAssets().OfType<SoundEffectFR>().Select(sound => sound.URI));
        var package = _project.Saved();
        Assert.Equal(["SoundEffect/English/Hello.wav", "SoundEffect/French/Hello.wav"], package.Paths(PcKinds.SoundEffect));
        Assert.Equal(["SoundEffect/{language}/Hello.wav"], package.Json("GameObject/CRAB.json")["SoundSlots"]!.Texts());
        var sound = package.Table("earth/beach")["Sounds"]!["64"]!;
        Assert.Equal("SoundEffect/English/Hello.wav", (string?)sound["English"]);
        Assert.Equal("SoundEffect/French/Hello.wav", (string?)sound["French"]);
    }

    // The NTSC releases' only language has another name
    [Fact]
    public void ASpokenSoundIsInTheReleasesOwnLanguage()
    {
        var english = _project.AddSound<SoundEffectEN>("Hello", 0x40);
        _project.AddObject("CRAB", 0x10, crab => crab.SoundSlots.Add(english.URI));
        var package = _project.Saved(tables: new JObject { ["Languages"] = new JArray("American") });
        Assert.Equal(["SoundEffect/American/Hello.wav"], package.Paths(PcKinds.SoundEffect));
        Assert.Equal(["SoundEffect/{language}/Hello.wav"], package.Json("GameObject/CRAB.json")["SoundSlots"]!.Texts());
    }

    // A level with the made-up scenery of TestAssets: two meshes placed four times, a LOD of both, lights of every kind, a collision and a dynamic model
    private LevelChunk AddSceneryLevel(string path = "levels/test")
    {
        var scenery = _project.Assets.AddScenery();
        foreach (var surface in _project.Test.AssetManager.GetAssets().OfType<CollisionSurface>().Where(surface => !((IAsset)surface).IsLoaded).ToList())
        {
            surface.SetData(new CollisionSurfaceData(surface));
        }

        var chunk = _project.Test.Add(new LevelChunk { AdditionalPath = path }, path.Split('/')[^1], package: _project.Ps2);
        chunk.ChunkResources.Add(scenery.URI);
        return chunk;
    }

    [Fact]
    public void ASceneryIsItsPlacementsItsTreeAndItsLights()
    {
        AddSceneryLevel();
        var package = _project.Saved();
        var scenery = (JObject)package.Level("test")["Scenery"]!;
        Assert.Equal((3, 0x12, 2), ((int)scenery["Fog"]!, (int)scenery["UnusedByte"]!, (int)scenery["TreeDepth"]!));
        Assert.Equal([-100f, -20f, -100f], scenery["BoundsMin"]!.Values<float>());
        Assert.Equal([100f, 20f, 100f], scenery["BoundsMax"]!.Values<float>());
        var placements = (JArray)scenery["Placements"]!;
        Assert.Equal(5, placements.Count);
        // Rocks at 0, 1 and 4, the tree at 3, the LOD of both at 2
        var rock = (string)placements[0]["Mesh"]!;
        var tree = (string)placements[3]["Mesh"]!;
        Assert.NotEqual(rock, tree);
        Assert.Equal(rock, (string?)placements[1]["Mesh"]);
        Assert.Equal(rock, (string?)placements[4]["Mesh"]);
        Assert.Null(placements[2]["Mesh"]);
        Assert.Equal([rock, tree], placements[2]["Levels"]!.Texts());
        Assert.Equal("SquaredDistances", (string?)placements[2]["LodType"]);
        Assert.Equal((10, 300), ((int)placements[2]["MinDrawDistance"]!, (int)placements[2]["MaxDrawDistance"]!));
        Assert.Equal([50, 100, 200], placements[2]["SwitchDistances"]!.Values<int>());
        Assert.Equal(16, placements[0]["Matrix"]!.Count());
        Assert.Equal(8, placements[0]["BoundingBox"]!.Count());
        Assert.Equal([-75f, 0f, -75f, 1f], placements[1]["Matrix"]!.Values<float>().TakeLast(4));
        Assert.Equal(new[] { rock, tree }.Order(StringComparer.Ordinal), package.Table("test")["Meshes"]!.Texts());

        // The tree's nodes in the game's order, each with the placements that are in it
        var nodes = (JArray)scenery["Tree"]!;
        Assert.Equal("", (string?)nodes[0]["Path"]);
        Assert.Equal(Enumerable.Range(0, 5), nodes.SelectMany(node => node["Placements"]!.Values<int>()).Order());
        Assert.Contains(nodes, node => (string?)node["Path"] == "57" && node["Placements"]!.Values<int>().SequenceEqual([1]));
        Assert.Contains(nodes, node => (string?)node["Path"] == "02" && node["Placements"]!.Values<int>().SequenceEqual([3, 4]));
        Assert.All(nodes, node => Assert.Equal(4, node["BoundsCenter"]!.Count()));

        Assert.Equal([1, 1, 1, 1], new[] { "AmbientLights", "DirectionalLights", "PointLights", "SpotLights" }.Select(kind => scenery[kind]!.Count()));
        Assert.Equal(7.5f, (float)scenery["PointLights"]![0]!["Intensity"]!);
    }

    // A scenery's mesh is a model of its own, and the same one whichever levels place it
    [Fact]
    public void TheSameMeshOfTwoLevelsIsOneEntry()
    {
        AddSceneryLevel();
        var package = _project.Saved();
        var first = package.Table("test")["Meshes"]!.Texts().ToList();
        Assert.Equal(2, first.Count);

        // Another scenery placing the same meshes
        var copy = _project.Test.Add(new LevelChunk { AdditionalPath = "levels/copy" }, "copy", package: _project.Ps2);
        var scenery = _project.Test.AssetManager.GetAssets().OfType<Scenery>().Single(asset => asset.Chunk == "levels/test");
        var other = _project.Test.Add(new Scenery { Chunk = "levels/copy" }, "Scenery 0", package: _project.Ps2);
        using (RetailWrites.AllowAll())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(other.FullDataPath)!);
            File.Copy(scenery.FullDataPath, other.FullDataPath);
        }

        copy.ChunkResources.Add(other.URI);
        Save(other, copy);
        package = _project.Make();
        Assert.Empty(package.Problems);
        Assert.Equal(first, package.Table("copy")["Meshes"]!.Texts());
        Assert.Equal(first, package.Table("test")["Meshes"]!.Texts());
        Assert.Equal(first.Count, package.Paths(PcKinds.Mesh).Count(path => first.Contains(path)));
        var mesh = package.Model(first[0]!);
        Assert.Equal("Mesh", mesh.AssetType);
        Assert.Equal("Mesh", mesh.Json["asset"]!["name"]!.GetValue<string>());
        Assert.All(mesh.Materials, material => Assert.StartsWith("Material/", material!["uri"]!.GetValue<string>()));
    }

    // Written alone, their project's other assets stay as they're saved
    private static void Save(params IAsset[] assets)
    {
        using var writes = RetailWrites.AllowAll();
        foreach (var asset in assets)
        {
            asset.Serialize(SerializationFlags.SaveData);
        }
    }

    [Fact]
    public void ACollisionHasTheTreeTheGameFindsItsTrianglesBy()
    {
        AddSceneryLevel();
        var package = _project.Saved();
        var file = package.Model((string)package.Table("test")["Collision"]!);
        Assert.Equal("Collision", file.AssetType);
        var root = file.Root!;
        Assert.Equal(["CollisionSurface/Floor.json", "CollisionSurface/Wall.json"], Surfaces(root).Order(StringComparer.Ordinal));
        var tree = (JsonObject)root["tree"]!;
        var children = file.Read<int>(tree["first_child"]);
        var counts = file.Read<uint>(tree["group_count"]);
        var firsts = file.Read<uint>(tree["group_first"]);
        // Every triangle is in one of the leaves' runs
        Assert.Equal(8, counts.Sum(count => count));
        Assert.Equal(firsts.Zip(counts).SelectMany(run => Enumerable.Range((int)run.First, (int)run.Second)).Order(), Enumerable.Range(0, 8));
        Assert.Equal(8 * 3, file.Read<uint>(tree["triangles"]).Length);
        Assert.Equal(8, file.Read<uint>(tree["surfaces"]).Length);
        Assert.Equal(10 * 3, file.Read<float>(tree["vertexes"]).Length);
        Assert.Equal(children.Length * 3, file.Read<float>(tree["min"]).Length);
        Assert.Contains(children, child => child < 0);
    }

    private static IEnumerable<string> Surfaces(JsonObject node)
    {
        return (node["surfaces"] as JsonArray ?? []).Select(surface => surface!["surface"]!.GetValue<string>());
    }

    [Fact]
    public void ADynamicSceneryIsAModelOfTheLevels()
    {
        AddSceneryLevel();
        var package = _project.Saved();
        var path = (string)package.Table("test")["DynamicScenery"]!;
        Assert.Equal("DynamicScenery/test.tlm", path);
        var file = package.Model(path);
        Assert.Equal("DynamicScenery", file.AssetType);
        Assert.All(file.Materials, material => Assert.StartsWith("Material/", material!["uri"]!.GetValue<string>()));
        // What it's drawn with is in the level's lists
        Assert.Empty(file.Materials.Select(material => material!["uri"]!.GetValue<string>()).Except(package.Table("test")["Materials"]!.Texts().OfType<string>()));
    }

    [Fact]
    public void ALevelThatWouldntBuildIsAProblemAndTheOthersAreMade()
    {
        var graph = _project.AddGraph("COM_CRAB", 0x11);
        _project.Place(Beach, _project.AddObject("CRAB", 0x10, crab => crab.BehaviourSlots.Add(graph.URI)));
        _project.Save();
        using (RetailWrites.AllowAll())
        {
            File.WriteAllText(graph.FullDataPath, "this is no script");
        }

        var package = _project.Make();
        Assert.Contains(package.Problems, problem => problem.Contains("beach", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("earth/beach", package.Levels.Keys);
        Assert.Contains("earth/hub", package.Levels.Keys);
    }

    // The game finds levels by their paths, a build writes the first of one
    [Fact]
    public void OneLevelIsMadeOfEachPath()
    {
        var mod = new TestMod(_project.Test, "OtherBeach");
        LevelChunk other;
        using (RetailWrites.AllowAll())
        {
            other = _project.Chunks.MakeLevel("levels/earth/Beach", mod.Package());
        }

        var package = _project.Saved();
        Assert.Equal(Beach.URI.ToString(), package.Json(PcFormat.IndexEntry)["Levels"]!["earth/beach"]!["Uri"]);
        Assert.Equal(3, package.Levels.Count);
        Assert.Contains(package.Warnings, warning => warning.Contains(other.URI));
    }
}
