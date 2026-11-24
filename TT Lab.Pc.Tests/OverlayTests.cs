using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Pc.Packaging;
using TT_Lab.Tests.Support;
using Path = System.IO.Path;

namespace TT_Lab.Pc.Tests;

// A package made over another one, what mods change of the game: what's the same keeps its path and its hash, what's changed everywhere replaces its entry,
// what's changed in some levels alone and what's new get paths the base doesn't have
[Collection(ProjectCollection.Name)]
public sealed class OverlayTests : IDisposable
{
    private readonly PackagedProject _project = new("beach", "hub");
    private readonly GameObject _crab;
    private readonly OGI _model;
    private readonly Material _material;
    private readonly Texture _texture;

    public OverlayTests()
    {
        _texture = _project.AddTexture("Shell", 0x1234, 0xFFFF0000);
        _material = _project.AddMaterial("Shell", 0x4321, _texture.URI);
        _model = _project.AddOgi("Crab Model", 0x5, _material.URI);
        _crab = _project.AddObject("CRAB", 0x10, data =>
        {
            data.BehaviourPack = "ClearTrail();";
            data.ModelSlots.Add(new ModelSlot { Ogi = _model.URI });
        });
        _project.Place(Beach, _crab);
        _project.Place(Hub, _crab, "Instance 1");
    }

    public void Dispose() => _project.Dispose();

    private LevelChunk Beach => _project.Levels["beach"];

    private LevelChunk Hub => _project.Levels["hub"];

    // What differs of the package from what it's made over: its entries but the index, and its levels
    private static (List<string> Entries, List<string> Levels) Changed(PcPackage package, PackageBase over)
    {
        return (package.Entries.Where(entry => entry.Key != PcFormat.IndexEntry && over.HashOf(entry.Key) != entry.Value.Hash).Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList(),
            package.Levels.Where(level => over.HashOfLevel(level.Key) != level.Value.Hash).Select(level => level.Key).Order(StringComparer.Ordinal).ToList());
    }

    private (PcPackage Package, List<string> Entries, List<string> Levels) Over(PackageBase over)
    {
        var package = _project.Saved(over);
        var (entries, levels) = Changed(package, over);
        return (package, entries, levels);
    }

    private void Paint(Texture texture, uint argb) => texture.SetData(TextureData.CreateSolidColor(texture, 16, argb));

    [Fact]
    public void NothingChangedIsNothingDifferent()
    {
        var first = _project.Saved();
        var (package, entries, levels) = Over(first.AsBase());
        Assert.Empty(entries);
        Assert.Empty(levels);
        Assert.Equal(first.IndexContent.Hash, package.IndexContent.Hash);
    }

    // Levels' versions and what links them, objects linking each other among it
    [Fact]
    public void NothingChangedOfLevelsVersionsIsNothingDifferent()
    {
        var nest = _project.AddObject("NEST", 0x11, data => data.ObjectSlots.Add(_crab.URI));
        ((IAsset)_crab).GetData<GameObjectData>().ObjectSlots.Add(nest.URI);
        _project.SetOwn(Hub, _material, "AssetData.Shaders[0].TextureId", PackagedProject.LinkTo(_project.AddTexture("Gold", 0x9, 0xFFFFFF00)));
        var first = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json", "GameObject/CRAB_earth_hub.json", "GameObject/NEST.json", "GameObject/NEST_earth_hub.json"], first.Paths(PcKinds.GameObject));
        var (package, entries, levels) = Over(first.AsBase());
        Assert.Empty(entries);
        Assert.Empty(levels);
        Assert.Equal(first.IndexContent.Hash, package.IndexContent.Hash);
    }

    [Fact]
    public void AChangedPictureReplacesItsEntryAndNothingElseChanges()
    {
        var first = _project.Saved().AsBase();
        Paint(_texture, 0xFF00FF00);
        var (package, entries, levels) = Over(first);
        Assert.Equal(["Texture/Shell.png"], entries);
        Assert.Empty(levels);
        Assert.Equal(0xFF00FF00, package.Picture("Texture/Shell.png").Pixels[0]);
    }

