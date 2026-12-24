using System.Text;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Scenery;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Extensions;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Interfaces;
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
        project.Manager.BuildProjectTree(follows: false);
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
            author.Manager.BuildProjectTree(follows: false);
            built = TestFolders.Files(author.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        }

        using var player = Unpacked(release);
        var change = await ProjectMods.AddAsync(player.Manager, [ModPackageFile.Read(package)]);

        Assert.True(change.Done, string.Join("; ", change.Problems));
        var project = (TT_Lab.Project.Project)player.Manager.OpenedProject!;
        Assert.Equal("smartkin.moon", Assert.Single(project.Mods).Id);
        // The author's build read no data either: the mod's texture's ID is the hash of its file, loaded or not (SerializableAsset.GetDataHash)
        Assert.Equal(built, TestFolders.Files(project.BuildFiles(GamePlatform.PS2, CancellationToken.None)));
        var assets = project.AssetManager;
        Assert.Equal(moon, ((IAsset)assets.GetAsset(new LabURI(material))).GetData<MaterialData>().Shaders[0].TextureId.ToString());
        Assert.Equal(pixels, ((IAsset)assets.GetAsset(new LabURI(moon))).GetData<TextureData>().GetPixels().ToArray());
        Assert.Equal("Moon's", ((IAsset)LanguageText(assets)).GetData<TextFileData>().Text);
    }

    // A chunk has one override file: what the mod changes of what the game's chunk's file keeps stays under the game's URIs, what it adds goes
    // under the mod's, and a player's project reads and builds them like the author's. No asset of the chunk's has a file of its own in the mod
    [Fact]
    public async Task AModsChangesOfAGamesChunkAreItsOneFile()
    {
        const string Id = "smartkin.beach";
        using var release = FakeRelease.Make();
        LabURI links;
        LabURI chunk;
        string package;
        SortedDictionary<string, string> built;
        using (var author = Unpacked(release))
        {
            var assets = author.AssetManager;
            var beach = assets.GetAllAssetsOf<LevelChunk>().Single(level => level.Name == "beach");
            chunk = beach.URI;
            var linksAsset = beach.ChunkResources.Select(assets.GetAsset).OfType<ChunkLinks>().Single();
            links = linksAsset.URI;
            ((IAsset)linksAsset).GetData<ChunkLinksData>().Links.Add(new ChunkLink { Path = beach.URI, Keep = 3 });
            linksAsset.Save();
            var added = (Position)AssetFactory.CreateAsset(typeof(Position), beach.GetChunkFolder(), "Added", string.Empty,
                TwinIdGeneratorServiceProvider.GetGeneratorForChunk(typeof(Position), beach, Enums.Layouts.LAYER_1), asset =>
                {
                    var position = (Position)asset;
                    position.Chunk = beach.AdditionalPath!;
                    position.AdditionalPath = beach.AdditionalPath;
                    position.RegenerateLinks();
                    asset.SetData(new PositionData(asset) { Coords = new Vector3(4, 5, 6) });
                    return AssetCreationStatus.Success;
                }, Enums.Layouts.LAYER_1)!;
            beach.ChunkResources.Add(added.URI);
            added.Save();
            beach.Save();
            package = (await ExportAsync(author.Project, Info(Id, "Beach"), "beach.ttmod")).Path;
            author.Manager.BuildProjectTree(follows: false);
            built = TestFolders.Files(author.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        }

        var moved = new LabURI($"res://{Id}/PS2/levels/earth/beach/Position/Layout_0/Added");
        using (var mod = ModPackage.Open(package))
        {
            Assert.DoesNotContain(mod.Entries, entry => entry.Contains("/Position/", StringComparison.Ordinal) || entry.Contains("/ChunkLinks/", StringComparison.Ordinal));
            var file = OverrideFile.Parse(Encoding.UTF8.GetString(mod.ReadEntry($"assets/{Id}/PS2/levels/earth/beach/beach.override", 1 << 20)));
            Assert.Equal(chunk, file.Asset);
            Assert.Equal([links.ToString()], file.Resources.Keys);
            var element = Assert.Single(file.Added);
            Assert.Equal((moved, new LabURI($"res://{Id}"), new LabURI("res://PS2")), (element.Uri, element.Package, element.Extends));
            Assert.Contains(moved.ToString(), file.ToText());
            Assert.DoesNotContain("res://Test", file.ToText());
        }

        using var player = Unpacked(release);
        var project = await WithMods(player, package);

        var assetsThere = project.AssetManager;
        Assert.Equal(new Vector3(4, 5, 6).ToString(), ((IAsset)assetsThere.GetAsset(moved)).GetData<PositionData>().Coords.ToString());
        Assert.Equal((Byte)3, ((IAsset)assetsThere.GetAsset(links)).GetData<ChunkLinksData>().Links.Single().Keep);
        Assert.Contains(moved, assetsThere.GetAsset<LevelChunk>(chunk).ChunkResources);
        Assert.Equal(built, TestFolders.Files(project.BuildFiles(GamePlatform.PS2, CancellationToken.None)));
    }

    // A package of the user's, which the project's own package depends on like on every package made in the project
    private static Package AddUsersPackage(TestProject project, string name)
    {
        var package = new Package(name);
        package.RegenerateLinks();
        package.AddDependency(RetailPackages.UriOf(GamePlatform.PS2, false));
        project.AssetManager.AddAsset(package);
        package.Serialize();
        project.Project.BasePackage.AddDependency(package.URI);
        project.Project.BasePackage.Serialize();
        return package;
    }

    // A level chunk of the package (a new chunk's ground), its scenery placing a mesh drawn with a material of the package, which links a
    // picture of it, and with the material given; written, the package's material given back
    private static Material AddChunkWithMesh(TestProject project, Package package, string path, LabURI? otherMaterial = null)
    {
        var floor = project.AssetManager.GetAllAssetsOf<CollisionSurface>().Single(surface => RetailPackages.IsRetail(surface.Package));
        var chunk = new TestChunks(project, GamePlatform.PS2).MakeLevel(path, package, floor);
        var texture = project.Add(new Texture(), $"{package.Name} Ground", 0, package);
        texture.SetData(TextureData.CreateSolidColor(texture, 16, 0xFF507030u));
        var material = project.Add(new Material(), $"{package.Name} Ground", 0, package);
        material.SetData(new MaterialData(material)
        {
            Name = "Ground", RenderBucket = 2, Shaders = [new LabShader { ShaderType = TwinShader.Type.StandardUnlit, TxtMapping = TwinShader.TextureMapping.ON, TextureId = texture.URI }]
        });
        // The model has two parts
        var model = new TestAssets(project).AddModel($"{package.Name} Ground Model");
        var mesh = project.Add(new Mesh(), $"{package.Name} Ground Mesh", 0, package);
        mesh.SetData(new MeshData(mesh) { Model = model.URI, Materials = [material.URI, otherMaterial ?? material.URI] });
        var scenery = project.AssetManager.GetAsset<Scenery>(chunk.ChunkResources[0]);
        var data = ((IAsset)scenery).GetData<SceneryData>();
        (data.BoundsMin, data.BoundsMax) = (new System.Numerics.Vector3(-100), new System.Numerics.Vector3(100));
        data.Placements.Add(new SceneryPlacement
        {
            Model = mesh.URI, Matrix = System.Numerics.Matrix4x4.Identity.ToTwin(), Box = new BoundingBox { V1 = new Vector4(-1, -1, -1, 2), V2 = new Vector4(1, 1, 1, 0) }
        });
        foreach (var asset in new IAsset[] { texture, material }.Concat(chunk.ChunkResources.Select(project.AssetManager.GetAsset)))
        {
            asset.Serialize(SerializationFlags.SaveData);
        }

        chunk.Serialize();
        return material;
    }

    // The IDs of the materials and meshes of a built chunk's scenery file, in the file's order
    private static (UInt32[] Materials, UInt32[] Meshes) GraphicsIds(string files, string chunk)
    {
        var graphics = TestChunks.Read<PS2AnyTwinsanitySM2>(Path.Combine(files, "Levels", "earth", $"{chunk}.sm2")).GetItem<ITwinSection>(Constants.SCENERY_GRAPHICS_SECTION);
        return (IdsOf(graphics.GetItem<ITwinSection>(Constants.GRAPHICS_MATERIALS_SECTION)), IdsOf(graphics.GetItem<ITwinSection>(Constants.GRAPHICS_MESHES_SECTION)));

        static UInt32[] IdsOf(ITwinSection section) => Enumerable.Range(0, section.GetItemsAmount()).Select(index => section.GetItem(index).GetID()).ToArray();
    }

    private static ModInfo Info(string id, string name) => new() { Id = id, Name = name, Version = "1.0.0", Authors = ["Smartkin"] };

    // Exported the way Export Mod does, mod.json written once the mod is. The mod package and what the mod names the project's packages
    private async Task<(string Path, PackageRenamer Names)> ExportAsync(IProject project, ModInfo info, string file)
    {
        var plan = await ModExporter.PlanAsync(project, info);
        Assert.True(plan.CanExport, string.Join("; ", plan.Errors));
        var path = (await ModExporter.WriteAsync(plan, Path.Combine(_root, file))).Path;
        info.LastVersion = info.Version;
        info.Write(project.ProjectPath);
        return (path, plan.Renamer);
    }

    // A project of the release with the mods added and opened again with them
    private static async Task<TT_Lab.Project.Project> WithMods(TestProject project, params string[] packages)
    {
        var change = await ProjectMods.AddAsync(project.Manager, packages.Select(ModPackageFile.Read).ToList());
        Assert.True(change.Done, string.Join("; ", change.Problems));
        return (TT_Lab.Project.Project)project.Manager.OpenedProject!;
    }

    // TT Lab makes a new material's, texture's or sky's ID of its data, the URIs of which the export renames, and a part's of its model's data
    // and its materials' hashes: they're made of the data as the mod has it (ModNames), so the mod's new graphics have the IDs its author's
    // build gives them in a player's build, a new chunk's material and the mesh drawn with it
    [Fact]
    public async Task AModsNewGraphicsHaveTheIdsItsAuthorsBuildGivesThem()
    {
        using var release = FakeRelease.Make();
        string package;
        SortedDictionary<string, string> built;
        (UInt32[] Materials, UInt32[] Meshes) ids;
        using (var author = Unpacked(release))
        {
            AddChunkWithMesh(author, AddUsersPackage(author, "Land"), "levels/earth/land");
            package = (await ExportAsync(author.Project, Info("smartkin.land", "Land"), "land.ttmod")).Path;
            author.Manager.BuildProjectTree(follows: false);
            var files = author.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
            built = TestFolders.Files(files);
            ids = GraphicsIds(files, "land");
        }

        Assert.Single(ids.Materials);
        Assert.Single(ids.Meshes);
        using var player = Unpacked(release);
        var project = await WithMods(player, package);
        var playersFiles = project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var players = GraphicsIds(playersFiles, "land");

        Assert.Equal(ids.Materials, players.Materials);
        Assert.Equal(ids.Meshes, players.Meshes);
        Assert.Equal(built, TestFolders.Files(playersFiles));
    }

    // What a scene of the package's chunk has loaded outside of a build: the scenery with its placed meshes, which take the IDs of the materials
    // they're drawn with, then those materials (the package's and the game's) and their pictures, whose IDs it takes too
    private static void LoadGraphics(AssetManager assets, LabURI package, LabURI gameMaterial)
    {
        ((IAsset)assets.GetAllAssetsOf<Scenery>().Single(scenery => scenery.Package == package)).GetData<AbstractAssetData>();
        IAsset own = assets.GetAllAssetsOf<Material>().Single(material => material.Package == package);
        foreach (var material in new[] { own, assets.GetAsset<Material>(gameMaterial) })
        {
            var picture = assets.GetAsset(material.GetData<MaterialData>().Shaders[0].TextureId);
            picture.GetData<AbstractAssetData>();
            material.GetDataHash();
            picture.GetDataHash();
        }
    }

    // Loaded data's text hashed to other IDs than its file, and the author's session has other data loaded than a player's: data is hashed as
    // its file whatever is loaded, a mod's as the mod has it, so the IDs are the same with the author's scene open from before the first export
    // (hashed before the mod named anything) and with a player's
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AModsNewGraphicsHaveTheAuthorsIdsWhateverEitherSideHasLoaded(bool authorsLoaded)
    {
        using var release = FakeRelease.Make();
        string package;
        LabURI modsPackage;
        LabURI gameMaterial;
        SortedDictionary<string, string> built;
        (UInt32[] Materials, UInt32[] Meshes) ids;
        using (var author = Unpacked(release))
        {
            var land = AddUsersPackage(author, "Land");
            gameMaterial = PageMaterial(author.AssetManager).URI;
            AddChunkWithMesh(author, land, "levels/earth/land", gameMaterial);
            if (authorsLoaded)
            {
                LoadGraphics(author.AssetManager, land.URI, gameMaterial);
            }

            (package, var names) = await ExportAsync(author.Project, Info("smartkin.land", "Land"), "land.ttmod");
            modsPackage = new LabURI(names.Rename(land.URI.ToString())!);
            author.Manager.BuildProjectTree(follows: false);
            var files = author.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
            built = TestFolders.Files(files);
            ids = GraphicsIds(files, "land");
        }

        using var player = Unpacked(release);
        var project = await WithMods(player, package);
        if (!authorsLoaded)
        {
            LoadGraphics(project.AssetManager, modsPackage, gameMaterial);
        }

        var playersFiles = project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var players = GraphicsIds(playersFiles, "land");

        Assert.Equal(ids.Materials, players.Materials);
        Assert.Equal(ids.Meshes, players.Meshes);
        Assert.Equal(built, TestFolders.Files(playersFiles));
    }

    // A material saved again after an export (its data kept loaded, like an editor's) has the ID of its file in the author's build after the
    // next export, the one a player's build of that version gives it, and so does the mesh drawn with it
    [Fact]
    public async Task AModsGraphicsChangedAfterAnExportHaveTheIdsOfTheNextExport()
    {
        using var release = FakeRelease.Make();
        string package;
        SortedDictionary<string, string> built;
        (UInt32[] Materials, UInt32[] Meshes) first;
        (UInt32[] Materials, UInt32[] Meshes) ids;
        using (var author = Unpacked(release))
        {
            var material = AddChunkWithMesh(author, AddUsersPackage(author, "Land"), "levels/earth/land");
            await ExportAsync(author.Project, Info("smartkin.land", "Land"), "land.ttmod");
            author.Manager.BuildProjectTree(follows: false);
            first = GraphicsIds(author.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None), "land");
            ((IAsset)material).GetData<MaterialData>().RenderBucket = 3;
            material.Save();
            var next = Info("smartkin.land", "Land");
            (next.Version, next.LastVersion) = ("1.0.1", "1.0.0");
            package = (await ExportAsync(author.Project, next, "land-1.0.1.ttmod")).Path;
            var files = author.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
            built = TestFolders.Files(files);
            ids = GraphicsIds(files, "land");
        }

        Assert.NotEqual(first.Materials, ids.Materials);
        Assert.NotEqual(first.Meshes, ids.Meshes);
        using var player = Unpacked(release);
        var project = await WithMods(player, package);
        var playersFiles = project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var players = GraphicsIds(playersFiles, "land");

        Assert.Equal(ids.Materials, players.Materials);
        Assert.Equal(ids.Meshes, players.Meshes);
        Assert.Equal(built, TestFolders.Files(playersFiles));
    }

    // A mod made in a project depending on another mod, its material drawing its own picture and the other mod's and its mesh drawn with the
    // other mod's material too: a player's build of both is its author's, what the other mod has is the other mod's names
    [Fact]
    public async Task AModOfAModHasTheIdsItsAuthorsBuildGivesThem()
    {
        using var release = FakeRelease.Make();
        string land;
        string sea;
        LabURI landsMaterial;
        LabURI landsPicture;
        SortedDictionary<string, string> built;
        using (var author = Unpacked(release))
        {
            var material = AddChunkWithMesh(author, AddUsersPackage(author, "Land"), "levels/earth/land");
            var picture = ((IAsset)material).GetData<MaterialData>().Shaders[0].TextureId;
            (land, var names) = await ExportAsync(author.Project, Info("smartkin.land", "Land"), "land.ttmod");
            landsMaterial = new LabURI(names.Rename(material.URI.ToString())!);
            landsPicture = new LabURI(names.Rename(picture.ToString())!);
        }

        using (var author = Unpacked(release))
        {
            // Made before the mod it depends on is added (adding it opens the project again), linking the mod's material and picture by the
            // URIs they have in the mod: its material's second shader draws the mod's picture over its own
            var material = AddChunkWithMesh(author, AddUsersPackage(author, "Sea"), "levels/earth/sea", landsMaterial);
            ((IAsset)material).GetData<MaterialData>().Shaders.Add(new LabShader
            {
                ShaderType = TwinShader.Type.StandardUnlit, TxtMapping = TwinShader.TextureMapping.ON, ABlending = TwinShader.AlphaBlending.ON, TextureId = landsPicture
            });
            material.Serialize(SerializationFlags.SaveData);
            var project = await WithMods(author, land);
            Assert.True(project.AssetManager.DoesAssetExist(landsMaterial) && project.AssetManager.DoesAssetExist(landsPicture));
            sea = (await ExportAsync(project, Info("smartkin.sea", "Sea"), "sea.ttmod")).Path;
            author.Manager.BuildProjectTree(follows: false);
            built = TestFolders.Files(project.BuildFiles(GamePlatform.PS2, CancellationToken.None));
        }

        using var player = Unpacked(release);
        var players = await WithMods(player, land, sea);

        Assert.Equal(built, TestFolders.Files(players.BuildFiles(GamePlatform.PS2, CancellationToken.None)));
    }
}
