using Newtonsoft.Json.Linq;
using TT_Lab.Discs;
using TT_Lab.Pc.Mods;
using TT_Lab.Pc.Packaging;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Pc.Tests;

// Which folders mods go into: the game's, all of its assets converted and as the conversion left them, each other one refused with why for the player
public sealed class ConvertedGameTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab PC Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private static DetectedRelease Release(string id) => new(GamePlatform.PS2, id, DiscRelease.NameOf(id), "SLES_525.68", new string('a', 64));

    private string? WhyNot()
    {
        var why = ConvertedGame.WhyNot(_folder, out var game);
        Assert.Equal(why == null, game != null);
        return why;
    }

    private string? WhyNot(Action<JObject> change)
    {
        TestConvertedGame.Make(_folder, change: change);
        return WhyNot();
    }

    [Fact]
    public void AConvertedGameTakesMods()
    {
        TestConvertedGame.Make(_folder);
        // Neither its music nor its videos have to be there
        Assert.Null(ConvertedGame.WhyNot(_folder, out var game));
        Assert.Equal(Path.Combine(_folder, PcFormat.PackageFile), game!.PackageFile);
        Assert.Null(game.WhyNotOf(Release(DiscRelease.Ps2Pal101)));
        Assert.Equal("The folder's game is PS2 PAL 1.01, the disc the mods are installed on is PS2 NTSC 1.00: choose the folder that disc was converted into",
            game.WhyNotOf(Release(DiscRelease.Ps2Ntsc100)));
    }

    [Fact]
    public void AFolderThatIsntThere()
    {
        Assert.Equal("The folder isn't there: choose the folder the game was converted into", WhyNot());
    }

    [Fact]
    public void AFolderOfOtherFiles()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "nothing");
        Assert.Equal("No game was converted into the folder: convert the game's disc into it with TT Lab Converter first", WhyNot());
    }

    [Fact]
    public void AConversionThatDidntFinish()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, ".tt-lab-converter"), "{}");
        Assert.Equal("The conversion into the folder didn't finish: convert the game again", WhyNot());
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("[]")]
    [InlineData("{ \"Id\": \"a.mod\" }")]
    [InlineData("{ \"Format\": 2, \"Converter\": \"2.0.0\", \"Source\": \"disc\", \"Steps\": {} }")]
    [InlineData("{ \"Format\": \"two\", \"Converter\": \"2.0.0\", \"Source\": {}, \"Steps\": {} }")]
    [InlineData("{ \"Format\": null, \"Converter\": \"2.0.0\", \"Source\": {}, \"Steps\": {} }")]
    [InlineData("{ \"Format\": 2, \"Converter\": \"2.0.0\", \"Source\": {}, \"Steps\": { \"Assets\": { \"State\": \"Done\" } } }")]
    [InlineData("{ \"Format\": 2, \"Converter\": \"2.0.0\", \"Source\": {}, \"Steps\": { \"Assets\": { \"State\": \"Done\" } }, \"Package\": { \"Index\": \"0\" } }")]
    [InlineData("{ \"Format\": 2, \"Converter\": \"2.0.0\", \"Source\": {}, \"Steps\": { \"Assets\": { \"State\": \"Done\" } }, \"Package\": { \"Source\": { \"Kind\": {} } } }")]
    [InlineData("{ \"Format\": 2, \"Converter\": \"2.0.0\", \"Source\": { \"Kind\": \"disc\" }, \"Steps\": { \"Assets\": { \"State\": [] } } }")]
    public void AManifestOfSomethingElse(string text)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, TestConvertedGame.ManifestFile), text);
        Assert.Equal("The folder's manifest.json isn't a converted game's: choose the folder the game was converted into", WhyNot());
    }

    [Fact]
    public void AManifestThatCantBeRead()
    {
        TestConvertedGame.Make(_folder);
        using var held = new FileStream(Path.Combine(_folder, TestConvertedGame.ManifestFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.StartsWith("The folder's manifest.json can't be read: ", WhyNot());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AnotherFormat(int format)
    {
        Assert.Equal($"The folder's game was converted by another version of TT Lab Converter (format {format}, mods go into format 2): convert the game again with this version's",
            WhyNot(manifest => manifest["Format"] = format));
    }

    [Fact]
    public void AConvertedProject()
    {
        Assert.Equal("The folder's game was converted from the TT Lab project Crabs, mods go over the game itself: convert the game's disc", WhyNot(manifest =>
        {
            manifest["Package"]!["Source"]!["Kind"] = "project";
            manifest["Package"]!["Source"]!["Project"] = "Crabs";
        }));
    }

    // The folder's last conversion made something else, the package stays what it was made of
    [Fact]
    public void AConvertedGameWhoseMusicIsAProjects()
    {
        Assert.Null(WhyNot(manifest =>
        {
            manifest["Source"]!["Kind"] = "project";
            manifest["Source"]!["Project"] = "Crabs";
        }));
    }

    [Fact]
    public void AssetsThatFailed()
    {
        Assert.Equal("Not all of the game's assets were converted into the folder: convert the game again", WhyNot(manifest => manifest["Steps"]!["Assets"]!["State"] = "Failed"));
    }

    [Fact]
    public void AssetsLeftOut()
    {
        Assert.Equal("The conversion into the folder left the game's assets out: convert them too", WhyNot(manifest => manifest["Steps"]!["Assets"]!["State"] = "Skipped"));
    }

    [Fact]
    public void NoAssetsAtAll()
    {
        Assert.Equal("The conversion into the folder left the game's assets out: convert them too", WhyNot(manifest =>
        {
            ((JObject)manifest["Steps"]!).Remove("Assets");
            manifest["Package"] = null;
        }));
    }

    [Fact]
    public void AMissingPackage()
    {
        TestConvertedGame.Make(_folder);
        File.Delete(Path.Combine(_folder, TestConvertedGame.PackageFile));
        Assert.Equal("The folder has no Resources.zip: convert the game again", WhyNot());
    }

    [Fact]
    public void APackageThatIsntOne()
    {
        TestConvertedGame.Make(_folder);
        File.WriteAllText(Path.Combine(_folder, TestConvertedGame.PackageFile), "not a ZIP file");
        var why = WhyNot();
        Assert.StartsWith("The folder's Resources.zip can't be read (Resources.zip isn't a package of this converter: ", why);
        Assert.EndsWith("): convert the game again", why);
    }

    [Fact]
    public void APackageWithoutAnIndex()
    {
        TestConvertedGame.Make(_folder);
        var file = Path.Combine(_folder, TestConvertedGame.PackageFile);
        File.Delete(file);
        using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create))
        {
            zip.CreateEntry("Tables.json");
        }

        Assert.Equal("The folder's Resources.zip can't be read (Resources.zip isn't a package of this converter: it has no Index.json): convert the game again", WhyNot());
    }

    [Fact]
    public void APackageThatCantBeRead()
    {
        TestConvertedGame.Make(_folder);
        using var held = new FileStream(Path.Combine(_folder, TestConvertedGame.PackageFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.StartsWith("The folder's Resources.zip can't be read (", WhyNot());
    }

    [Fact]
    public void AnotherConversionsPackage()
    {
        Assert.Equal("The folder's Resources.zip isn't the one its manifest.json tells of: convert the game again", WhyNot(manifest => manifest["Package"]!["Index"] = new string('0', 64)));
    }

    [Fact]
    public void AManifestThatNamesNoPackage()
    {
        Assert.Equal("The folder's manifest.json isn't a converted game's: choose the folder the game was converted into", WhyNot(manifest => manifest["Package"] = null));
    }

    [Fact]
    public void AManifestThatDoesntSayWhichPackage()
    {
        Assert.Equal("The folder's Resources.zip isn't the one its manifest.json tells of: convert the game again", WhyNot(manifest => ((JObject)manifest["Package"]!).Remove("Index")));
    }

    [Fact]
    public void APackagesIndexHashIsItsBytes()
    {
        TestConvertedGame.Make(_folder);
        var file = Path.Combine(_folder, TestConvertedGame.PackageFile);
        var hash = TestConvertedGame.HashOf(TestConvertedGame.Read(file, "Index.json"));
        Assert.Equal((hash, hash), (PackageBase.HashOfIndex(file), PackageBase.Read(file).IndexHash));
        Assert.Null(PackageBase.Read(file).Tables);
    }
}
