using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Pc.Mods;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Pc.Tests;

// What an install makes for the PC port of a game and mods put together: Mods.zip in the converted game's folder, of what differs from it alone, whole or the
// last one as it was
[Collection(ProjectCollection.Name)]
public sealed class PcTargetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab PC Tests", Guid.NewGuid().ToString("N"));
    private readonly PackagedProject _project = new("beach", "hub");
    private readonly PcTarget _target = new();
    private readonly GameObject _crab;
    private readonly OGI _model;
    private readonly Material _material;
    private readonly Texture _texture;

    public PcTargetTests()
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

    public void Dispose()
    {
        _project.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private LevelChunk Beach => _project.Levels["beach"];

    private LevelChunk Hub => _project.Levels["hub"];

    // The converted game's folder
    private string Game => Path.Combine(_root, "Game");

    private string Mods => Path.Combine(Game, PcFormat.ModsFile);

    private CachedRelease Release => new(Path.Combine(_root, "Cache"), TestMod.Ps2Pal);

    // The project as it is now is the game, converted into the folder
    private void Convert(JObject? tables = null)
    {
        Directory.CreateDirectory(Game);
        _project.Saved(tables: tables).Write(Path.Combine(Game, PcFormat.PackageFile));
        TestConvertedGame.WriteManifest(Game);
    }

    private static DiscIdentity Disc(string release = DiscRelease.Ps2Pal101)
    {
        var platform = release.StartsWith("xbox", StringComparison.Ordinal) ? GamePlatform.Xbox : GamePlatform.PS2;
        return new DiscIdentity(new DetectedRelease(platform, release, DiscRelease.NameOf(release), "SLES_525.68", TestMod.Ps2Pal.ExecutableSha256), TestMod.Ps2Pal.DiscSha256);
    }

    private static ModManifest Mod(string id, string version, params string[] dependencies) => new()
    {
        Id = id,
        Name = $"Mod {id}",
        Version = version,
        Packages = [id],
        Releases = [TestMod.Ps2Pal],
        Dependencies = dependencies.Select(dependency => new ModDependency(dependency, ">=0.0.0")).ToList()
    };

    private static InstallPlan Plan(params ModManifest[] mods) => InstallPlan.Resolve(new InstallRequest
    {
        Library = ModLibrary.Of(mods.Select(mod => new LibraryMod($"/library/{mod.Id}.ttmod", mod, null, 1000, DateTime.UnixEpoch))), Enabled = mods.Select(mod => mod.Id).ToList(), Disc = Disc()
    });

    // The project as it is now, installed into the folder
    private InstallOutcome Install(InstallPlan? plan = null, Action<InstallProgress>? progress = null, CancellationToken cancel = default)
    {
        _project.Save();
        return Made(plan, progress, cancel);
    }

    private InstallOutcome Made(InstallPlan? plan = null, Action<InstallProgress>? progress = null, CancellationToken cancel = default)
    {
        return _target.Make(new InstallRun(_project.Project, Release, plan ?? Plan(), [], Game, new InlineProgress<InstallProgress>(report => progress?.Invoke(report)), cancel));
    }

    private JObject ModJson => TestConvertedGame.Json(Mods, PcFormat.ModEntry);

    private void Paint(Texture texture, uint argb) => texture.SetData(TextureData.CreateSolidColor(texture, 16, argb));

    private void Own(string path, IAsset asset, JToken value) => _project.SetOwn(Hub, asset, path, value);

    // Nothing a stopped install left
    private void AssertNothingLeft()
    {
        Assert.Equal(["Mods.zip", "Resources.zip", "manifest.json"], Directory.EnumerateFileSystemEntries(Game).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Empty(Directory.Exists(Release.Folder) ? Directory.EnumerateFiles(Release.Folder, "*", SearchOption.AllDirectories) : []);
    }

    [Fact]
    public void NothingChangedIsModJsonAlone()
    {
        Convert();
        var outcome = Install();
        Assert.Equal(Mods, outcome.File);
        Assert.Empty(outcome.LeftOut);
        Assert.Equal(["mod.json"], TestConvertedGame.Entries(Mods));
        var expected = new JObject
        {
            ["Format"] = 2,
            ["Release"] = "ps2-pal-1.01",
            ["Base"] = TestConvertedGame.HashOf(TestConvertedGame.Read(Path.Combine(Game, PcFormat.PackageFile), PcFormat.IndexEntry)),
            ["Mods"] = new JArray(),
            ["LeftOut"] = new JArray(),
            ["Entries"] = new JObject(),
            ["Levels"] = new JObject()
        };
        Assert.Equal(expected.ToString(), ModJson.ToString());
        AssertNothingLeft();
    }

    [Fact]
    public void AChangedPictureIsItsEntryAndWhatTheIndexSaysOfIt()
    {
        Convert();
        Paint(_texture, 0xFF00FF00);
        Install(Plan(Mod("b.top", "2.1.0", "a.base"), Mod("a.base", "1.0.0")));
        Assert.Equal(["Texture/Shell.png", "mod.json"], TestConvertedGame.Entries(Mods));
        var picture = TestConvertedGame.Read(Mods, "Texture/Shell.png");
        Assert.Equal(File.ReadAllBytes(((IAsset)_texture).FullDataPath), picture);

        var said = ModJson;
        // In load order
        Assert.Equal(["a.base Mod a.base 1.0.0", "b.top Mod b.top 2.1.0"], said["Mods"]!.Select(mod => $"{mod["Id"]} {mod["Name"]} {mod["Version"]}"));
        var entry = Assert.Single(((JObject)said["Entries"]!).Properties());
        Assert.Equal("Texture/Shell.png", entry.Name);
        Assert.Equal(new JObject
        {
            ["Kind"] = "Texture",
            ["Hash"] = TestConvertedGame.HashOf(picture),
            ["Size"] = picture.Length,
            ["IDs"] = new JArray(0x1234),
            ["Uris"] = new JObject { [_texture.URI.ToString()] = new JArray() },
            ["Levels"] = new JArray("earth/beach", "earth/hub")
        }.ToString(), entry.Value.ToString());
        Assert.Empty((JObject)said["Levels"]!);
    }

    [Fact]
    public void ALevelsOwnValueIsThatLevelsEntriesAndItsFile()
    {
        Convert();
        Own("AssetData.Shaders[0].TextureId", _material, PackagedProject.LinkTo(_project.AddTexture("Gold", 0x9, 0xFFFFFF00)));
        Install();
        string[] expected =
        [
            "Levels/earth/hub.json", "Mods/GameObject/CRAB_earth_hub.json", "Mods/Material/Shell_earth_hub.json", "Mods/OGI/Crab Model_earth_hub.tlm", "Mods/Texture/Gold.png", "mod.json"
        ];
        Assert.Equal(expected, TestConvertedGame.Entries(Mods));
        // The level's whole file
        var level = TestConvertedGame.Json(Mods, "Levels/earth/hub.json");
        Assert.Equal("Mods/GameObject/CRAB_earth_hub.json", (string?)level["Resources"]!["Objects"]!["16"]);
        Assert.Equal("Mods/GameObject/CRAB_earth_hub.json", (string?)level["Layouts"]![0]!["ObjectInstance"]![0]!["Data"]!["ObjectId"]);
        Assert.Equal("earth/hub", (string?)level["Path"]);
        var said = ModJson;
        Assert.Equal(["earth/hub"], said["Entries"]!["Mods/Material/Shell_earth_hub.json"]!["Uris"]![_material.URI.ToString()]!.Texts());
        var told = Assert.Single(((JObject)said["Levels"]!).Properties());
        Assert.Equal(("earth/hub", TestConvertedGame.HashOf(TestConvertedGame.Read(Mods, "Levels/earth/hub.json")), Hub.URI.ToString()),
            (told.Name, (string)told.Value["Hash"]!, (string)told.Value["Uri"]!));
    }

    [Fact]
    public void AModsOwnAssetsAndTheLevelTheyreInAreInIt()
    {
        Convert();
        var mod = new TestMod(_project.Test, "gold.mod");
        var texture = _project.AddTexture("Gold", 0x9, 0xFFFFFF00, mod.Package());
        var material = _project.AddMaterial("Gold", 0x9, texture.URI, mod.Package());
        var crab = _project.AddObject("GOLD CRAB", 0x8001, data => data.ModelSlots.Add(new ModelSlot { Ogi = _model.URI }), mod.Package());
        _project.Place(Beach, crab, "Instance 2", 2);
        Assert.NotNull(material);
        Install();
        Assert.Equal(["Levels/earth/beach.json", "gold.mod/GameObject/GOLD CRAB.json", "gold.mod/Material/Gold.json", "gold.mod/Texture/Gold.png", "mod.json"], TestConvertedGame.Entries(Mods));
        var level = TestConvertedGame.Json(Mods, "Levels/earth/beach.json");
        // What the level has of the game is in the converted game's package
        Assert.Equal(["GameObject/CRAB.json", "gold.mod/GameObject/GOLD CRAB.json"], ((JObject)level["Resources"]!["Objects"]!).Properties().Select(entry => (string?)entry.Value));
        Assert.Equal([0x8001u], ModJson["Entries"]!["gold.mod/GameObject/GOLD CRAB.json"]!["IDs"]!.Values<uint>());
    }

    [Fact]
    public void ANewLevelIsItsFile()
    {
        Convert();
        using (RetailWrites.AllowAll())
        {
            _project.Place(_project.Chunks.MakeLevel("levels/mods/cave", _project.Ps2), _crab, "Instance 2");
        }

        Install();
        Assert.Equal(["Collision/mods/cave.tlm", "Levels/mods/cave.json", "mod.json"], TestConvertedGame.Entries(Mods));
        Assert.Equal(["mods/cave"], ((JObject)ModJson["Levels"]!).Properties().Select(level => level.Name));
    }

    // Every install writes the whole of it: what the last one had is gone, and the same mods are the same bytes
    [Fact]
    public void EveryInstallReplacesTheLastOnes()
    {
        Convert();
        Paint(_texture, 0xFF00FF00);
        Install();
        var first = File.ReadAllBytes(Mods);
        Made();
        Assert.Equal(first, File.ReadAllBytes(Mods));

        Paint(_texture, 0xFFFF0000);
        Install();
        Assert.Equal(["mod.json"], TestConvertedGame.Entries(Mods));
        AssertNothingLeft();
    }

    [Fact]
    public void WhatTheEntriesHoldIsStoredTheWayThePackageIs()
    {
        Convert();
        Paint(_texture, 0xFF00FF00);
        ((IAsset)_crab).GetData<GameObjectData>().ExitPointCount = 7;
        Install();
        var file = File.ReadAllBytes(Mods);
        using var zip = System.IO.Compression.ZipFile.OpenRead(Mods);
        Assert.All(zip.Entries, entry => Assert.Equal(new DateTime(1980, 1, 1), entry.LastWriteTime.DateTime));
        // A stored entry's data can be mapped
        var offset = 0;
        var stored = 0;
        while (BitConverter.ToUInt32(file, offset) == 0x04034B50)
        {
            var data = offset + 30 + BitConverter.ToUInt16(file, offset + 26) + BitConverter.ToUInt16(file, offset + 28);
            if (BitConverter.ToUInt16(file, offset + 8) == 0)
            {
                Assert.Equal(0, data % 64);
                stored++;
            }

            offset = data + BitConverter.ToInt32(file, offset + 18);
        }

        Assert.Equal(1, stored);
    }

    // Spoken sounds are named by the languages of the converted game's executable, which are in its package
    [Fact]
    public void SpokenSoundsAreNamedByTheConvertedGamesLanguages()
    {
        var hello = _project.AddSound<SoundEffectEN>("Hello", 0x40);
        _project.Place(Beach, _project.AddObject("PARROT", 0x11, parrot => parrot.SoundSlots.Add(hello.URI)), "Instance 2", 2);
        Convert(new JObject { ["Languages"] = new JArray("American") });
        Assert.Contains("SoundEffect/American/Hello.wav", TestConvertedGame.Entries(Path.Combine(Game, PcFormat.PackageFile)));

        Install();
        Assert.Equal(["mod.json"], TestConvertedGame.Entries(Mods));

        hello.LoopEnd = 140;
        Install();
        Assert.Equal(["SoundEffect/American/Hello.wav", "mod.json"], TestConvertedGame.Entries(Mods));
    }

    // What can't be made stops the install, named, and the last Mods.zip is still there
    [Fact]
    public void WhatCantBeMadeFailsTheInstall()
    {
        Convert();
        Paint(_texture, 0xFF00FF00);
        Install();
        var last = File.ReadAllBytes(Mods);
        var graphs = Enumerable.Range(0, 7).Select(index => _project.AddGraph($"COM_BROKEN_{index}", 0x11 + (uint)index * 2)).ToList();
        _project.Save();
        using (RetailWrites.AllowAll())
        {
            graphs.ForEach(graph => File.WriteAllText(((IAsset)graph).FullDataPath, "this is no script"));
        }

        var failure = Assert.Throws<ModInstallException>(() => Made());

        Assert.Equal(InstallPhase.Package, failure.Phase);
        var lines = failure.Message.Split('\n');
        Assert.Equal("The mods can't be made into the PC port's files:", lines[0]);
        Assert.Equal(5, lines.Count(line => line.StartsWith("res://PS2/BehaviourGraph/COM_BROKEN_", StringComparison.Ordinal)));
        Assert.Equal("and 2 more, see the log", lines[^1]);
        Assert.Equal(last, File.ReadAllBytes(Mods));
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("Textures")]
    [InlineData("Writing Mods.zip")]
    public void ACancelledInstallLeavesTheLastOne(string at)
    {
        Convert();
        Install();
        var last = File.ReadAllBytes(Mods);
        Paint(_texture, 0xFF00FF00);
        using var cancel = new CancellationTokenSource();

        Assert.ThrowsAny<OperationCanceledException>(() => Install(progress: report =>
        {
            if (report.Step == at)
            {
                cancel.Cancel();
            }
        }, cancel: cancel.Token));

        Assert.Equal(last, File.ReadAllBytes(Mods));
        AssertNothingLeft();
    }

    [Fact]
    public void AFileThatCantBeReplacedIsTold()
    {
        Convert();
        // Nothing takes a folder's place
        Directory.CreateDirectory(Path.Combine(Mods, "other"));

        var failure = Assert.Throws<ModInstallException>(() => Install());

        Assert.Equal(InstallPhase.Package, failure.Phase);
        Assert.StartsWith($"{Mods} can't be replaced (", failure.Message);
        Assert.EndsWith("): is the game running?", failure.Message);
        AssertNothingLeft();
    }

    // The folder could have been converted into again while the install got there
    [Fact]
    public void TheFolderIsLookedAtAgain()
    {
        Convert();
        TestConvertedGame.WriteManifest(Game, change: manifest => manifest["Steps"]!["Assets"]!["State"] = "Failed");

        var failure = Assert.Throws<ModInstallException>(() => Made());

        Assert.Equal((InstallPhase.Package, "Not all of the game's assets were converted into the folder: convert the game again"), (failure.Phase, failure.Message));
        Assert.False(File.Exists(Mods));
    }

    // Converted again while Mods.zip was made: what that was made over isn't there any more
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGameConvertedAgainMeanwhileTakesNothing(bool isWhole)
    {
        Convert();
        Install();
        var last = File.ReadAllBytes(Mods);
        Paint(_texture, 0xFF00FF00);

        var failure = Assert.Throws<ModInstallException>(() => Install(progress: report =>
        {
            if (report.Step != "Writing Mods.zip")
            {
                return;
            }

            if (!isWhole)
            {
                TestConvertedGame.WriteManifest(Game, change: manifest => manifest["Steps"]!["Assets"]!["State"] = "Failed");
                return;
            }

            Directory.Delete(Game, true);
            TestConvertedGame.Make(Game);
            File.WriteAllBytes(Mods, last);
        }));

        Assert.StartsWith("The game was converted into the folder again while Mods.zip was made: install the mods once more", failure.Message);
        Assert.Equal(last, File.ReadAllBytes(Mods));
        AssertNothingLeft();
    }

    [Fact]
    public void TheStepsAreThePackagesPhase()
    {
        Convert();
        var reports = new List<InstallProgress>();
        Install(progress: reports.Add);
        Assert.All(reports, report => Assert.Equal(InstallPhase.Package, report.Phase));
        Assert.Equal("Reading the converted game", reports[0].Step);
        Assert.Equal("Writing Mods.zip", reports[^1].Step);
        Assert.Contains(reports, report => report.Step.StartsWith("Levels: ", StringComparison.Ordinal) && report.Fraction > 0.9);
        Assert.Equal("Making the PC port's files", InstallProgress.NameOf(InstallPhase.Package));
    }

    [Fact]
    public void AnOutputIsAConvertedGameOfTheDiscsRelease()
    {
        TestConvertedGame.Make(Game);
        var disc = Path.Combine(_root, "Game.iso");
        Assert.Equal("Mods.zip", _target.Name);
        Assert.True(_target.ReadsOutput);
        Assert.Null(_target.WhyNotOutput(Plan(), disc, Game));
        Assert.Equal("Choose the folder the game was converted into", _target.WhyNotOutput(Plan(), disc, " "));
        Assert.Equal("The folder isn't there: choose the folder the game was converted into", _target.WhyNotOutput(Plan(), disc, Path.Combine(_root, "Other")));

        InstallPlan On(string release) => InstallPlan.Resolve(new InstallRequest { Library = ModLibrary.Empty, Disc = Disc(release) });
        Assert.Equal("The folder's game is PS2 PAL 1.01, the disc the mods are installed on is PS2 NTSC 2.00: choose the folder that disc was converted into",
            _target.WhyNotOutput(On(DiscRelease.Ps2Ntsc200), disc, Game));
        Assert.Equal("The PC port takes the PS2 version's mods, the disc is Xbox PAL", _target.WhyNotOutput(On(DiscRelease.XboxPal), disc, Game));
        // Nothing an install reads is written
        Assert.Equal("Mods.zip can't be written into the folder of the game's files it's made of", _target.WhyNotOutput(Plan(), _root, Game));
        // Without a disc yet the plan says so itself
        Assert.Null(_target.WhyNotOutput(InstallPlan.Resolve(new InstallRequest { Library = ModLibrary.Empty }), string.Empty, Game));
    }

    [Fact]
    public void TheRoomItNeedsIsThePackagesAndTheMods()
    {
        TestConvertedGame.Make(Game);
        var data = Path.Combine(_root, "Data");
        var request = new ModInstallRequest { Plan = Plan(Mod("a.one", "1.0.0"), Mod("b.two", "1.0.0")), Disc = "Game.iso", Target = _target, Output = Game, DataFolder = data };
        Assert.Equal([(data, new FileInfo(Path.Combine(Game, PcFormat.PackageFile)).Length), (Game, 2000L)], _target.RoomNeeded(request, 1L << 40));
    }

    // What the port takes nothing of is told by the install and in mod.json, the rest is in it
    [Fact]
    public void WhatsLeftOutIsTold()
    {
        Convert();
        Paint(_texture, 0xFF00FF00);
        _project.Save();
        var bubbles = new TestMod(_project.Test, "bubble.mod");
        _project.Test.Add(new Bubble(), "Round", 1, bubbles.Package());
        _project.Test.Add(new Bubble(), "Rounder", 2, bubbles.Package());
        var engine = LeftOutTests.Mod("moon.engine", LeftOutTests.Engine('1'));

        var outcome = Made(Plan(engine));

        string[] expected = ["Mod moon.engine's engine changes: the PC port has its own code", "bubble.mod's Bubble assets: the PC port doesn't know them"];
        Assert.Equal(expected, outcome.LeftOut);
        Assert.Equal(expected, ModJson["LeftOut"]!.Texts());
        Assert.Equal(["Texture/Shell.png", "mod.json"], TestConvertedGame.Entries(Mods));
    }

    // An asset of a type TT Lab doesn't have, as plugins have
    private sealed class Bubble : SerializableAsset
    {
        public override UInt32 Section => 0;

        public override AbstractAssetData GetData() => throw new NotSupportedException();
    }
}
