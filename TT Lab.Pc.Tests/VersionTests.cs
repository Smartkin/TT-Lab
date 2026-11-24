using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.Pc.Tests;

// What's another thing in some levels: the game's IDs stand for different contents in different levels, a level has values of its own of what it shares.
// Every different content is an entry, every level's links and table lead to the ones it has, and what isn't different isn't a second entry
[Collection(ProjectCollection.Name)]
public sealed class VersionTests : IDisposable
{
    private readonly PackagedProject _project = new("beach", "hub", "pier");

    public void Dispose() => _project.Dispose();

    private LevelChunk Beach => _project.Levels["beach"];

    private LevelChunk Hub => _project.Levels["hub"];

    private LevelChunk Pier => _project.Levels["pier"];

    private (GameObject Crab, OGI Model, Material Material, Texture Texture) AddCrab()
    {
        var texture = _project.AddTexture("Shell", 0x1234, 0xFFFF0000);
        var material = _project.AddMaterial("Shell", 0x4321, texture.URI);
        var model = _project.AddOgi("Crab Model", 0x5, material.URI);
        var crab = _project.AddObject("CRAB", 0x10, data => data.ModelSlots.Add(new ModelSlot { Ogi = model.URI }));
        return (crab, model, material, texture);
    }

    // The textures of an ID are other pictures in other levels
    [Fact]
    public void TheAssetsOfOneIdAreEntriesOfTheirOwnAndEachLevelHasItsOwn()
    {
        foreach (var (level, name, color) in new[] { (Beach, "beach", 0xFFFFFF00), (Hub, "hub", 0xFFFFFFFF) })
        {
            var texture = _project.AddTexture("Texture DF14B867", 0xDF14B867, color, _project.Ps2, $"levels/earth/{name}");
            var material = _project.AddMaterial("Sand", 0x77, texture.URI, _project.Ps2, $"levels/earth/{name}");
            var model = _project.AddOgi($"Dune {name}", name == "beach" ? 0x60u : 0x61u, material.URI);
            _project.Place(level, _project.AddObject($"DUNE_{name}", name == "beach" ? 0x20u : 0x21u, data => data.ModelSlots.Add(new ModelSlot { Ogi = model.URI })));
        }

        var package = _project.Saved();
        // Both are named after their levels, what a level has of its own alone is its
        var beach = package.Table("earth/beach")["Textures"]!.Texts().Single()!;
        var hub = package.Table("earth/hub")["Textures"]!.Texts().Single()!;
        Assert.NotEqual(beach, hub);
        Assert.Equal(0xFFFFFF00, package.Picture(beach).Pixels[0]);
        Assert.Equal(0xFFFFFFFF, package.Picture(hub).Pixels[0]);
        var ids = package.Json(PcFormat.IndexEntry)["Entries"]!;
        Assert.Equal([0xDF14B867u], ids[beach]!["IDs"]!.Values<uint>());
        Assert.Equal([0xDF14B867u], ids[hub]!["IDs"]!.Values<uint>());
        Assert.NotEqual(package.Table("earth/beach")["Materials"]!.Texts().Single(), package.Table("earth/hub")["Materials"]!.Texts().Single());
        Assert.Equal(beach, (string?)package.Json(package.Table("earth/beach")["Materials"]!.Texts().Single()!)["Shaders"]![0]!["TextureId"]);
        Assert.Equal(hub, (string?)package.Json(package.Table("earth/hub")["Materials"]!.Texts().Single()!)["Shaders"]![0]!["TextureId"]);
    }

