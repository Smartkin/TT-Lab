using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Path = System.IO.Path;

namespace TT_Lab.Pc.Tests;

// Which assets get entries and which chunks are levels: what a build writes, whichever package it's in. What's wrong with one is told, the others are made
[Collection(ProjectCollection.Name)]
public sealed class PackageAssetTests : IDisposable
{
    private readonly PackagedProject _project = new("beach", "hub");

    public void Dispose() => _project.Dispose();

    private LevelChunk Beach => _project.Levels["beach"];

    private LevelChunk Hub => _project.Levels["hub"];

    private Package AddPackage(string name, bool isEnabled)
    {
        var package = new Package(name) { Enabled = isEnabled };
        package.RegenerateLinks();
        package.AddDependency(_project.Ps2.URI);
        _project.Test.AssetManager.AddAsset(package);
        return package;
    }

    // A build puts what a level uses into it whether or not its package is on
    [Fact]
    public void WhatALevelUsesOfADisabledPackageIsMade()
    {
        var off = AddPackage("Off", false);
        var texture = _project.AddTexture("Shell", 0x1234, 0xFFFF0000, off);
        var material = _project.AddMaterial("Shell", 0x4321, texture.URI, off);
        var model = _project.AddOgi("Crab Model", 0x5, material.URI);
        _project.AddTexture("Unused", 0x1235, 0xFF00FF00, off);
        _project.Place(Beach, _project.AddObject("CRAB", 0x8001, data => data.ModelSlots.Add(new ModelSlot { Ogi = model.URI }), off));
        var sky = _project.Test.Add(new Skydome(), "Sky", 0x9, off);
        sky.SetData(new SkydomeData(sky));
        Hub.Skydome = sky.URI;
        var package = _project.Saved();
        Assert.Equal(["Off/GameObject/CRAB.json", "Off/Material/Shell.json", "Off/Skydome/Sky.tlm", "Off/Texture/Shell.png"], package.Paths("Off"));
        Assert.Equal("Off/GameObject/CRAB.json", (string?)package.Level("earth/beach")["Layouts"]![0]!["ObjectInstance"]![0]!["Data"]!["ObjectId"]);
        Assert.Equal("Off/Skydome/Sky.tlm", (string?)package.Table("earth/hub")["Skydome"]);
        Assert.Empty(package.Warnings);
    }

    [Fact]
    public void AnXboxPictureAMaterialDrawsWithIsMade()
    {
        _project.Project.GlobalPackageXbox.Enabled = true;
        var texture = _project.AddTexture("Xbox picture", 0x1, 0xFFFFFF00, _project.Project.GlobalPackageXbox);
        _project.AddTexture("Another", 0x2, 0xFF00FF00, _project.Project.GlobalPackageXbox);
        _project.AddMaterial("Shell", 0x4321, texture.URI);
        var package = _project.Saved();
        Assert.Equal(["Texture/Xbox picture.png"], package.Paths(PcKinds.Texture));
        Assert.Equal("Texture/Xbox picture.png", (string?)package.Json("Material/Shell.json")["Shaders"]![0]!["TextureId"]);
    }

    // A build takes levels of the packages the project's own depends on
    [Fact]
    public void AChunkOfAPackageTheProjectDoesntDependOnIsNoLevel()
    {
        using (RetailWrites.AllowAll())
        {
            _project.Chunks.MakeLevel("levels/earth/cave", AddPackage("Loose", true));
        }

        Assert.Equal(["default", "earth/beach", "earth/hub"], _project.Saved().Levels.Keys.Order(StringComparer.Ordinal));
    }

