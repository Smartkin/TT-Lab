using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Pc.Mods;
using TT_Lab.Pc.Packaging;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Pc.Tests;

// Mods of a library installed for the PC port on a release's disc, over the game converted from the same disc: the whole way from the mods' packages to Mods.zip
[Collection(ProjectCollection.Name)]
public sealed class PcInstallTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab PC Tests", Guid.NewGuid().ToString("N"));
    private readonly string _directory = Directory.GetCurrentDirectory();
    private LabURI _material = LabURI.Empty;

    private string Data => Path.Combine(_root, "Data");

    private string Library => Path.Combine(_root, "Library");

    private string Game => Path.Combine(_root, "Game");

    private string Mods => Path.Combine(Game, PcFormat.ModsFile);

    public void Dispose()
    {
        ProjectContext.Reset();
        Directory.SetCurrentDirectory(_directory);
        if (Directory.Exists(_root))
        {
            TT_Lab.Tools.Install.ToolFolders.DeleteTree(_root);
        }
    }

    // Two mods of a library, made in an author's project of the release: a.base puts its text in the game's place, sets a value of a material and has a level of its
    // own, b.top depends on it and puts its own text there
    private void MakeMods(FakeRelease release)
    {
        using var author = new TestProject(legacy: false);
        author.WriteRetail();
        author.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = author.Project.ProjectPath, Versions = [release.Platform], DiscFolders = new Dictionary<GamePlatform, string> { [release.Platform] = release.Folder },
            Releases = [release.Record]
        });
        author.Reopen();
        var text = author.AssetManager.GetAllAssetsOf<TextFile>().Single(file => file.FullDataPath.Replace('\\', '/').Contains("/Language/English/"));
        _material = author.AssetManager.GetAllAssetsOf<Material>().OrderBy(material => material.URI.ToString(), StringComparer.Ordinal).First().URI;
        var bucket = new OverrideDelta();
        bucket.Set["AssetData.RenderBucket"] = 9;
        var first = new TestMod(author, "a.base") { Releases = [release.Record] }
            .Override(text.URI, typeof(TextFile), new OverrideDelta(), "Text.txt", "Base's"u8.ToArray())
            .Override(_material, typeof(Material), bucket);
        var second = new TestMod(author, "b.top") { Releases = [release.Record], Dependencies = [new ModDependency("a.base", "^1.0.0")] }
            .Override(text.URI, typeof(TextFile), new OverrideDelta(), "Text.txt", "Top's"u8.ToArray());
        new TestChunks(author, release.Platform).MakeLevel("levels/mods/crabland", first.Package(), author.AssetManager.GetAllAssetsOf<CollisionSurface>().Single());
        TestMod.InstallAll(first, second);
        first.Pack(Path.Combine(Library, "a.base.ttmod"));
        second.Pack(Path.Combine(Library, "b.top.ttmod"));
    }

    // The game converted the way the converter does, of the release's cache without mods
    private async Task ConvertAsync(FakeRelease release)
    {
        var cache = new RetailCache(Data);
        using var held = await cache.LockAsync(release.Record);
        var manager = new ProjectManager();
        using var disc = DiscSource.Open(release.Folder);
        var project = InstallProject.Open(manager, cache.Ensure(disc, release.Record, manager), []);
        using (var gate = new MemoryGate(8L << 30))
        using (var package = PcPackager.Make(new PcPackageSource
               {
                   Project = project, Factory = project.CreateFactory(GamePlatform.PS2), SpoolFile = Path.Combine(_root, "package.spool"), ReleaseId = release.Record.Id,
                   Tables = new JObject { ["Languages"] = new JArray("English") }
               }, gate))
        {
            Assert.Empty(package.Problems);
            Directory.CreateDirectory(Game);
            package.Write(Path.Combine(Game, PcFormat.PackageFile));
        }

        manager.CloseProject();
        Directory.SetCurrentDirectory(_directory);
        TestConvertedGame.WriteManifest(Game);
    }

    private ModInstallRequest Request(FakeRelease release, params string[] enabled)
    {
        var plan = InstallPlan.Resolve(new InstallRequest { Library = ModLibrary.Read(Library), Enabled = enabled, Disc = new DiscIdentity(release.Detected, release.Record.DiscSha256) });
        return new ModInstallRequest { Plan = plan, Disc = release.Folder, Target = new PcTarget(), Output = Game, DataFolder = Data };
    }

    [Fact]
    public async Task ModsAreInstalledForThePcPort()
    {
        using var release = FakeRelease.Make();
        MakeMods(release);
        await ConvertAsync(release);
        var converted = TestFolders.Files(Game);
        var disc = TestFolders.Files(release.Folder);
        var over = PackageBase.Read(Path.Combine(Game, PcFormat.PackageFile));
        var phases = new List<InstallPhase>();

        var result = await new ModInstaller().RunAsync(Request(release, "b.top"), new InlineProgress<InstallProgress>(report => phases.Add(report.Phase)));

        Assert.Equal((Mods, 0), (result.Output, result.LeftOut.Count));
        var material = over.PathOf(_material, null)!;
        Assert.Equal(new[] { "Collision/mods/crabland.tlm", "Language/English/Text.txt", "Levels/mods/crabland.json", material, "mod.json" }.Order(StringComparer.Ordinal), TestConvertedGame.Entries(Mods));
        // The last mod's text, the material with the mod's value, the mod's level on the game's surface
        Assert.Equal("Top's"u8.ToArray(), TestConvertedGame.Read(Mods, "Language/English/Text.txt"));
        Assert.Equal(9, (int)TestConvertedGame.Json(Mods, material)["RenderBucket"]!);
        Assert.Equal("Collision/mods/crabland.tlm", (string?)TestConvertedGame.Json(Mods, "Levels/mods/crabland.json")["Resources"]!["Collision"]);
        var said = TestConvertedGame.Json(Mods, PcFormat.ModEntry);
        Assert.Equal((2, release.Record.Id, over.IndexHash), ((int)said["Format"]!, (string)said["Release"]!, (string)said["Base"]!));
        Assert.Equal(["a.base 1.0.0", "b.top 1.0.0"], said["Mods"]!.Select(mod => $"{mod["Id"]} {mod["Version"]}"));
        Assert.Equal(["mods/crabland"], ((JObject)said["Levels"]!).Properties().Select(level => level.Name));
        // What the mods do to each other is told like any install's
        Assert.Equal((ModConflictKind.Replaced, "Mod b.top"), (Assert.Single(result.Conflicts.Conflicts).Kind, result.Conflicts.Conflicts[0].Winner));
        Assert.Equal([InstallPhase.Plan, InstallPhase.Release, InstallPhase.Mods, InstallPhase.Compose, InstallPhase.Checks, InstallPhase.Package, InstallPhase.Done], phases.Distinct());

        // Mods.zip is all that's written: not the converted game, the disc nor what's kept of either, and nothing is left of making it
        converted["Mods.zip"] = TT_Lab.Util.FileListing.Sha256OfFile(Mods);
        Assert.Equal(converted, TestFolders.Files(Game));
        Assert.Equal(disc, TestFolders.Files(release.Folder));
        var cached = new RetailCache(Data).FolderOf(release.Record);
        Assert.Equal(disc, TestFolders.Files(Path.Combine(cached, "disc")));
        Assert.True(await RetailCache.VerifyAsync(new CachedRelease(cached, release.Record)));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(cached, "install"), "*", SearchOption.AllDirectories));
        Assert.Null(ProjectContext.Current);
        Assert.Equal(_directory, Directory.GetCurrentDirectory());

        // Without mods it takes the last ones out
        result = await new ModInstaller().RunAsync(Request(release));
        Assert.Equal(["mod.json"], TestConvertedGame.Entries(Mods));
        Assert.Empty(TestConvertedGame.Json(Mods, PcFormat.ModEntry)["Mods"]!);
        Assert.Equal(Mods, result.Output);
    }

    // Refused before anything is made of the disc
    [Fact]
    public async Task AFolderThatIsntTheDiscsGameIsRefused()
    {
        using var release = FakeRelease.Make();
        MakeMods(release);
        TestConvertedGame.Make(Game, DiscRelease.Ps2Ntsc100);

        var refusal = await Assert.ThrowsAsync<ModInstallException>(() => new ModInstaller().RunAsync(Request(release, "b.top")));

        Assert.Equal((InstallPhase.Plan, "The folder's game is PS2 NTSC 1.00, the disc the mods are installed on is PS2 PAL 1.01: choose the folder that disc was converted into"),
            (refusal.Phase, refusal.Message));
        Assert.False(Directory.Exists(Path.Combine(Data, "releases")));
        Assert.False(File.Exists(Mods));
    }

    [Fact]
    public async Task TheXboxVersionIsRefused()
    {
        using var release = FakeRelease.Make(GamePlatform.Xbox);
        MakeMods(release);
        TestConvertedGame.Make(Game);

        var refusal = await Assert.ThrowsAsync<ModInstallException>(() => new ModInstaller().RunAsync(Request(release, "b.top")));

        Assert.Equal((InstallPhase.Plan, "The PC port takes the PS2 version's mods, the disc is Xbox PAL"), (refusal.Phase, refusal.Message));
        Assert.False(Directory.Exists(Path.Combine(Data, "releases")));
    }
}