    // A level's own texture in a shared material is another material there, which makes the model and the objects using it others too
    [Fact]
    public void ALevelsOwnTextureIsAnotherMaterialModelAndObjectInThatLevelAlone()
    {
        var (crab, model, material, _) = AddCrab();
        var nest = _project.AddObject("NEST", 0x11, data => data.ObjectSlots.Add(crab.URI));
        var gold = _project.AddTexture("Gold", 0x99, 0xFFFFFF00);
        _project.Place(Beach, nest);
        _project.Place(Hub, nest, "Instance 1");
        _project.Place(Pier, nest, "Instance 2");
        _project.SetOwn(Hub, material, "AssetData.Shaders[0].TextureId", PackagedProject.LinkTo(gold));

        var package = _project.Saved();
        foreach (var level in new[] { "earth/beach", "earth/pier" })
        {
            var table = package.Table(level);
            Assert.Equal("GameObject/CRAB.json", (string?)table["Objects"]!["16"]);
            Assert.Equal("GameObject/NEST.json", (string?)table["Objects"]!["17"]);
            Assert.Equal("OGI/Crab Model.tlm", (string?)table["Models"]!["5"]);
            Assert.Equal(["Material/Shell.json"], table["Materials"]!.Texts());
            Assert.Equal(["Texture/Shell.png"], table["Textures"]!.Texts());
        }

        var hub = package.Table("earth/hub");
        Assert.Equal("GameObject/CRAB_earth_hub.json", (string?)hub["Objects"]!["16"]);
        Assert.Equal("GameObject/NEST_earth_hub.json", (string?)hub["Objects"]!["17"]);
        Assert.Equal("OGI/Crab Model_earth_hub.tlm", (string?)hub["Models"]!["5"]);
        Assert.Equal(["Material/Shell_earth_hub.json"], hub["Materials"]!.Texts());
        Assert.Equal(["Texture/Gold.png"], hub["Textures"]!.Texts());
        Assert.Equal("GameObject/CRAB_earth_hub.json", (string?)package.Json("GameObject/NEST_earth_hub.json")["ObjectSlots"]![0]);
        Assert.Equal("OGI/Crab Model_earth_hub.tlm", (string?)package.Json("GameObject/CRAB_earth_hub.json")["ModelSlots"]![0]!["Ogi"]);
        Assert.Equal("Material/Shell_earth_hub.json", package.Model("OGI/Crab Model_earth_hub.tlm").Materials.Single()!["uri"]!.GetValue<string>());
        Assert.Equal("Texture/Gold.png", (string?)package.Json("Material/Shell_earth_hub.json")["Shaders"]![0]!["TextureId"]);
        Assert.Equal("GameObject/NEST_earth_hub.json", (string?)package.Level("earth/hub")["Layouts"]![0]!["ObjectInstance"]![0]!["Data"]!["ObjectId"]);

        // The index tells which level each is the asset's version in
        var entries = package.Json(PcFormat.IndexEntry)["Entries"]!;
        Assert.Empty(entries["OGI/Crab Model.tlm"]!["Uris"]![model.URI.ToString()]!);
        Assert.Equal(["earth/hub"], entries["OGI/Crab Model_earth_hub.tlm"]!["Uris"]![model.URI.ToString()]!.Texts());
        Assert.Equal(["earth/beach", "earth/pier"], entries["OGI/Crab Model.tlm"]!["Levels"]!.Texts());
        Assert.Equal(["earth/hub"], entries["OGI/Crab Model_earth_hub.tlm"]!["Levels"]!.Texts());
    }

    // Objects linking each other in a circle, one of them another thing in a level
    [Fact]
    public void ObjectsLinkingEachOtherAreAllOthersWhereOneOfThemIs()
    {
        var (crab, _, material, _) = AddCrab();
        var nest = _project.AddObject("NEST", 0x11, data => data.ObjectSlots.Add(crab.URI));
        ((IAsset)crab).GetData<GameObjectData>().ObjectSlots.Add(nest.URI);
        var bystander = _project.AddObject("ROCK", 0x12);
        _project.Place(Beach, crab);
        _project.Place(Beach, bystander, "Instance 1", 1);
        _project.Place(Hub, nest, "Instance 2");
        _project.Place(Hub, bystander, "Instance 3", 1);
        _project.SetOwn(Hub, material, "AssetData.Shaders[0].TextureId", PackagedProject.LinkTo(_project.AddTexture("Gold", 0x99, 0xFFFFFF00)));

        var package = _project.Saved();
        Assert.Equal("GameObject/NEST.json", (string?)package.Json("GameObject/CRAB.json")["ObjectSlots"]![0]);
        Assert.Equal("GameObject/CRAB.json", (string?)package.Json("GameObject/NEST.json")["ObjectSlots"]![0]);
        Assert.Equal("GameObject/NEST_earth_hub.json", (string?)package.Json("GameObject/CRAB_earth_hub.json")["ObjectSlots"]![0]);
        Assert.Equal("GameObject/CRAB_earth_hub.json", (string?)package.Json("GameObject/NEST_earth_hub.json")["ObjectSlots"]![0]);
        Assert.Equal("GameObject/ROCK.json", (string?)package.Table("earth/hub")["Objects"]!["18"]);
        Assert.Equal(5, package.Paths(PcKinds.GameObject).Count());
    }

