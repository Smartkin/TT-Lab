using TT_Lab.Assets;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc.Tests;

// Which path every content gets: the same one where they're the same, others where they differ, the base's where a package goes over one
public sealed class PackagePathTests
{
    private readonly PackagePaths _paths = new();

    private static Content ContentOf(string text) => ContentStore.ContentOf(System.Text.Encoding.UTF8.GetBytes(text));

    private static AssetContent Make(string uri, string content, string? level = null, string kind = "Texture", string extension = ".png")
    {
        var name = uri[(uri.LastIndexOf('/') + 1)..];
        var retail = uri.StartsWith("res://PS2/") || uri.StartsWith("res://Global PS2/");
        return new AssetContent(uri, level, ContentOf(content), kind, retail ? $"{kind}/{name}" : uri["res://".Length..], extension, Origin.Of(new LabURI(uri)));
    }

    private void Assign(bool shared, params AssetContent[] contents) => new PathBook(null).Assign(contents, shared, _paths);

    private static PackageBase BaseOf(params (string Path, string Kind, string Content, (string Uri, string[] Levels)[] Uris)[] entries)
    {
        var index = new PackageIndex { ReleaseId = "ps2-pal-1.01" };
        foreach (var (path, kind, content, uris) in entries)
        {
            var entry = new PackageIndex.Entry(path, kind, ContentOf(content));
            foreach (var (uri, levels) in uris)
            {
                entry.Uris[uri] = new SortedSet<string>(levels, StringComparer.Ordinal);
            }

            index.Entries.Add(entry);
        }

        return new PackageBase(index, "base");
    }

    [Fact]
    public void AnOriginIsThePackageAndTheLevel()
    {
        Assert.Equal(new Origin(0, ""), Origin.Of(new LabURI("res://Global PS2/startup/default/CollisionSurface/Layout_7/SURF")));
        Assert.Equal(new Origin(1, ""), Origin.Of(new LabURI("res://PS2/Texture/Sand")));
        Assert.Equal(new Origin(2, "earth/hub/beach"), Origin.Of(new LabURI("res://PS2/levels/earth/hub/beach/Texture/Sand")));
        Assert.Equal(new Origin(3, ""), Origin.Of(new LabURI("res://MyMod/Texture/Sand")));
    }

    [Fact]
    public void ThePictureOfEveryLevelIsOneEntryAndOthersOfTheNameGetTheirLevel()
    {
        Assign(true,
            Make("res://PS2/levels/earth/hub/beach/Texture/Sand", "yellow"),
            Make("res://PS2/levels/earth/hub/pier/Texture/Sand", "yellow"),
            Make("res://PS2/levels/ice/hub/Texture/Sand", "white"),
            Make("res://PS2/levels/earth/cavern/Texture/Dune", "yellow"),
            Make("res://PS2/Texture/Crash", "fur"));
        Assert.Equal("Texture/Crash.png", _paths["res://PS2/Texture/Crash", null]);
        // The first of them in the levels' order names it
        Assert.Equal("Texture/Dune.png", _paths["res://PS2/levels/earth/cavern/Texture/Dune", null]);
        Assert.Equal("Texture/Dune.png", _paths["res://PS2/levels/earth/hub/beach/Texture/Sand", null]);
        Assert.Equal("Texture/Dune.png", _paths["res://PS2/levels/earth/hub/pier/Texture/Sand", null]);
        Assert.Equal("Texture/Sand.png", _paths["res://PS2/levels/ice/hub/Texture/Sand", null]);
    }