    // Of two packages' levels of a path a build writes the first package's, in the project's order
    [Fact]
    public void TheLevelOfAPathIsTheFirstPackages()
    {
        var first = new TestMod(_project.Test, "b.first");
        var second = new TestMod(_project.Test, "a.second");
        LevelChunk cave;
        LevelChunk other;
        using (RetailWrites.AllowAll())
        {
            cave = _project.Chunks.MakeLevel("levels/earth/cave", first.Package());
            other = _project.Chunks.MakeLevel("levels/earth/Cave", second.Package());
        }

        var links = Hub.ChunkResources.Select(_project.Test.AssetManager.GetAsset).OfType<ChunkLinks>().Single();
        ((IAsset)links).GetData<ChunkLinksData>().Links.Add(new ChunkLink { Path = other.URI });
        var package = _project.Saved();
        Assert.Equal(cave.URI.ToString(), package.Json(PcFormat.IndexEntry)["Levels"]!["earth/cave"]!["Uri"]);
        Assert.Equal(4, package.Levels.Count);
        Assert.Contains(package.Warnings, warning => warning.Contains(other.URI));
        Assert.Equal("Levels/earth/cave.json", (string?)package.Level("earth/hub")["ChunkLinks"]!["Data"]!["Links"]![0]!["Path"]);
    }

    [Fact]
    public void ALevelNamedLikeTheDefaultChunkIsLeftOut()
    {
        var mod = new TestMod(_project.Test, "MyMod");
        LevelChunk other;
        using (RetailWrites.AllowAll())
        {
            other = _project.Chunks.MakeLevel("levels/Default", mod.Package());
        }

        var package = _project.Saved();
        Assert.Equal(_project.Default.URI.ToString(), package.Json(PcFormat.IndexEntry)["Levels"]!["default"]!["Uri"]);
        Assert.Contains(package.Warnings, warning => warning.Contains(other.URI));
    }

    [Theory]
    [InlineData("levels/../../victim/notes")]
    [InlineData("levels/earth/What?")]
    public void AChunkWhoseFileWouldLeadElsewhereIsAProblem(string path)
    {
        var chunk = _project.Test.Add(new LevelChunk { AdditionalPath = path }, "loose", package: _project.Ps2);
        var package = _project.Make();
        Assert.Contains(package.Problems, problem => problem.Contains(chunk.URI));
        Assert.Equal(["default", "earth/beach", "earth/hub"], package.Levels.Keys.Order(StringComparer.Ordinal));
    }

    // A build takes none from there either
    [Theory]
    [InlineData(null)]
    [InlineData("levels")]
    [InlineData("startup/other")]
    public void AChunkOutsideALevelsFolderIsNoLevel(string? path)
    {
        var chunk = _project.Test.Add(new LevelChunk { AdditionalPath = path }, "loose", package: _project.Ps2);
        var package = _project.Saved();
        Assert.Contains(package.Warnings, warning => warning.Contains(chunk.URI));
        Assert.Equal(["default", "earth/beach", "earth/hub"], package.Levels.Keys.Order(StringComparer.Ordinal));
    }

    // A chunk of a project made on Windows
    [Fact]
    public void ALevelsPathIsTheSameWhateverTheSeparators()
    {
        Hub.AdditionalPath = "levels\\earth\\hub";
        _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        Assert.Contains("earth/hub", _project.Make().Levels.Keys);
    }