    // A level's own value that changes nothing is no version
    [Fact]
    public void ALevelsOwnValueOfTheSameIsNoVersion()
    {
        var (crab, _, _, _) = AddCrab();
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, crab, "AssetData.ExitPointCount", 0);
        Assert.Equal(["GameObject/CRAB.json"], _project.Saved().Paths(PcKinds.GameObject));
    }

    [Fact]
    public void ALevelsOwnValueAndCommandsAreAnotherObject()
    {
        var crab = _project.AddObject("CRAB", 0x10, data => data.BehaviourPack = "ClearTrail();");
        _project.Place(Beach, crab);
        _project.Place(Pier, crab, "Instance 1");
        _project.Place(Hub, crab, "Instance 2");
        _project.SetOwn(Hub, crab, "AssetData.ExitPointCount", 4);
        _project.SetOwn(Hub, crab, "AssetData.BehaviourPack", "ClearTrail();\nClearTrail();");
        var package = _project.Saved();
        var plain = package.Json("GameObject/CRAB.json");
        var own = package.Json("GameObject/CRAB_earth_hub.json");
        Assert.Equal((0, 4), ((int)plain["ExitPointCount"]!, (int)own["ExitPointCount"]!));
        Assert.NotEqual((string?)plain["CommandPack"], (string?)own["CommandPack"]);
        Assert.Equal(2, package.Paths(PcKinds.CommandPack).Count());
    }

    private void PutIntoTheDefaultChunk(GameObject gameObject)
    {
        var template = _project.Test.Add(new InstanceTemplate { Chunk = "startup/default", LayoutID = 0 }, "Template", 0, _project.Global);
        template.SetData(new TT_Lab.AssetData.Instance.InstanceTemplateData(template) { ObjectId = gameObject.URI });
        _project.Default.ChunkResources.Add(template.URI);
    }

    // The game has the default chunk's resources loaded and skips a level's copy of one, whatever it has
    [Fact]
    public void WhatTheDefaultChunkHasIsEveryLevels()
    {
        var crab = _project.AddObject("CRAB", 0x10);
        PutIntoTheDefaultChunk(crab);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(_project.Default, crab, "AssetData.ExitPointCount", 4);
        _project.SetOwn(_project.Default, crab, "AssetData.BehaviourPack", "ClearTrail();");
        _project.SetOwn(Hub, crab, "AssetData.ExitPointCount", 7);
        _project.SetOwn(Hub, crab, "AssetData.ReferencesResources", false);
        var package = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json"], package.Paths(PcKinds.GameObject));
        var json = package.Json("GameObject/CRAB.json");
        Assert.Equal(4, (int)json["ExitPointCount"]!);
        Assert.NotNull((string?)json["CommandPack"]);
        Assert.Equal(["GameObject/CRAB.json", "GameObject/CRAB.json", "GameObject/CRAB.json"], new[] { "default", "earth/beach", "earth/hub" }.Select(level => (string?)package.Table(level)["Objects"]!["16"]));
    }

    // What the default chunk draws with, too
    [Fact]
    public void AMaterialTheDefaultChunkDrawsWithIsEveryLevels()
    {
        var (crab, _, material, _) = AddCrab();
        PutIntoTheDefaultChunk(crab);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, material, "AssetData.Shaders[0].TextureId", PackagedProject.LinkTo(_project.AddTexture("Gold", 0x99, 0xFFFFFF00)));
        var package = _project.Saved();
        Assert.Equal(["Material/Shell.json"], package.Paths(PcKinds.Material));
        Assert.Equal(["Texture/Shell.png"], package.Table("earth/hub")["Textures"]!.Texts());
    }

    // A chunk's copy of an object another chunk has lists and holds nothing in the PS2's file
    [Fact]
    public void ACopyThatListsNothingHasTheCommandsOfOneThatDoes()
    {
        var crab = _project.AddObject("CRAB", 0x10, data => data.BehaviourPack = "ClearTrail();");
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, crab, "AssetData.BehaviourPack", "");
        _project.SetOwn(Hub, crab, "AssetData.ReferencesResources", false);
        var package = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json"], package.Paths(PcKinds.GameObject));
        Assert.NotNull((string?)package.Json("GameObject/CRAB.json")["CommandPack"]);
    }

    [Fact]
    public void ACopyThatListsNothingAndComesFirstHasTheCommandsOfOneThatDoes()
    {
        var crab = _project.AddObject("CRAB", 0x10, data => data.ReferencesResources = false);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, crab, "AssetData.BehaviourPack", "ClearTrail();");
        _project.SetOwn(Hub, crab, "AssetData.ReferencesResources", true);
        var package = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json"], package.Paths(PcKinds.GameObject));
        Assert.NotNull((string?)package.Json("GameObject/CRAB.json")["CommandPack"]);
    }

    // One that lists its resources and holds no commands holds none
    [Fact]
    public void AnObjectWithoutCommandsInALevelIsAnotherThere()
    {
        var crab = _project.AddObject("CRAB", 0x10, data => data.BehaviourPack = "ClearTrail();");
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, crab, "AssetData.BehaviourPack", "");
        var package = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json", "GameObject/CRAB_earth_hub.json"], package.Paths(PcKinds.GameObject));
        Assert.Null((string?)package.Json("GameObject/CRAB_earth_hub.json")["CommandPack"]);
    }

    // The values spawned instances get are only in the files of the levels whose scripts spawn the object
    [Fact]
    public void AnObjectWithoutSpawnedValuesHasTheOnesOfAnotherLevel()
    {
        var crab = _project.AddObject("CRAB", 0x10);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, crab, "AssetData.InstanceStateFlags", (uint)Enums.InstanceState.ShadowActive);
        _project.SetOwn(Hub, crab, "AssetData.IntProperties", new JArray(0, 5));
        var package = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json"], package.Paths(PcKinds.GameObject));
        var json = package.Json("GameObject/CRAB.json");
        Assert.Equal((int)Enums.InstanceState.ShadowActive, (int)json["InstanceStateFlags"]!);
        Assert.Equal([0, 5], json["IntProperties"]!.Values<int>());
        Assert.Equal("GameObject/CRAB.json", (string?)package.Table("earth/hub")["Objects"]!["16"]);
        Assert.Equal("GameObject/CRAB.json", (string?)package.Table("earth/beach")["Objects"]!["16"]);
    }

    [Fact]
    public void DifferentSpawnedValuesAreVersions()
    {
        var crab = _project.AddObject("CRAB", 0x10, data => data.IntProperties = [1, 2]);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, crab, "AssetData.IntProperties", new JArray(0, 5));
        var package = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json", "GameObject/CRAB_earth_hub.json"], package.Paths(PcKinds.GameObject));
        Assert.Equal([1, 2], package.Json("GameObject/CRAB.json")["IntProperties"]!.Values<int>());
        Assert.Equal([0, 5], package.Json("GameObject/CRAB_earth_hub.json")["IntProperties"]!.Values<int>());
    }

    // A level's own version of a script of the same ID: each level has its own, and what links it links the one the level has
    [Fact]
    public void TheScriptsOfOneIdAreEntriesOfTheirOwn()
    {
        var shared = _project.AddGraph("COM_CRAB", 0x11);
        var own = _project.AddGraph("COM_CRAB", 0x11, variation: "levels_earth_hub", script: PackagedProject.Script.Replace("state Start() {", "state Start() {\n} state Other() {"));
        var crab = _project.AddObject("CRAB", 0x10, data => data.BehaviourSlots.Add(shared.URI));
        var rat = _project.AddObject("RAT", 0x12, data => data.BehaviourSlots.Add(own.URI));
        _project.Place(Beach, crab);
        _project.Place(Hub, rat, "Instance 1");
        var package = _project.Saved();
        Assert.Equal(2, package.Paths(PcKinds.Behaviour).Count(path => !path.EndsWith(PcKinds.StarterExtension)));
        var beach = (string)package.Table("earth/beach")["Behaviours"]!["17"]!;
        var hub = (string)package.Table("earth/hub")["Behaviours"]!["17"]!;
        Assert.NotEqual(beach, hub);
        Assert.NotEqual(package.Bytes(beach), package.Bytes(hub));
        Assert.Equal(beach, (string?)package.Json("GameObject/CRAB.json")["BehaviourSlots"]![0]);
        Assert.Equal(hub, (string?)package.Json("GameObject/RAT.json")["BehaviourSlots"]![0]);
    }

    // A level's own rate of a sound is another sound
    [Fact]
    public void ALevelsOwnSoundIsAnEntryOfItsOwn()
    {
        var sound = _project.AddSound<SoundEffect>("Splash", 0x30);
        var crab = _project.AddObject("CRAB", 0x10, data => data.SoundSlots.Add(sound.URI));
        _project.Place(Beach, crab);
        _project.Place(Pier, crab, "Instance 1");
        _project.Place(Hub, crab, "Instance 2");
        _project.SetOwn(Hub, sound, "LoopEnd", 112);
        var package = _project.Saved();
        Assert.Equal(["SoundEffect/Splash.wav", "SoundEffect/Splash_earth_hub.wav"], package.Paths(PcKinds.SoundEffect));
        Assert.Equal("SoundEffect/Splash_earth_hub.wav", (string?)package.Table("earth/hub")["Sounds"]!["48"]);
        Assert.Equal("SoundEffect/Splash.wav", (string?)package.Table("earth/pier")["Sounds"]!["48"]);
        Assert.Equal("SoundEffect/Splash_earth_hub.wav", (string?)package.Json("GameObject/CRAB_earth_hub.json")["SoundSlots"]![0]);
    }
}