    // One of the pictures that were the same is another now
    [Fact]
    public void OneOfThePicturesOfAnEntryChangedIsAnEntryOfItsOwn()
    {
        var other = _project.AddTexture("Claw", 0x1235, 0xFFFF0000);
        var claw = _project.AddMaterial("Claw", 0x4322, other.URI);
        _project.AddObject("RAT", 0x12, data => data.ModelSlots.Add(new ModelSlot { Ogi = _project.AddOgi("Rat Model", 0x6, claw.URI).URI }));
        var first = _project.Saved();
        Assert.Equal(["Texture/Claw.png"], first.Paths(PcKinds.Texture));
        Paint(_texture, 0xFF00FF00);
        var (package, entries, levels) = Over(first.AsBase());
        Assert.Equal(["Material/Shell.json", "Mods/Texture/Shell.png"], entries);
        Assert.Equal(["earth/beach", "earth/hub"], levels);
        Assert.Equal("Mods/Texture/Shell.png", (string?)package.Json("Material/Shell.json")["Shaders"]![0]!["TextureId"]);
        Assert.Equal("Texture/Claw.png", (string?)package.Json("Material/Claw.json")["Shaders"]![0]!["TextureId"]);
        Assert.Equal(["Mods/Texture/Shell.png"], package.Table("earth/beach")["Textures"]!.Texts());
    }

    [Fact]
    public void AChangedObjectReplacesItsEntryWhereverItsUsed()
    {
        var first = _project.Saved().AsBase();
        ((IAsset)_crab).GetData<GameObjectData>().ExitPointCount = 7;
        var (package, entries, levels) = Over(first);
        Assert.Equal(["GameObject/CRAB.json"], entries);
        Assert.Empty(levels);
        Assert.Equal(7, (int)package.Json("GameObject/CRAB.json")["ExitPointCount"]!);
    }

    [Fact]
    public void AModsOwnAssetsAreUnderTheirPackagesFolder()
    {
        var first = _project.Saved().AsBase();
        var mod = new TestMod(_project.Test, "GoldMod");
        var texture = _project.AddTexture("Gold", 0x9, 0xFFFFFF00, mod.Package());
        var material = _project.AddMaterial("Gold", 0x9, texture.URI, mod.Package());
        var crab = _project.AddObject("GOLD CRAB", 0x8001, data => data.ModelSlots.Add(new ModelSlot { Ogi = _model.URI }), mod.Package());
        _project.Place(Beach, crab, "Instance 2", 2);
        Assert.NotNull(material);
        var (package, entries, levels) = Over(first);
        Assert.Equal(["GoldMod/GameObject/GOLD CRAB.json", "GoldMod/Material/Gold.json", "GoldMod/Texture/Gold.png"], entries);
        Assert.Equal(["earth/beach"], levels);
        Assert.Contains("GoldMod/GameObject/GOLD CRAB.json", package.Table("earth/beach")["Objects"]!.Children<JProperty>().Select(entry => (string?)entry.Value));
        Assert.Equal("OGI/Crab Model.tlm", (string?)package.Json("GoldMod/GameObject/GOLD CRAB.json")["ModelSlots"]![0]!["Ogi"]);
    }

    // A mod's picture the base has already under another name is the base's
    [Fact]
    public void WhatTheBaseHasAlreadyIsTheBases()
    {
        var first = _project.Saved().AsBase();
        var mod = new TestMod(_project.Test, "RedMod");
        var red = _project.AddTexture("Red", 0x9, 0xFFFF0000, mod.Package());
        _project.AddMaterial("Red", 0x9, red.URI, mod.Package());
        var (package, entries, _) = Over(first);
        Assert.Equal(["RedMod/Material/Red.json"], entries);
        Assert.Equal("Texture/Shell.png", (string?)package.Json("RedMod/Material/Red.json")["Shaders"]![0]!["TextureId"]);
    }