    // The game reuses IDs for other pictures: the names TT Lab gives them are the same, the pictures aren't
    [Fact]
    public void PicturesOfOneNameAreEntriesOfTheirOwn()
    {
        Assign(true,
            Make("res://PS2/Texture/Texture DF14B867", "a"),
            Make("res://PS2/levels/earth/hub/hubd/Texture/Texture DF14B867", "b"),
            Make("res://PS2/levels/school/crash/crgpa04/Texture/Texture DF14B867", "c"),
            Make("res://PS2/levels/school/crash/crgpa05/Texture/Texture DF14B867", "c"));
        Assert.Equal("Texture/Texture DF14B867.png", _paths["res://PS2/Texture/Texture DF14B867", null]);
        Assert.Equal("Texture/Texture DF14B867_earth_hub_hubd.png", _paths["res://PS2/levels/earth/hub/hubd/Texture/Texture DF14B867", null]);
        Assert.Equal("Texture/Texture DF14B867_school_crash_crgpa04.png", _paths["res://PS2/levels/school/crash/crgpa04/Texture/Texture DF14B867", null]);
        Assert.Equal("Texture/Texture DF14B867_school_crash_crgpa04.png", _paths["res://PS2/levels/school/crash/crgpa05/Texture/Texture DF14B867", null]);
    }

    [Fact]
    public void NamesThatOnlyDifferInCaseAreTheSame()
    {
        Assign(true, Make("res://Global PS2/Texture/sand", "a"), Make("res://PS2/Texture/Sand", "b"));
        Assert.Equal("Texture/sand.png", _paths["res://Global PS2/Texture/sand", null]);
        Assert.Equal("Texture/Sand_2.png", _paths["res://PS2/Texture/Sand", null]);
    }

    // A model that draws another picture in some levels
    [Fact]
    public void ALevelsVersionIsAnEntryOfItsOwn()
    {
        Assign(false,
            Make("res://PS2/OGI/Ball", "grey", null, "OGI", ".tlm"),
            Make("res://PS2/OGI/Ball", "grey", "earth/a", "OGI", ".tlm"),
            Make("res://PS2/OGI/Ball", "black", "ice/a", "OGI", ".tlm"),
            Make("res://PS2/OGI/Ball", "black", "ice/b", "OGI", ".tlm"),
            // The same content of another asset stays the other's
            Make("res://PS2/OGI/Stone", "grey", null, "OGI", ".tlm"));
        Assert.Equal("OGI/Ball.tlm", _paths["res://PS2/OGI/Ball", null]);
        Assert.Equal("OGI/Ball.tlm", _paths["res://PS2/OGI/Ball", "earth/a"]);
        Assert.Equal("OGI/Ball_ice_a.tlm", _paths["res://PS2/OGI/Ball", "ice/a"]);
        Assert.Equal("OGI/Ball_ice_a.tlm", _paths["res://PS2/OGI/Ball", "ice/b"]);
        Assert.Equal("OGI/Stone.tlm", _paths["res://PS2/OGI/Stone", null]);
        Assert.Equal([("res://PS2/OGI/Ball", "ice/a", "OGI/Ball_ice_a.tlm"), ("res://PS2/OGI/Ball", "ice/b", "OGI/Ball_ice_a.tlm")],
            _paths.All().Where(path => path.Level != null).OrderBy(path => path.Level).Select(path => (path.Uri, path.Level!, path.Path)));
    }

    [Fact]
    public void OtherPackagesAssetsAreUnderTheirPackage()
    {
        Assign(true, Make("res://PS2/Texture/Sand", "a"), Make("res://coolmod/Texture/Sand", "b"), Make("res://coolmod/Texture/Copy", "a"));
        Assert.Equal("Texture/Sand.png", _paths["res://PS2/Texture/Sand", null]);
        Assert.Equal("coolmod/Texture/Sand.png", _paths["res://coolmod/Texture/Sand", null]);
        Assert.Equal("Texture/Sand.png", _paths["res://coolmod/Texture/Copy", null]);
    }

    [Fact]
    public void AChangedAssetKeepsItsPathOverABase()
    {
        var package = BaseOf(("Texture/Sand.png", "Texture", "old", [("res://PS2/Texture/Sand", [])]), ("Texture/Crash.png", "Texture", "fur", [("res://PS2/Texture/Crash", [])]));
        new PathBook(package).Assign([Make("res://PS2/Texture/Sand", "new"), Make("res://PS2/Texture/Crash", "fur"), Make("res://coolmod/Texture/Hat", "hat")], true, _paths);
        Assert.Equal("Texture/Sand.png", _paths["res://PS2/Texture/Sand", null]);
        Assert.Equal("Texture/Crash.png", _paths["res://PS2/Texture/Crash", null]);
        Assert.Equal("coolmod/Texture/Hat.png", _paths["res://coolmod/Texture/Hat", null]);
    }

