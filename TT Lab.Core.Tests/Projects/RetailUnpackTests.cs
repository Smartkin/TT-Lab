using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Global;
using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// The game's packages are unpacked the way creating a project unpacks them wherever they go: into a project that lacks them, or a folder
// of their own to compare a project's with or to build mods on. Unpacking the same disc again gives the same files, and an unpack of the
// game's packages alone never makes or touches a project's own package
[Collection(ProjectCollection.Name)]
public sealed class RetailUnpackTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public RetailUnpackTests()
    {
        _project.Project.Serialize();
        var own = Path.Combine(_project.AssetsPath, "Test", "GameObject");
        Directory.CreateDirectory(own);
        File.WriteAllText(Path.Combine(own, "Crate.data"), "{\"ObjectId\":{\"_uri\":\"res://Global PS2/GameObject/CRATE\"}}");
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }

        _project.Dispose();
    }

    // The startup's files first like the game's archive: a save icon and texts
    private FakeDisc Ps2Disc()
    {
        var disc = new FakeDisc(GamePlatform.PS2)
            .Add("Startup\\Crash.ico", SaveIconTlm.ToBytes(TestAssets.MakeSaveIcon()))
            .AddText("Startup\\LevelSelect.txt", "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n")
            .AddText("Language\\English\\Text.txt", "Hello~World");
        _disposables.Add(disc);
        return disc;
    }

    private FakeDisc XboxDisc()
    {
        var disc = new FakeDisc(GamePlatform.Xbox)
            .AddText("Startup\\LevelSelect.txt", "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n")
            .AddText("Language\\English\\Text.txt", "Hola");
        _disposables.Add(disc);
        return disc;
    }

    private string Elsewhere(string name) => Path.Combine(_elsewhere, name);

    // Every file under the folder by its path in it with its SHA-256
    private static SortedDictionary<string, string> Files(string folder)
    {
        return new SortedDictionary<string, string>(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'), file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))),
            StringComparer.Ordinal);
    }

    private static JObject PackageFile(string destination, string package) => JObject.Parse(File.ReadAllText(Path.Combine(destination, "assets", package, $"{package}.json")));

    [Fact]
    public void UnpackingIntoAnotherFolderWritesNothingOfTheProject()
    {
        var project = Files(_project.Project.ProjectPath);
        var directory = Directory.GetCurrentDirectory();
        var destination = Elsewhere("Fresh");
        var disc = Ps2Disc();

        var unpacked = _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = destination, Versions = [GamePlatform.PS2], DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = disc.Folder }
        });

        Assert.Equal([RetailPackages.GlobalPs2, RetailPackages.Ps2], unpacked.Packages);
        Assert.Equal(disc.Folder, unpacked.DiscFolders[GamePlatform.PS2]);
        // The game's packages alone, no project of their own
        Assert.Equal([RetailPackages.GlobalPs2, RetailPackages.Ps2], Directory.GetDirectories(Path.Combine(destination, "assets")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Empty(Directory.GetFiles(destination, "*.tson"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(destination, "disc")));
        var files = Files(Path.Combine(destination, "assets"));
        Assert.Contains($"{RetailPackages.GlobalPs2}/{RetailManifest.FileName}", files.Keys);
        Assert.Contains($"{RetailPackages.Ps2}/{RetailManifest.FileName}", files.Keys);
        Assert.Contains(files.Keys, path => path.StartsWith($"{RetailPackages.GlobalPs2}/Startup/") && path.EndsWith(".tlm"));
        Assert.Contains(files.Keys, path => path.StartsWith($"{RetailPackages.GlobalPs2}/Language/English/") && path.EndsWith(".txt"));
        // The project is as it was, still the opened one, and the current directory is back
        Assert.Equal(project, Files(_project.Project.ProjectPath));
        Assert.Same(_project.Project, _project.Manager.OpenedProject);
        Assert.Same(_project.Project, ProjectContext.Current);
        Assert.False(_project.Manager.IsCreatingProject);
        Assert.Equal(directory, Directory.GetCurrentDirectory());
    }

    // Two unpacks of a disc are the same files, byte for byte, their manifests included
    [Fact]
    public async Task UnpackingTheSameDiscTwiceGivesTheSameFiles()
    {
        var ps2 = Ps2Disc();
        var xbox = XboxDisc();
        RetailUnpack Unpack(string destination) => new()
        {
            Destination = destination, Versions = [GamePlatform.PS2, GamePlatform.Xbox],
            DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = ps2.Folder, [GamePlatform.Xbox] = xbox.Folder }
        };

        _project.Manager.UnpackRetail(Unpack(Elsewhere("First")));
        _project.Manager.UnpackRetail(Unpack(Elsewhere("Second")));

        var first = Files(Path.Combine(Elsewhere("First"), "assets"));
        Assert.Equal(first, Files(Path.Combine(Elsewhere("Second"), "assets")));
        Assert.Equal(4, first.Keys.Count(path => path.EndsWith(RetailManifest.FileName)));
        // A package's ID is its URI's
        Assert.Equal(SerializableAsset.HashOf(new LabURI($"res://{RetailPackages.Xbox}")), (UInt32)PackageFile(Elsewhere("First"), RetailPackages.Xbox)["ID"]!);
        var fresh = new TT_Lab.Project.Project("First", _elsewhere, null, null);
        foreach (var package in RetailPackages.Names)
        {
            Assert.True((await RetailManifest.VerifyAsync(fresh, package)).IsUnchanged);
        }
    }

    // A version the unpack makes without its disc is there empty and off, an unpacked one on: each version's files depend on its disc alone
    [Fact]
    public void AVersionWithoutItsDiscIsMadeEmptyAndOff()
    {
        var destination = Elsewhere("Fresh");
        var disc = Ps2Disc();

        var unpacked = _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = destination, Versions = [GamePlatform.Xbox, GamePlatform.PS2],
            DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = disc.Folder }
        });

        Assert.Equal(RetailPackages.Names.Order(StringComparer.Ordinal), unpacked.Packages);
        Assert.Equal([GamePlatform.PS2], unpacked.DiscFolders.Keys);
        Assert.True((bool)PackageFile(destination, RetailPackages.GlobalPs2)["Enabled"]!);
        Assert.True((bool)PackageFile(destination, RetailPackages.Ps2)["Enabled"]!);
        Assert.False((bool)PackageFile(destination, RetailPackages.GlobalXbox)["Enabled"]!);
        Assert.False((bool)PackageFile(destination, RetailPackages.Xbox)["Enabled"]!);
        Assert.Equal([$"{RetailPackages.Xbox}.json", RetailManifest.FileName], Files(Path.Combine(destination, "assets", RetailPackages.Xbox)).Keys);
    }

    // The game's files copied into the destination's disc folder are unpacked from there, a folder that's there already isn't copied
    // over itself (it emptied its files)
    [Fact]
    public void TheGamesFilesAreCopiedIntoTheDestinationFirst()
    {
        var destination = Elsewhere("Fresh");
        var xbox = XboxDisc();
        var ownXbox = Path.Combine(destination, "disc", "xbox");
        Directory.CreateDirectory(Path.GetDirectoryName(ownXbox)!);
        Directory.Move(xbox.Folder, ownXbox);
        var ps2 = Ps2Disc();

        var unpacked = _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = destination, Versions = [GamePlatform.PS2, GamePlatform.Xbox], CopyDisc = true,
            DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = ps2.Folder, [GamePlatform.Xbox] = ownXbox }
        });

        Assert.Equal($"{destination}/disc/ps2", unpacked.DiscFolders[GamePlatform.PS2]);
        Assert.Equal(File.ReadAllBytes(Path.Combine(ps2.Folder, "Crash6", "Crash.BD")), File.ReadAllBytes(Path.Combine(destination, "disc", "ps2", "Crash6", "Crash.BD")));
        Assert.Equal(ownXbox, unpacked.DiscFolders[GamePlatform.Xbox]);
        Assert.Equal("Hola", File.ReadAllText(Path.Combine(ownXbox, "Language", "English", "Text.txt")));
        Assert.True(Directory.Exists(Path.Combine(destination, "assets", RetailPackages.GlobalXbox, "Language")));
    }

    // An unpack stopped takes out what it made of the packages, and leaves the opened project and the current directory as they were
    [Fact]
    public void AnUnpackStoppedLeavesNoPackages()
    {
        var destination = Elsewhere("Fresh");
        var directory = Directory.GetCurrentDirectory();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = destination, Versions = [GamePlatform.PS2], DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = Ps2Disc().Folder }
        }, null, cancel.Token));

        Assert.Empty(Directory.GetDirectories(Path.Combine(destination, "assets")));
        Assert.Same(_project.Project, _project.Manager.OpenedProject);
        Assert.Equal(directory, Directory.GetCurrentDirectory());
    }

    // A project shared without the game's packages gets them unpacked from the game's files in the preferences when it opens, its own
    // package as it was
    [Fact]
    public async Task AProjectWithoutTheGamesPackagesGetsThemWhenItOpens()
    {
        foreach (var package in RetailPackages.Names)
        {
            Directory.Delete(Path.Combine(_project.AssetsPath, package), true);
        }

        var own = Files(Path.Combine(_project.AssetsPath, "Test"));
        var disc = Ps2Disc();
        var manager = new ProjectManager { PreferredDiscFolder = platform => platform == GamePlatform.PS2 ? disc.Folder : null };
        try
        {
            Assert.True(manager.OpenProject(_project.Project.ProjectPath));
            for (var waited = 0; waited < 20000 && manager.IsOpeningProject; waited += 20)
            {
                await Task.Delay(20);
            }

            var opened = Assert.IsType<TT_Lab.Project.Project>(manager.OpenedProject);
            Assert.True(opened.GlobalPackagePS2.Enabled);
            Assert.False(opened.XboxPackage.Enabled);
            Assert.Equal(own, Files(Path.Combine(_project.AssetsPath, "Test")));
            Assert.Equal($"{_project.Project.ProjectPath}/disc/ps2", opened.DiscContentPathPS2);
            Assert.True(File.Exists(Path.Combine(_project.Project.ProjectPath, "disc", "ps2", "SYSTEM.CNF")));
            foreach (var package in RetailPackages.Names)
            {
                Assert.True((await RetailManifest.VerifyAsync(opened, package)).IsUnchanged);
            }
        }
        finally
        {
            manager.StopTreeWatcher();
        }
    }

    // The Xbox version's files are read in the archive's order, the startup's first: the default chunk shares items with levels, and the
    // chunk an item is first found in has its asset. Sorted all together the levels came first
    [Fact]
    public void TheXboxDiscsStartupIsReadFirst()
    {
        var disc = new FakeDisc(GamePlatform.Xbox)
            .AddText("Levels\\Earth\\Hub\\beach.rmx", "")
            .AddText("Language\\English\\Text.txt", "")
            .AddText("Extras\\Gallery.psm", "")
            .AddText("Startup\\Default.rmx", "")
            .AddText("Levels\\Earth\\Hub\\Beach.smx", "")
            .AddText("Startup\\Crash.psf", "")
            .AddText("CrashTwinsanity\\Startup\\Default.rmx", "");
        _disposables.Add(disc);

        var files = TT_Lab.Project.Project.GetXboxDiscFiles(disc.Folder).Select(file => file.Path).ToList();

        Assert.Equal(["Startup\\Crash.psf", "Startup\\Default.rmx", "Levels\\Earth\\Hub\\beach.rmx", "Levels\\Earth\\Hub\\Beach.smx", "Extras\\Gallery.psm",
            "Language\\English\\Text.txt"], files);
    }
}