    // What the base has of a picture isn't there anymore once its entry is another
    [Fact]
    public void WhatTheBaseHadOfAChangedEntryIsAnEntryOfItsOwn()
    {
        var first = _project.Saved().AsBase();
        Paint(_texture, 0xFF00FF00);
        var mod = new TestMod(_project.Test, "RedMod");
        var red = _project.AddTexture("Red", 0x9, 0xFFFF0000, mod.Package());
        _project.AddMaterial("Red", 0x9, red.URI, mod.Package());
        var (package, entries, _) = Over(first);
        Assert.Equal(["RedMod/Material/Red.json", "RedMod/Texture/Red.png", "Texture/Shell.png"], entries);
        Assert.Equal("RedMod/Texture/Red.png", (string?)package.Json("RedMod/Material/Red.json")["Shaders"]![0]!["TextureId"]);
        Assert.Equal(0xFFFF0000, package.Picture("RedMod/Texture/Red.png").Pixels[0]);
        Assert.Equal(0xFF00FF00, package.Picture("Texture/Shell.png").Pixels[0]);
    }

    [Fact]
    public void WhatsChangedInALevelAloneGoesUnderTheModsFolder()
    {
        var first = _project.Saved().AsBase();
        var gold = _project.AddTexture("Gold", 0x9, 0xFFFFFF00);
        _project.SetOwn(Hub, _material, "AssetData.Shaders[0].TextureId", PackagedProject.LinkTo(gold));
        var (package, entries, levels) = Over(first);
        Assert.Equal(["Mods/GameObject/CRAB_earth_hub.json", "Mods/Material/Shell_earth_hub.json", "Mods/OGI/Crab Model_earth_hub.tlm", "Mods/Texture/Gold.png"], entries);
        Assert.Equal(["earth/hub"], levels);
        Assert.Equal("Mods/GameObject/CRAB_earth_hub.json", (string?)package.Table("earth/hub")["Objects"]!["16"]);
        Assert.Equal("GameObject/CRAB.json", (string?)package.Table("earth/beach")["Objects"]!["16"]);
    }

    // What the base has of a level's own is still that level's when the asset changes everywhere
    [Fact]
    public void ALevelsVersionStaysItsOwnWhenTheOthersChange()
    {
        _project.SetOwn(Hub, _crab, "AssetData.ExitPointCount", 4);
        var first = _project.Saved();
        Assert.Contains("GameObject/CRAB_earth_hub.json", first.Entries.Keys);
        ((IAsset)_crab).GetData<GameObjectData>().JointIdCount = 9;
        var (package, entries, levels) = Over(first.AsBase());
        Assert.Equal(["GameObject/CRAB.json", "GameObject/CRAB_earth_hub.json"], entries);
        Assert.Empty(levels);
        Assert.Equal((9, 0), ((int)package.Json("GameObject/CRAB.json")["JointIdCount"]!, (int)package.Json("GameObject/CRAB.json")["ExitPointCount"]!));
        Assert.Equal((9, 4), ((int)package.Json("GameObject/CRAB_earth_hub.json")["JointIdCount"]!, (int)package.Json("GameObject/CRAB_earth_hub.json")["ExitPointCount"]!));
    }