    [Theory]
    [InlineData("AssetData.ExitPointCount", "many")]
    [InlineData("AssetData.IntProperties[0", 4)]
    public void AnAssetWhoseOwnValuesDontReadIsAProblem(string path, object value)
    {
        _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        var crab = _project.AddObject("CRAB", 0x10);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, crab, path, JToken.FromObject(value));
        _project.Save();
        var package = _project.Make();
        Assert.Contains(package.Problems, problem => problem.Contains(crab.URI));
        Assert.Contains("Texture/Crate.png", package.Entries.Keys);
        Assert.Equal("GameObject/CRAB.json", (string?)package.Table("earth/beach")["Objects"]!["16"]);
    }

    [Fact]
    public void AnAssetWithOwnValuesThatDoesntReadIsAProblem()
    {
        _project.AddTexture("Crate", 0x1234, 0xFFFF0000);
        var crab = _project.AddObject("CRAB", 0x10);
        _project.Place(Hub, crab);
        _project.SetOwn(Hub, crab, "AssetData.ExitPointCount", 4);
        _project.Save();
        using (RetailWrites.AllowAll())
        {
            File.WriteAllText(crab.FullDataPath, "{ this isn't JSON");
        }

        var package = _project.Make();
        Assert.Contains(package.Problems, problem => problem.Contains(crab.URI));
        Assert.Contains("Texture/Crate.png", package.Entries.Keys);
        Assert.Contains("earth/beach", package.Levels.Keys);
    }

    // Two mods' objects of one ID, one of them what a level lists as its own of it: the other is another, under the ID builds give it
    [Fact]
    public void ALevelsOwnObjectIsNoOtherModsOfItsId()
    {
        var first = new TestMod(_project.Test, "a.first");
        var second = new TestMod(_project.Test, "b.second");
        var crab = _project.AddObject("Crab", 0x500, package: first.Package());
        _project.Place(Beach, crab);
        _project.Place(Beach, _project.AddObject("Lobster", 0x500, package: second.Package()), "Instance 1", 1);
        Beach.ItemVersions.Add(crab.URI);
        TestMod.InstallAll(first, second);
        _project.Test.Reopen();
        _project.Test.Manager.BuildProjectTree(follows: false);
        var package = _project.Make();
        Assert.Empty(package.Problems);
        var objects = ((JObject)package.Table("earth/beach")["Objects"]!).Properties().ToDictionary(entry => entry.Name, entry => (string?)entry.Value);
        Assert.Equal(["a.first/GameObject/Crab.json", "b.second/GameObject/Lobster.json"], objects.Values.Order(StringComparer.Ordinal));
        Assert.Equal("a.first/GameObject/Crab.json", objects[0x500.ToString()]);
        var instances = package.Level("earth/beach")["Layouts"]![0]!["ObjectInstance"]!.Select(instance => (string?)instance["Data"]!["ObjectId"]);
        Assert.Equal(["a.first/GameObject/Crab.json", "b.second/GameObject/Lobster.json"], instances);
    }

    // Linux takes names for files that Windows doesn't
    [Fact]
    public void AnEntryIsNamedTheWayEverySystemTakes()
    {
        var mod = new TestMod(_project.Test, "MyMod");
        _project.Place(Beach, _project.AddObject("Door: locked", 0x8001, package: mod.Package()));
        var package = _project.Saved();
        Assert.Equal(["MyMod/GameObject/Door_ locked.json"], package.Paths("MyMod"));
        Assert.Contains("MyMod/GameObject/Door_ locked.json", package.Table("earth/beach")["Objects"]!.Children<JProperty>().Select(entry => (string?)entry.Value));
    }

    [Fact]
    public void TheAssetsDataIsLetGoOf()
    {
        var crab = _project.AddObject("CRAB", 0x10);
        _project.Place(Beach, crab);
        _project.Place(Hub, crab, "Instance 1");
        _project.SetOwn(Hub, crab, "AssetData.ExitPointCount", 4);
        _project.Saved();
        Assert.Empty(_project.Test.AssetManager.GetAssets().Where(asset => asset.IsLoaded));
    }

    // What's stored of a material's shaders' types needn't be theirs, a build writes it of them
    [Fact]
    public void AMaterialsShaderTypesAreItsShaders()
    {
        var material = _project.AddMaterial("Shell", 0x4321, _project.AddTexture("Shell", 1, 0xFFFF0000).URI);
        var expected = ((IAsset)material).GetData<MaterialData>().DeriveActivatedShaders();
        Assert.NotEqual(expected, ((IAsset)material).GetData<MaterialData>().ActivatedShaders);
        Assert.Equal((ulong)expected, (ulong)_project.Saved().Json("Material/Shell.json")["ActivatedShaders"]!);
    }
}
