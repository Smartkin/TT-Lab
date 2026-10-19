using System.Text;
using Splat;
using TT_Lab.AssetData.Global;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;

namespace TT_Lab.Tests.Assets;

// Packages, chunks and the game's files outside of chunks (texts, fonts, PSMs, PTCs, the save icon, the front end's sounds) have no ID of
// the game's: theirs is the CRC32 of their URI's UTF-8 text, the same whenever the game's files are unpacked, in every process (random ones
// made every unpack's files differ, and string.GetHashCode is seeded anew in each process), and it follows the URI
[Collection(ProjectCollection.Name)]
public sealed class IdFromUriTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private LabURI Global => _project.Project.GlobalPackagePS2.URI;

    // The CRC32 of zip files and PNGs (the reflected polynomial 0xEDB88320) of the text's UTF-8 bytes
    private static UInt32 Crc32(string text)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in Encoding.UTF8.GetBytes(text))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    [Fact]
    public void AnIdIsTheCrc32OfTheUri()
    {
        var project = _project.Project;

        // The same numbers in every process and every project
        Assert.Equal(0xC85B1DD0u, project.GlobalPackagePS2.ID);
        Assert.Equal(0x560BC945u, project.Ps2Package.ID);
        Assert.Equal(0x73685991u, project.GlobalPackageXbox.ID);
        Assert.Equal(0xF3936E8Eu, project.XboxPackage.ID);
        Assert.Equal(0xC56C944Fu, project.BasePackage.ID);
        foreach (var package in new[] { project.BasePackage, project.GlobalPackagePS2, project.Ps2Package, project.GlobalPackageXbox, project.XboxPackage })
        {
            Assert.Equal(Crc32(package.URI), package.ID);
        }

        Assert.Equal(Crc32("res://Ünïcode/Fönt"), SerializableAsset.HashOf("res://Ünïcode/Fönt"));
    }

    // Made without an ID, they take their URI's when it's made
    [Fact]
    public void ChunksPackagesAndTheGamesFilesTakeTheirUrisIds()
    {
        var icon = SaveIconTlm.ToBytes(TestAssets.MakeSaveIcon());
        var assets = new List<SerializableAsset>
        {
            new Package("Mod"),
            new LevelChunk(_project.Project.Ps2Package.URI, "beach") { AdditionalPath = "levels/earth/hub/beach" },
            new TextFile(Global, false, string.Empty, "LevelSelect", "levels") { GlobalPath = "Startup" },
            new Font(Global, true, "startup_font.psf", "Font", new PS2PSF()) { GlobalPath = "Startup" },
            new PSM(Global, true, "startup_icons.psm", "Icons", new PS2PSM()) { GlobalPath = "Startup" },
            new PTC(Global, false, string.Empty, "Decal", new PS2PTC()) { GlobalPath = "Startup" },
            new SaveIcon(Global, false, string.Empty, "Crash", icon) { GlobalPath = "Startup" },
            new UiSoundLibrary(Global, false, string.Empty, "Frontend", new PS2Frontend()) { GlobalPath = "Startup" }
        };

        Assert.All(assets, asset => Assert.Equal(0u, asset.ID));
        foreach (var asset in assets)
        {
            asset.RegenerateLinks();

            Assert.Equal(Crc32(asset.URI), asset.ID);
            Assert.Equal(SerializableAsset.HashOf(asset.URI), asset.ID);
        }

        Assert.Equal(assets.Count, assets.Select(asset => asset.ID).Distinct().Count());
    }

    // Its URI made again, a chunk, package or file of the game gets the ID of its new URI, which the game doesn't read (a chunk moved in the
    // tree: AssetRelocationTests.AMovedChunkTakesItsPathAndWhatsInItAlong)
    [Fact]
    public void TheIdChangesWithTheUri()
    {
        var chunk = new LevelChunk(_project.Project.Ps2Package.URI, "beach") { AdditionalPath = "levels/earth/hub/beach" };
        var file = new TextFile(Global, false, string.Empty, "LevelSelect", "levels") { GlobalPath = "Startup" };
        var package = new Package("Mod");
        chunk.RegenerateLinks();
        file.RegenerateLinks();
        package.RegenerateLinks();
        var ids = (chunk.ID, file.ID, package.ID);

        chunk.AdditionalPath = "levels/earth/hub/beach (2)";
        chunk.InvariantName = "beach (2)";
        chunk.RegenerateUri();
        file.GlobalPath = "Language";
        file.RegenerateUri();
        package.InvariantName = "Mod (2)";
        package.RegenerateUri();

        Assert.Equal((Crc32(chunk.URI), Crc32(file.URI), Crc32(package.URI)), (chunk.ID, file.ID, package.ID));
        Assert.NotEqual(ids.Item1, chunk.ID);
        Assert.NotEqual(ids.Item2, file.ID);
        Assert.NotEqual(ids.Item3, package.ID);
    }

    // Create Asset gives a package a random ID first, which its URI's takes the place of
    [Fact]
    public void AMadePackageHasItsUrisId()
    {
        _project.BuildProjectTree();
        var assets = (Folder)Assert.Single(Locator.Current.GetService<ProjectTreeController>()!.FullProjectTree, element => element.Alias == "assets").Asset;

        var mod = (Package)AssetFactory.CreateAsset(typeof(Package), assets, "Mod", _project.Project.BasePackage.ID.ToString(),
            TwinIdGeneratorServiceProvider.GetGenerator<Package>(), AssetDataFactory.CreatePackageData)!;

        Assert.Equal(new LabURI("res://Mod"), mod.URI);
        Assert.Equal(Crc32("res://Mod"), mod.ID);
    }
}