    // A mod changes one level's copy of a picture ten share: the others keep the base's
    [Fact]
    public void OneLevelsChangeOfWhatLevelsShareGetsAPathOfItsOwn()
    {
        var uris = Enumerable.Range(0, 4).Select(level => $"res://PS2/levels/earth/{level}/Texture/Sand").ToList();
        var package = BaseOf(("Texture/Sand.png", "Texture", "yellow", uris.Select(uri => (uri, Array.Empty<string>())).ToArray()));
        new PathBook(package).Assign(uris.Select((uri, level) => Make(uri, level == 2 ? "red" : "yellow")), true, _paths);
        Assert.Equal(["Texture/Sand.png", "Texture/Sand.png", "Mods/Texture/Sand_earth_2.png", "Texture/Sand.png"], uris.Select(uri => _paths[uri, null]));
    }

    [Fact]
    public void EveryLevelsChangeIsTheSameEntryStill()
    {
        var uris = Enumerable.Range(0, 3).Select(level => $"res://PS2/levels/earth/{level}/Texture/Sand").ToList();
        var package = BaseOf(("Texture/Sand.png", "Texture", "yellow", uris.Select(uri => (uri, Array.Empty<string>())).ToArray()));
        new PathBook(package).Assign(uris.Select(uri => Make(uri, "red")), true, _paths);
        Assert.All(uris, uri => Assert.Equal("Texture/Sand.png", _paths[uri, null]));
    }

    [Fact]
    public void ContentTheBaseHasTakesItsPath()
    {
        var package = BaseOf(("Texture/Sand.png", "Texture", "yellow", [("res://PS2/Texture/Sand", [])]), ("Texture/Snow.png", "Texture", "white", [("res://PS2/levels/ice/a/Texture/Snow", [])]));
        new PathBook(package).Assign([Make("res://PS2/Texture/Sand", "yellow"), Make("res://PS2/levels/ice/a/Texture/Snow", "yellow"), Make("res://coolmod/Texture/Beach", "yellow")], true, _paths);
        Assert.Equal("Texture/Sand.png", _paths["res://coolmod/Texture/Beach", null]);
        // The base's path of the level's picture is now the other picture's
        Assert.Equal("Texture/Snow.png", _paths["res://PS2/levels/ice/a/Texture/Snow", null]);
    }

    [Fact]
    public void ABasesVersionsStayTheLevels()
    {
        var package = BaseOf(("OGI/Ball.tlm", "OGI", "grey", [("res://PS2/OGI/Ball", [])]), ("OGI/Ball_ice_a.tlm", "OGI", "black", [("res://PS2/OGI/Ball", ["ice/a", "ice/b"])]));
        new PathBook(package).Assign([
            Make("res://PS2/OGI/Ball", "grey", null, "OGI", ".tlm"), Make("res://PS2/OGI/Ball", "black", "ice/a", "OGI", ".tlm"),
            Make("res://PS2/OGI/Ball", "green", "ice/b", "OGI", ".tlm"), Make("res://PS2/OGI/Ball", "blue", "ice/c", "OGI", ".tlm")
        ], false, _paths);
        Assert.Equal("OGI/Ball.tlm", _paths["res://PS2/OGI/Ball", null]);
        Assert.Equal("OGI/Ball_ice_a.tlm", _paths["res://PS2/OGI/Ball", "ice/a"]);
        Assert.Equal("Mods/OGI/Ball_ice_b.tlm", _paths["res://PS2/OGI/Ball", "ice/b"]);
        Assert.Equal("Mods/OGI/Ball_ice_c.tlm", _paths["res://PS2/OGI/Ball", "ice/c"]);
    }

