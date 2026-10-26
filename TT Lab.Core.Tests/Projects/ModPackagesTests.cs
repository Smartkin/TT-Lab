using System.Security.Cryptography;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// Packages from other folders: a mod's packages are read from the project's mods folder (mods/<id>) and shown under its assets folder,
// never written, and a project can be put together of folders elsewhere without a file of its own (the ModManager's install)
[Collection(ProjectCollection.Name)]
public sealed class ModPackagesTests : IDisposable
{
    private readonly TestProject _project;
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public ModPackagesTests()
    {
        _project = new TestProject(legacy: false);
    }

    public void Dispose()
    {
        _project.Dispose();
        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }
    }

    // A mod of one game object, installed and the project opened again
    private (TestMod Mod, LabURI Crab) InstallCrabMod()
    {
        var mod = new TestMod(_project, "a.b");
        var crab = _project.Add(new GameObject(), "Crab", 0x10, mod.Package());
        crab.SetData(new GameObjectData(crab) { Name = "CRAB" });
        mod.Install();
        _project.Reopen();
        return (mod, crab.URI);
    }

    private static SortedDictionary<string, string> Files(string folder)
    {
        return new SortedDictionary<string, string>(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(folder, file), file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))), StringComparer.Ordinal);
    }

    [Fact]
    public void AModsAssetsAreReadFromItsFolder()
    {
        var (mod, crabUri) = InstallCrabMod();
        var project = _project.Project;

        Assert.Equal([new ProjectMod("a.b", "1.0.0", mod.Sha256)], project.Mods);
        var crab = project.AssetManager.GetAsset<GameObject>(crabUri);
        Assert.StartsWith(Path.Combine(project.ProjectPath, "mods", "a.b", "assets", "a.b") + Path.DirectorySeparatorChar, Path.GetFullPath(crab.FullPath));
        Assert.Equal("CRAB", ((GameObjectData)crab.GetData()).Name);
        Assert.Equal("a.b", project.ModOf(crab.Package)?.Id);
        Assert.Null(project.ModOf(project.BasePackage.URI));
        Assert.Equal(Path.Combine("mods", "a.b", "assets", "a.b"), project.PackageRoot(mod.Package().URI));
        Assert.Equal(Path.Combine("assets", "PS2"), project.PackageRoot(project.Ps2Package.URI));
        Assert.True(PackageAccess.IsReadOnly(crab.Package));
        Assert.False(Directory.Exists(Path.Combine(_project.AssetsPath, "a.b")));
    }

    // Its package is under the assets folder like any other, marked as a mod's down to its files' folders, and syncing the tree with the
    // project's folders leaves it be
    [Fact]
    public void AModsPackageShowsUnderAssetsAndSyncingLeavesItAlone()
    {
        var (mod, crabUri) = InstallCrabMod();
        var project = _project.Project;
        _project.Manager.BuildProjectTree();

        var assets = project.AssetManager.GetAsset<Folder>(new LabURI("res://__GLOBAL_FOLDER__/assets"));
        var package = mod.Package();
        var folder = project.AssetManager.GetAsset<Folder>(new LabURI(package.GetFolderUri()));
        Assert.Contains(folder.URI, assets.Children);
        Assert.True(folder.Mark.HasFlag(FolderMark.Mod));
        Assert.True(folder.Mark.HasFlag(FolderMark.IsPackage));
        Assert.Equal(package.URI, folder.Package);
        var objects = project.AssetManager.GetAsset<Folder>(folder.FindChild<Folder>("GameObject"));
        Assert.True(objects.Mark.HasFlag(FolderMark.Mod));
        Assert.Contains(crabUri, objects.Children);

        _project.Manager.SyncProjectTree();

        Assert.Contains(folder.URI, assets.Children);
        Assert.True(project.AssetManager.DoesAssetExist(crabUri));
        Assert.Contains("the mod Mod a.b's package a.b, which is read-only", AssetPlacement.WhyNotIn(objects));
        Assert.Throws<ReadOnlyPackageException>(() => folder.Delete());
        Assert.True(Directory.Exists(Path.Combine(mod.Root, "assets", "a.b")));
    }

    // Nothing writes into a mod's folder, in legacy mode either: its assets aren't deleted, and saving the project leaves its files as they are
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NothingWritesIntoAModsFolder(bool legacy)
    {
        var (mod, crabUri) = InstallCrabMod();
        var project = _project.Project;
        project.LegacyMode = legacy;
        var files = Files(mod.Root);
        var crab = project.AssetManager.GetAsset<GameObject>(crabUri);

        Assert.Throws<ReadOnlyPackageException>(() => WriteGuard.Check(Path.Combine(mod.Root, "manifest.json")));
        Assert.Throws<ReadOnlyPackageException>(() => WriteGuard.CheckReadOnly(Path.Combine(mod.Root, "assets", "a.b", "GameObject")));
        Assert.False(WriteGuard.CanWrite(crab.FullDataPath));
        var refusal = Assert.Throws<ReadOnlyPackageException>(() => crab.Delete());
        Assert.Contains("the mod Mod a.b's package a.b", refusal.Message);
        project.Serialize();
        using (RetailWrites.AllowAll())
        {
            project.Serialize();
            Assert.False(WriteGuard.CanWrite(crab.FullDataPath));
        }

        Assert.Equal(files, Files(mod.Root));
        Assert.True(project.AssetManager.DoesAssetExist(crabUri));
    }

    // The versions a project needs the game's packages of are its mods' versions too
    [Fact]
    public void AModsVersionsAreNeededOfTheGamesPackages()
    {
        var mod = new TestMod(_project, "a.b") { Releases = [new TT_Lab.Mods.ReleaseRecord("Xbox", "xbox-pal", "Xbox PAL", "default.xbe", new string('a', 64), new string('b', 64))] };
        mod.Install();
        _project.Project.WriteProjectFile();
        Directory.Delete(Path.Combine(_project.AssetsPath, RetailPackages.GlobalXbox), true);
        Directory.Delete(Path.Combine(_project.AssetsPath, RetailPackages.Xbox), true);

        var check = RetailAssets.Of(_project.ProjectFile, "Test", [], _project.Project.Mods);

        Assert.True(check.Versions.Single(version => version.Platform == GamePlatform.Xbox).Required);
        Assert.False(RetailAssets.Of(_project.ProjectFile, "Test").Versions.Single(version => version.Platform == GamePlatform.Xbox).Required);
    }

    // A project put together of the game's packages unpacked elsewhere opens without a file of its own and builds into its own folder; the
    // folders it's made of aren't written
    [Fact]
    public void AProjectPutTogetherOfOtherFoldersOpensAndBuilds()
    {
        // The game's packages are written the way unpacking writes them
        using (RetailWrites.AllowAll())
        {
            new TestChunks(_project, GamePlatform.PS2).Make();
        }

        _project.WriteRetail();
        var retail = Path.Combine(_elsewhere, "Retail");
        foreach (var package in RetailPackages.Names)
        {
            CopyFolder(Path.Combine(_project.AssetsPath, package), Path.Combine(retail, "assets", package));
        }

        var unpacked = Files(retail);
        var location = Path.Combine(_elsewhere, "Install");

        var project = (TT_Lab.Project.Project)_project.Manager.OpenComposed(new ProjectComposition { Location = location, RetailRoot = retail });

        Assert.True(project.IsComposed);
        Assert.Same(project, ProjectContext.Current);
        Assert.Equal(ProjectComposition.InstallPackageName, project.BasePackage.Name);
        Assert.Contains(RetailPackages.UriOf(GamePlatform.PS2, true), project.BasePackage.Dependencies);
        Assert.True(PackageAccess.IsReadOnly(project.GlobalPackagePS2.URI));
        Assert.True(PackageAccess.IsReadOnly(project.BasePackage.URI));
        var files = project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        Assert.Equal(Path.Combine(location, "build", "archives"), files);
        Assert.True(File.Exists(Path.Combine(files, "Startup", "Default.rm2")));
        Assert.Throws<InvalidOperationException>(() => project.Serialize());
        Assert.Throws<ReadOnlyPackageException>(() => WriteGuard.Check(Path.Combine(retail, "assets", RetailPackages.GlobalPs2, "x.json")));
        Assert.Equal(unpacked, Files(retail));
        Assert.False(Directory.Exists(Path.Combine(location, "assets")));
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
