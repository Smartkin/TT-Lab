using GlmSharp;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Extensions;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;

namespace TT_Lab.Pc.Tests;

// What a build works out as it writes a value isn't what's stored: a level's own value, a mod's, changes one of two that go together. The package has what a
// build writes, the project stays as it is
[Collection(ProjectCollection.Name)]
public sealed class BuiltValueTests : IDisposable
{
    private readonly PackagedProject _project = new("beach", "hub");

    public void Dispose() => _project.Dispose();

    private LevelChunk Beach => _project.Levels["beach"];

    private static JToken Element<T>(PcPackage package, string level) where T : IAsset => package.Level(level)["Layouts"]![0]![typeof(T).Name]![0]!["Data"]!;

    [Fact]
    public void ALinksObjectMatrixIsItsChunkMatrixsInverse()
    {
        var links = Beach.ChunkResources.Select(_project.Test.AssetManager.GetAsset).OfType<ChunkLinks>().Single();
        var link = new ChunkLink { Path = _project.Levels["hub"].URI, ChunkMatrix = mat4.Identity.ToTwin() };
        link.ChunkMatrix.Column4 = new Vector4(10, 20, 30, 1);
        ((IAsset)links).GetData<ChunkLinksData>().Links.Add(link);
        var json = _project.Saved().Level("earth/beach")["ChunkLinks"]!["Data"]!["Links"]![0]!;
        Assert.Equal((-10f, -20f, -30f), ((float)json["ObjectMatrix"]!["Column4"]!["X"]!, (float)json["ObjectMatrix"]!["Column4"]!["Y"]!, (float)json["ObjectMatrix"]!["Column4"]!["Z"]!));
        Assert.Equal(0, ((IAsset)links).GetData<ChunkLinksData>().Links[0].ObjectMatrix.Column4.X);
    }

    // A hull's corners are moved, its planes are worked out for where they are
    [Fact]
    public void ALinksHullIsTheOneItsCornersMake()
    {
        var links = Beach.ChunkResources.Select(_project.Test.AssetManager.GetAsset).OfType<ChunkLinks>().Single();
        var moved = new ChunkLinkHull(TwinCollisionHull.CreateBox(new Vector4(-1, -1, -1, 1), new Vector4(1, 1, 1, 1)));
        moved.Placement.Column4 = new Vector4(100, 0, 0, 1);
        ((IAsset)links).GetData<ChunkLinksData>().Links.Add(new ChunkLink { Path = _project.Levels["hub"].URI, Hulls = [moved, new ChunkLinkHull()] });
        var hulls = _project.Saved().Level("earth/beach")["ChunkLinks"]!["Data"]!["Links"]![0]!["Hulls"]!;
        Assert.Equal([99f, 101f], hulls[0]!["Source"]!["Vertexes"]!.Select(vertex => (float)vertex["X"]!).Distinct().Order());
        Assert.Equal([-1f, 1f], hulls[1]!["Source"]!["Vertexes"]!.Select(vertex => (float)vertex["X"]!).Distinct().Order());
    }

    [Fact]
    public void ATriggersQuaternionIsOfItsAngles()
    {
        var trigger = _project.AddInstance<Trigger>(Beach, "Trigger 0", 0, asset => new TriggerData(asset) { Rotation = new Vector3(0, 90, 0), GameRotation = new Vector4(0, 0, 0, 1) });
        _project.AddInstance<Camera>(Beach, "Camera 0", 0, asset =>
        {
            var camera = new CameraData(asset);
            camera.Trigger.Rotation = new Vector3(0, 90, 0);
            camera.Trigger.GameRotation = new Vector4(0, 0, 0, 1);
            return camera;
        });
        var package = _project.Saved();
        foreach (var rotation in new[] { Element<Trigger>(package, "earth/beach")["GameRotation"]!, Element<Camera>(package, "earth/beach")["Trigger"]!["GameRotation"]! })
        {
            Assert.Equal(0.7071f, (float)rotation["Y"]!, 1e-3f);
            Assert.Equal(0.7071f, (float)rotation["W"]!, 1e-3f);
        }

        Assert.Equal(1, ((IAsset)trigger).GetData<TriggerData>().GameRotation!.W);
    }

    [Fact]
    public void ABossCamerasMatricesAreEachOthersInverse()
    {
        var boss = new BossCamera { ArenaToWorld = mat4.Identity.ToTwin(), WorldToArena = mat4.Identity.ToTwin() };
        _project.AddInstance<Camera>(Beach, "Camera 0", 0, asset => new CameraData(asset) { CameraPositioning = boss });
        _project.Save();
        Change("CameraPositioning", data => data["CameraPositioning"]!["ArenaToWorld"]!["Column4"]!["X"] = 25f);
        var json = Element<Camera>(_project.Make(), "earth/beach")["CameraPositioning"]!;
        Assert.Equal((25f, -25f), ((float)json["ArenaToWorld"]!["Column4"]!["X"]!, (float)json["WorldToArena"]!["Column4"]!["X"]!));
    }

    // Changes the data of the one asset of the beach's with the key, in the chunk's file
    private void Change(string key, Action<JObject> change)
    {
        var file = ((IAsset)Beach).MetadataFile;
        var json = JObject.Parse(File.ReadAllText(file));
        change(json.DescendantsAndSelf().OfType<JObject>().Single(data => data.ContainsKey(key)));
        using var writes = TT_Lab.Project.RetailWrites.AllowAll();
        File.WriteAllText(file, json.ToString());
        _project.Test.Reopen();
        _project.Test.Manager.BuildProjectTree(follows: false);
    }

    // The game reads every instance's second integer, and the first model slot of every instance's object
    [Fact]
    public void AnInstanceHasWhatTheGameReadsOfIt()
    {
        var crab = _project.AddObject("CRAB", 0x10, data => data.IntProperties = [3, 120]);
        var instance = _project.Place(Beach, crab);
        Assert.Empty(((IAsset)instance).GetData<ObjectInstanceData>().IntProperties);
        var package = _project.Saved();
        Assert.Equal([3, 120], Element<ObjectInstance>(package, "earth/beach")["IntProperties"]!.Values<int>());
        Assert.Equal(JTokenType.Null, package.Json("GameObject/CRAB.json")["ModelSlots"]!.Single()["Ogi"]!.Type);
        Assert.Empty(((IAsset)crab).GetData<GameObjectData>().ModelSlots);
    }
}