    [Fact]
    public void NamesNeverTakeABasesPath()
    {
        var package = BaseOf(("coolmod/Texture/Hat.png", "Texture", "x", []));
        new PathBook(package).Assign([Make("res://coolmod/Texture/Hat", "y")], true, _paths);
        Assert.Equal("coolmod/Texture/Hat_2.png", _paths["res://coolmod/Texture/Hat", null]);
    }

    [Fact]
    public void AnIndexReadsBackAsItWas()
    {
        var index = new PackageIndex { ReleaseId = "ps2-pal-1.01" };
        var entry = new PackageIndex.Entry("OGI/Ball.tlm", "OGI", ContentOf("grey"));
        entry.Ids.UnionWith([5, 7]);
        entry.Uris["res://PS2/OGI/Ball"] = ["ice/a"];
        entry.Levels.Add("ice/a");
        index.Entries.Add(entry);
        index.Levels.Add(new PackageIndex.Level("ice/a", "res://PS2/levels/ice/a/a", ContentOf("level")));
        var read = PackageIndex.Parse(index.ToJson());
        Assert.Equal(index.ToJson().ToString(), read.ToJson().ToString());
        var package = new PackageBase(read, "hash");
        Assert.Equal("OGI/Ball.tlm", package.PathOf("res://PS2/OGI/Ball", "ice/a"));
        Assert.Null(package.PathOf("res://PS2/OGI/Ball", null));
        Assert.Equal(ContentOf("level").Hash, package.HashOfLevel("ice/a"));
        var other = index.ToJson();
        other["Format"] = 1;
        Assert.Throws<InvalidDataException>(() => PackageIndex.Parse(other));
    }

    [Theory]
    [InlineData("res://PS2/../../Outside")]
    [InlineData("res://PS2/./Here")]
    [InlineData("res://../Outside")]
    [InlineData("res://PS2/.. /Outside")]
    public void AUriCantLeadOutOfThePackage(string uri)
    {
        Assert.NotNull(EntryNames.WhyNotPath(uri));
        Assert.Throws<InvalidOperationException>(() => EntryNames.PathOf(uri));
    }

    // Windows can't have files of some names, and what's a separator there is a letter of a name elsewhere
    [Theory]
    [InlineData("res://MyMod/levels/earth/cave/Material/Rock", "MyMod/levels/earth/cave/Material/Rock")]
    [InlineData("res://P//Name", "P/Name")]
    [InlineData("res://P/Door: locked", "P/Door_ locked")]
    [InlineData("res://P/a\\..\\b", "P/a_.._b")]
    [InlineData("res://P/What?*<>|\"\t", "P/What_______")]
    [InlineData("res://P/Dot./Name ", "P/Dot_/Name_")]
    [InlineData("res://P/con/aux.txt", "P/con_/aux_.txt")]
    [InlineData("res://P/console", "P/console")]
    public void AUriIsItsPath(string uri, string path)
    {
        Assert.Null(EntryNames.WhyNotPath(uri));
        Assert.Equal(path, EntryNames.PathOf(uri));
        Assert.True(path.Split('/').All(EntryNames.IsPlain));
    }

    [Fact]
    public void ALanguagesFolderIsTheLastOne()
    {
        Assert.Equal("SoundEffect/French/Hello.wav", EntryNames.WithLanguage("SoundEffect/{language}/Hello.wav", "French"));
        Assert.Equal("French/{language}/Hello.wav", EntryNames.WithoutLanguage("French/French/Hello.wav", "French"));
        Assert.Null(EntryNames.WithoutLanguage("French/Hello/Hello.wav", "French"));
        Assert.Null(EntryNames.WithoutLanguage("Hello.wav", "French"));
    }

    [Fact]
    public void APathIsTakenWhateverItsCase()
    {
        var book = new PathBook(null);
        Assert.Null(book.Take("Language/Code/English.txt"));
        Assert.Equal("Language/Code/English.txt", book.Take("language/code/english.txt"));
    }
}
