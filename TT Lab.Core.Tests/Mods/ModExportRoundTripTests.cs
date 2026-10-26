using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Mods;

// A mod exported from a project of a release and added to another project of the same release gives that project what its author's has:
// the same values of the game's assets it changes, its new assets under the mod's packages, and the same built files
[Collection(ProjectCollection.Name)]
public sealed class ModExportRoundTripTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"roundtrip_{Guid.NewGuid():N}");

    public void Dispose()
    {
        ProjectContext.Reset();
        if (Directory.Exists(_root))
        {
            TT_Lab.Tools.Install.ToolFolders.DeleteTree(_root);
        }
    }

    // A project whose game's packages are unpacked from the release's disc, its release recorded
    private static TestProject Unpacked(FakeRelease release)
    {
        var project = new TestProject(legacy: false);
        project.WriteRetail();
        project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = project.Project.ProjectPath, Versions = [GamePlatform.PS2, GamePlatform.Xbox], DiscFolders = new Dictionary<GamePlatform, string> { [release.Platform] = release.Folder },
            Releases = [release.Record]
        });
        project.Project.RecordRelease(release.Record);
        project.Reopen();
        // The build finds the levels through the packages' folders, which opening a project makes
        project.Manager.BuildProjectTree();
        return project;
    }

    private static Material PageMaterial(AssetManager assets) =>
        assets.GetAllAssetsOf<Material>().Where(material => RetailPackages.IsRetail(material.Package)).OrderBy(material => material.URI.ToString(), StringComparer.Ordinal).First();

    private static TextFile LanguageText(AssetManager assets) =>
        assets.GetAllAssetsOf<TextFile>().Single(file => file.FullDataPath.Replace('\\', '/').Contains("/Language/English/"));

    [Fact]
    public async Task AModGivesAnotherProjectOfItsReleaseWhatItsAuthorHas()
    {
        using var release = FakeRelease.Make();
        string package;
        string material;
        string moon;
        uint[] pixels;
        SortedDictionary<string, string> built;
        using (var author = Unpacked(release))
        {
            var pictures = new Package("Pictures");
            pictures.RegenerateLinks();
            pictures.AddDependency(RetailPackages.UriOf(GamePlatform.PS2, false));
            author.AssetManager.AddAsset(pictures);
            pictures.Serialize();
            author.Project.BasePackage.AddDependency(pictures.URI);
            author.Project.BasePackage.Serialize();
            var texture = author.Add(new Texture(), "Moon", 0, pictures);
            var data = TextureData.CreateSolidColor(texture, 16, 0xFF3060C0u);
            pixels = data.GetPixels().ToArray();
            texture.SetData(data);
            texture.Serialize(SerializationFlags.SaveData);
            var page = PageMaterial(author.AssetManager);
            material = page.URI.ToString();
            ((IAsset)page).GetData<MaterialData>().Shaders[0].TextureId = texture.URI;
            page.Save();
            var text = LanguageText(author.AssetManager);
            ((IAsset)text).GetData<TextFileData>().Text = "Moon's";
            text.Save();
            var info = new ModInfo { Id = "smartkin.moon", Name = "Moon", Version = "1.0.0", Authors = ["Smartkin"] };
            var plan = await ModExporter.PlanAsync(author.Project, info);
            Assert.True(plan.CanExport, string.Join("; ", plan.Errors));
            package = (await ModExporter.WriteAsync(plan, Path.Combine(_root, "moon.ttmod"))).Path;
            moon = plan.Renamer.Rename(texture.URI.ToString())!;
            author.Manager.BuildProjectTree();
            built = TestFolders.Files(author.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        }

        using var player = Unpacked(release);
        var change = await ProjectMods.AddAsync(player.Manager, [ModPackageFile.Read(package)]);

        Assert.True(change.Done, string.Join("; ", change.Problems));
        var project = (TT_Lab.Project.Project)player.Manager.OpenedProject!;
        Assert.Equal("smartkin.moon", Assert.Single(project.Mods).Id);
        // Built before any data is read: a texture's ID is the hash of its file, or of its loaded data's PNG once it's loaded
        Assert.Equal(built, TestFolders.Files(project.BuildFiles(GamePlatform.PS2, CancellationToken.None)));
        var assets = project.AssetManager;
        Assert.Equal(moon, ((IAsset)assets.GetAsset(new LabURI(material))).GetData<MaterialData>().Shaders[0].TextureId.ToString());
        Assert.Equal(pixels, ((IAsset)assets.GetAsset(new LabURI(moon))).GetData<TextureData>().GetPixels().ToArray());
        Assert.Equal("Moon's", ((IAsset)LanguageText(assets)).GetData<TextFileData>().Text);
    }
}