    // Objects linking each other in a circle, changed in most levels: the one level where nothing changed has what the base has at its paths
    [Fact]
    public void ObjectsThatAreAsTheyWereKeepTheirPathsHoweverFewLevelsHaveThem()
    {
        var nest = _project.AddObject("NEST", 0x11, data => data.ObjectSlots.Add(_crab.URI));
        ((IAsset)_crab).GetData<GameObjectData>().ObjectSlots.Add(nest.URI);
        using (TT_Lab.Project.RetailWrites.AllowAll())
        {
            foreach (var name in new[] { "cave", "dock" })
            {
                _project.Levels[name] = _project.Chunks.MakeLevel($"levels/earth/{name}", _project.Ps2);
                _project.Place(_project.Levels[name], nest, $"Instance of {name}");
            }
        }

        var first = _project.Saved();
        Assert.Equal(["GameObject/CRAB.json", "GameObject/NEST.json"], first.Paths(PcKinds.GameObject));
        foreach (var name in new[] { "beach", "cave", "dock" })
        {
            _project.SetOwn(_project.Levels[name], _crab, "AssetData.ExitPointCount", 4);
        }

        var (package, entries, levels) = Over(first.AsBase());
        Assert.Equal(["Mods/GameObject/CRAB_earth_beach.json", "Mods/GameObject/NEST_earth_beach.json"], entries);
        Assert.Equal(["earth/beach", "earth/cave", "earth/dock"], levels);
        Assert.Equal("Mods/GameObject/NEST_earth_beach.json", (string?)package.Json("Mods/GameObject/CRAB_earth_beach.json")["ObjectSlots"]![0]);
        Assert.Equal("Mods/GameObject/CRAB_earth_beach.json", (string?)package.Table("earth/dock")["Objects"]!["16"]);
        Assert.Equal("GameObject/CRAB.json", (string?)package.Table("earth/hub")["Objects"]!["16"]);
    }

    // One of a circle changed in every level: it replaces its entry, what links it is as it was
    [Fact]
    public void AnObjectOfACircleChangedEverywhereReplacesItsEntryAlone()
    {
        var nest = _project.AddObject("NEST", 0x11, data => data.ObjectSlots.Add(_crab.URI));
        ((IAsset)_crab).GetData<GameObjectData>().ObjectSlots.Add(nest.URI);
        var first = _project.Saved().AsBase();
        ((IAsset)nest).GetData<GameObjectData>().ExitPointCount = 3;
        var (_, entries, levels) = Over(first);
        Assert.Equal(["GameObject/NEST.json"], entries);
        Assert.Empty(levels);
    }

    // Two levels' objects the base has apart that are the same now keep their entries
    [Fact]
    public void WhatTheBaseHasApartStaysApart()
    {
        _project.SetOwn(Hub, _crab, "AssetData.ExitPointCount", 4);
        var first = _project.Saved().AsBase();
        Hub.Overrides.Clear();
        var (package, entries, levels) = Over(first);
        Assert.Equal(["GameObject/CRAB_earth_hub.json"], entries);
        Assert.Empty(levels);
        Assert.Equal(package.Bytes("GameObject/CRAB.json"), package.Bytes("GameObject/CRAB_earth_hub.json"));
    }

    [Fact]
    public void AnElementPutIntoALevelChangesItsFileAlone()
    {
        var first = _project.Saved().AsBase();
        _project.AddInstance<Position>(Beach, "Position 0", 0, asset => new TT_Lab.AssetData.Instance.PositionData(asset));
        var (_, entries, levels) = Over(first);
        Assert.Empty(entries);
        Assert.Equal(["earth/beach"], levels);
    }

    [Fact]
    public void ANewLevelIsAFileOfItsOwn()
    {
        var first = _project.Saved().AsBase();
        using (TT_Lab.Project.RetailWrites.AllowAll())
        {
            var chunk = _project.Chunks.MakeLevel("levels/earth/cave", _project.Ps2);
            _project.Place(chunk, _crab, "Instance 2");
        }

        var (package, entries, levels) = Over(first);
        Assert.Equal(["Collision/earth/cave.tlm"], entries);
        Assert.Equal(["earth/cave"], levels);
        Assert.Equal("GameObject/CRAB.json", (string?)package.Table("earth/cave")["Objects"]!["16"]);
    }

    // A base of another format, or no package
    [Fact]
    public void ABaseThatIsntAPackageIsRefused()
    {
        var file = Path.Combine(_project.Test.Root, "other.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("other.txt").Open());
            writer.Write("nothing");
        }

        Assert.Throws<InvalidDataException>(() => PackageBase.Read(file));
        var package = _project.Saved();
        var read = PackageBase.Read(_project.Written(package));
        Assert.Equal(package.IndexContent.Hash, read.IndexHash);
        Assert.Equal("Texture/Shell.png", read.PathOf(_texture.URI, null));
    }
}
