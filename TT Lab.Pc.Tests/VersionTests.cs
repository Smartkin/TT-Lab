using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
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

    // Two levels where a circle of objects is another, the same in both
    [Fact]
    public void TheSameCircleOfObjectsInTwoLevelsIsOne()
    {
        var (crab, _, material, _) = AddCrab();
        var nest = _project.AddObject("NEST", 0x11, data => data.ObjectSlots.Add(crab.URI));
        ((IAsset)crab).GetData<GameObjectData>().ObjectSlots.Add(nest.URI);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.Place(Pier, nest, "Instance 2");
        var gold = PackagedProject.LinkTo(_project.AddTexture("Gold", 0x99, 0xFFFFFF00));
        _project.SetOwn(Hub, material, "AssetData.Shaders[0].TextureId", gold);
        _project.SetOwn(Pier, material, "AssetData.Shaders[0].TextureId", gold);
        var package = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json", "GameObject/CRAB_earth_beach.json", "GameObject/NEST.json", "GameObject/NEST_earth_beach.json"], package.Paths(PcKinds.GameObject));
        Assert.Equal("GameObject/NEST.json", (string?)package.Json("GameObject/CRAB.json")["ObjectSlots"]![0]);
        Assert.Equal("GameObject/NEST_earth_beach.json", (string?)package.Json("GameObject/CRAB_earth_beach.json")["ObjectSlots"]![0]);
        Assert.Equal("GameObject/CRAB_earth_beach.json", (string?)package.Table("earth/beach")["Objects"]!["16"]);
        Assert.Equal(("GameObject/CRAB.json", "GameObject/CRAB.json"), ((string?)package.Table("earth/hub")["Objects"]!["16"], (string?)package.Table("earth/pier")["Objects"]!["16"]));
    }

    // Every object on the way to what's another in a level is another there
    [Fact]
    public void AChainOfObjectsIsAnotherWhereItsEndIs()
    {
        const int length = 60;
        var (end, _, material, _) = AddCrab();
        var chain = new List<GameObject> { end };
        for (var index = 1; index < length; index++)
        {
            var next = chain[^1];
            chain.Add(_project.AddObject($"LINK {index:00}", 0x100 + (uint)index, data => data.ObjectSlots.Add(next.URI)));
        }

        _project.Place(Beach, chain[^1]);
        _project.Place(Pier, chain[^1], "Instance 1");
        _project.Place(Hub, chain[^1], "Instance 2");
        _project.SetOwn(Hub, material, "AssetData.Shaders[0].TextureId", PackagedProject.LinkTo(_project.AddTexture("Gold", 0x99, 0xFFFFFF00)));
        var package = _project.Saved();
        Assert.Equal(2 * length, package.Paths(PcKinds.GameObject).Count());
        foreach (var (level, suffix) in new[] { ("earth/beach", ""), ("earth/pier", ""), ("earth/hub", "_earth_hub") })
        {
            var path = (string?)package.Table(level)["Objects"]![chain[^1].ID.ToString()];
            foreach (var asset in chain.AsEnumerable().Reverse())
            {
                Assert.Equal($"GameObject/{asset.Name}{suffix}.json", path);
                path = (string?)package.Json(path!)["ObjectSlots"]!.FirstOrDefault();
            }
        }
    }

    // What an object no level has links is what most levels have
    [Fact]
    public void WhatNoLevelHasLinksWhatMostLevelsHave()
    {
        var (crab, _, _, _) = AddCrab();
        _project.AddObject("NEST", 0x11, data => data.ObjectSlots.Add(crab.URI));
        _project.Place(Beach, crab);
        _project.Place(Pier, crab, "Instance 1");
        _project.Place(Hub, crab, "Instance 2");
        _project.SetOwn(Pier, crab, "AssetData.ExitPointCount", 4);
        _project.SetOwn(Hub, crab, "AssetData.ExitPointCount", 4);
        var package = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json", "GameObject/CRAB_earth_beach.json", "GameObject/NEST.json"], package.Paths(PcKinds.GameObject));
        Assert.Equal(4, (int)package.Json("GameObject/CRAB.json")["ExitPointCount"]!);
        Assert.Equal("GameObject/CRAB.json", (string?)package.Json("GameObject/NEST.json")["ObjectSlots"]![0]);
    }

    // What a level lists of an ID is what everything in it has of the ID, its links lead there too
    [Fact]
    public void ALevelsOwnVariantIsWhatItsLinksLeadTo()
    {
        var shared = _project.AddSound<SoundEffect>("Step", 0x31);
        var own = _project.AddSound<SoundEffect>("Step in the hub", 0x31);
        var crab = _project.AddObject("CRAB", 0x10, data => data.SoundSlots.Add(shared.URI));
        _project.Place(Beach, crab);
        _project.Place(Pier, crab, "Instance 1");
        _project.Place(Hub, crab, "Instance 2");
        Hub.ItemVersions = [crab.URI, own.URI];
        var package = _project.Saved();
        Assert.Equal(("SoundEffect/Step.wav", "SoundEffect/Step in the hub.wav"), ((string?)package.Table("earth/beach")["Sounds"]!["49"], (string?)package.Table("earth/hub")["Sounds"]!["49"]));
        Assert.Equal("SoundEffect/Step.wav", (string?)package.Json("GameObject/CRAB.json")["SoundSlots"]![0]);
        Assert.Equal("GameObject/CRAB_earth_hub.json", (string?)package.Table("earth/hub")["Objects"]!["16"]);
        Assert.Equal("SoundEffect/Step in the hub.wav", (string?)package.Json("GameObject/CRAB_earth_hub.json")["SoundSlots"]![0]);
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

    // The particles are the startup's, drawn with its materials. A level's own material is its own there: a project's values make another material of it, the
    // disc's versions are under one ID, and the game skips a level's copy of what the startup has
    [Theory]
    [InlineData(false, false, 2, 5)]
    [InlineData(true, false, 5, 2)]
    [InlineData(false, true, 2, 2)]
    [InlineData(true, true, 5, 5)]
    public void TheDefaultParticlesMaterialIsALevelsOwnUnlessTheDiscHadItSo(bool isDefaults, bool isTheDiscs, int inTheStartup, int inTheHub)
    {
        var particles = _project.Test.Add(new DefaultParticles { Chunk = _project.Default.AdditionalPath! }, "Default Particles", 8, _project.Global);
        var textures = Enumerable.Range(0, 4).Select(page => _project.AddTexture($"Page {page}", 0x100 + (uint)page, 0xFF000000 + (uint)page * 0x40)).ToList();
        var materials = textures.Select((texture, index) => _project.AddMaterial($"Page {index}", 0x200 + (uint)index, texture.URI)).ToList();
        particles.SetData(new DefaultParticleData(particles)
        {
            TextureIDs = textures.Take(3).Select(texture => texture.URI).ToList(), MaterialIDs = materials.Take(3).Select(material => material.URI).ToList(),
            DecalTextureID = textures[3].URI, DecalMaterialID = materials[3].URI
        });
        _project.Default.ChunkResources.Clear();
        _project.Default.ChunkResources.Add(particles.URI);
        var model = _project.AddOgi("Puff", 0x5, materials[0].URI);
        _project.Place(Hub, _project.AddObject("PUFF", 0x10, data => data.ModelSlots.Add(new ModelSlot { Ogi = model.URI })));
        _project.SetOwn(isDefaults ? _project.Default : Hub, materials[0], "AssetData.RenderBucket", 5);
        _project.Save();
        if (isTheDiscs)
        {
            Record();
        }

        var package = _project.Make();
        Assert.Empty(package.Problems);
        var drawn = (string)package.Json("DefaultParticles/Default Particles.json")["MaterialIDs"]![0]!;
        Assert.Equal(inTheStartup, (int)package.Json(drawn)["RenderBucket"]!);
        Assert.Contains(drawn, package.Table("default")["Materials"]!.Texts());
        var inModel = package.Model((string)package.Table("earth/hub")["Models"]!["5"]!).Materials[0]!["uri"]!.GetValue<string>();
        Assert.Equal(inTheHub, (int)package.Json(inModel)["RenderBucket"]!);
        Assert.Equal(inTheStartup == inTheHub ? 4 : 5, package.Paths(PcKinds.Material).Count());
    }

    // What the disc's graphics are made of, its chunks' versions too, what unpacking records
    private void Record()
    {
        using var writes = RetailWrites.AllowAll();
        RetailIds.Record(_project.Test.AssetManager.GetAssets(), [_project.Default, .._project.Levels.Values]);
    }

    // The default chunk's models are drawn with its materials in every level, a model a level alone has with the level's own
    [Fact]
    public void AModelTheDefaultChunkHasIsDrawnWithItsMaterials()
    {
        var (crab, _, material, _) = AddCrab();
        PutIntoTheDefaultChunk(crab);
        var other = _project.AddOgi("Rat Model", 0x6, material.URI);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.Place(Hub, _project.AddObject("RAT", 0x11, data => data.ModelSlots.Add(new ModelSlot { Ogi = other.URI })), "Instance 2", 1);
        _project.SetOwn(Hub, material, "AssetData.RenderBucket", 5);
        var package = _project.Saved();
        Assert.Equal(["OGI/Crab Model.tlm", "OGI/Rat Model.tlm"], package.Paths(PcKinds.Model));
        Assert.Equal("Material/Shell.json", package.Model("OGI/Crab Model.tlm").Materials[0]!["uri"]!.GetValue<string>());
        Assert.Equal(5, (int)package.Json(package.Model("OGI/Rat Model.tlm").Materials[0]!["uri"]!.GetValue<string>())["RenderBucket"]!);
        Assert.Equal(2, (int)package.Json("Material/Shell.json")["RenderBucket"]!);
        Assert.Equal(["Material/Shell.json", "Material/Shell_earth_hub.json"], package.Table("earth/hub")["Materials"]!.Texts());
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
