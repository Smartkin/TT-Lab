using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Dock.Serializer;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Project.Prefabs;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.Views;
using TT_Lab.Views.Editors;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Commands;

// What TT Lab's menus offer, a line per entry: the shell's menus, the project tree's rows of every kind, the scene's menu, the Chunk Resources
// panel's rows and a property's menu, with their names, gestures, tooltips and whether they're enabled. TT Lab's own entries going through the
// command registries keeps them this. UPDATE_SNAPSHOTS=1 writes the snapshots again
[Collection(ProjectCollection.Name)]
public sealed class MenuSnapshotTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private Package Global => _project.Project.GlobalPackagePS2;

    private Package Ps2 => _project.Project.Ps2Package;

    private static ProjectManager Manager => Locator.Current.GetService<ProjectManager>()!;

    [AvaloniaFact]
    public void TheShellsMenusAreTheSnapshots()
    {
        var lines = new List<string> { "# Without a project" };
        lines.AddRange(DescribeShell(new ProjectManager()));
        lines.Add("# With a project");
        lines.AddRange(DescribeShell(Manager));
        Snapshot.Check("ShellMenus.txt", lines);
    }

    private List<string> DescribeShell(ProjectManager manager)
    {
        var aggregator = new TestProject.NullEventAggregator();
        var scenes = new ScenesEditorsViewModel();
        var resources = new ResourcesEditorsViewModel();
        var log = new LogViewModel(aggregator, manager);
        var tree = new ProjectTreeViewModel(_project.Tree, aggregator, scenes, resources);
        var chunkResources = new ChunkResourcesViewModel(scenes);
        var inspector = new ChunkInspectorViewModel(scenes);
        var history = new HistoryViewModel(scenes, resources);
        var prefabs = new PrefabsViewModel(scenes, aggregator, new PrefabPictures());
        var panels = new Panels([scenes, resources, log, tree, chunkResources, inspector, history, prefabs]);
        var factory = new DockFactory(new DockSerializer(panels), scenes, resources, log, tree, chunkResources, inspector, history, prefabs);
        try
        {
            var shell = new ShellViewModel(null!, log, new EditorsViewModel(scenes, resources, manager), tree, chunkResources, inspector, history, prefabs,
                factory, aggregator, manager);
            // Not shown: closing the shell's window saves the preferences and the layout next to the executable
            var window = new ShellView(shell);
            return MenuLines.OfMenu(window.FindControl<Menu>("MainMenu")!);
        }
        finally
        {
            LogPanel.Attach(null);
        }
    }

    [AvaloniaFact]
    public async Task TheProjectTreesMenusAreTheSnapshots()
    {
        var disc = Path.Combine(_project.Project.ProjectPath, "disc", "ps2");
        Directory.CreateDirectory(Path.Combine(disc, "Crash6"));
        Directory.CreateDirectory(Path.Combine(disc, "FMV"));
        File.WriteAllBytes(Path.Combine(disc, "Crash6", "Music.mh"), [1]);
        File.WriteAllBytes(Path.Combine(disc, "Crash6", "Music.mb"), [2]);
        File.WriteAllBytes(Path.Combine(disc, "FMV", "Attract.pss"), [3]);
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"), Path.Combine(Global.Name, "Graphics"), Path.Combine(Global.Name, "Startup"),
            Path.Combine(Ps2.Name, "levels", "earth"));
        AddCrashAndASurface();
        var crate = Create<GameObject>(_project.GetFolder(Global, "GameObject"), "Crate", asset => new GameObjectData(asset) { Name = "Crate" });
        var model = (OGI)AssetFactory.CreateAsset(typeof(OGI), _project.GetFolder(Global, "Graphics"), "Model", string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<OGI>(), AssetDataFactory.CreateOgiData)!;
        var icon = _project.Add(new SaveIcon { GlobalPath = "Startup" }, "Crash");
        icon.Serialize();
        _project.GetFolder(Global, "Startup").AddChild(icon);
        var beach = CreateChunk(_project.GetFolder(Ps2, "levels", "earth"), "beach");
        var startup = DefaultChunk();
        AddInstance<Position>(beach, "Spot", asset => new PositionData(asset), 0);
        AddInstance<Trigger>(beach, "Box", asset => new TriggerData(asset), 0);
        AddInstance<Camera>(beach, "View", asset => new CameraData(asset), 4);
        AddInstance<AiPosition>(beach, "Waypoint", asset => new AiPositionData(asset), 6);
        AddInstance<TT_Lab.Assets.Instance.Path>(beach, "Route", asset => new PathData(asset), 0);
        var template = _project.Add(new InstanceTemplate { Chunk = "default", LayoutID = ChunkLayouts.CollisionSurfaces }, "Template");
        var defaultParticles = _project.Add(new DefaultParticles { Chunk = "default" }, "Default Particles");
        var collision = _project.Add(new Collision { Chunk = "default" }, "Default Collision");
        var dynamicScenery = _project.Add(new DynamicScenery { Chunk = "default" }, "Default Dynamic Scenery");

        var lines = new List<string>();
        async Task Describe(string what, ResourceTreeElementViewModel row)
        {
            await row.CreateContextMenuAction();
            lines.Add($"{what}: {row.Asset.GetType().Name} '{row.Alias}'{Marks(row.Asset)}");
            lines.AddRange(row.MenuOptions.Select(item => "  " + MenuLines.Of(item)));
        }

        ResourceTreeElementViewModel Row(params string[] path)
        {
            IEnumerable<ResourceTreeElementViewModel> rows = _project.Tree.FullProjectTree;
            ResourceTreeElementViewModel? row = null;
            foreach (var alias in path)
            {
                row = rows.Single(candidate => candidate.Alias == alias);
                rows = row.GetInternalChildren() ?? [];
            }

            return row!;
        }

        await Describe("The project's assets folder", Row("assets"));
        await Describe("The disc folder", Row("disc"));
        await Describe("A disc version's folder", Row("disc", "ps2"));
        await Describe("A folder of the disc", Row("disc", "ps2", "Crash6"));
        await Describe("A music archive", Row("disc", "ps2", "Crash6", "Music.mh/mb"));
        await Describe("A video", Row("disc", "ps2", "FMV", "Attract.pss"));
        await Describe("A root package's folder", Global.GetPackageFolder().GetResourceTreeElement());
        await Describe("A package's folder", Ps2.GetPackageFolder().GetResourceTreeElement());
        await Describe("A package", Ps2.GetResourceTreeElement());
        await Describe("A folder", _project.GetFolder(Global, "GameObject").GetResourceTreeElement());
        await Describe("A levels folder", _project.GetFolder(Ps2, "levels").GetResourceTreeElement());
        await Describe("A folder of levels", _project.GetFolder(Ps2, "levels", "earth").GetResourceTreeElement());
        await Describe("A chunk's folder", _project.GetFolder(Ps2, "levels", "earth", "beach").GetResourceTreeElement());
        await Describe("The startup chunk's folder", AssetManager.Get().GetAsset<Folder>(startup.Folder).GetResourceTreeElement());
        await Describe("A chunk", beach.GetResourceTreeElement());
        await Describe("The startup chunk", startup.Chunk.GetResourceTreeElement());
        await Describe("A game object", crate.GetResourceTreeElement());
        await Describe("A model", model.GetResourceTreeElement());
        await Describe("A startup file", icon.GetResourceTreeElement());
        foreach (var resource in beach.ChunkResources.Select(AssetManager.Get().GetAsset).OrderBy(resource => resource.GetType().Name, StringComparer.Ordinal))
        {
            await Describe("A chunk's resource", resource.GetResourceTreeElement());
        }

        foreach (var resource in AssetManager.Get().GetAllAssetsOf<CollisionSurface>().Cast<IAsset>().Concat([template, defaultParticles, collision, dynamicScenery]))
        {
            await Describe("The startup chunk's resource", resource.GetResourceTreeElement());
        }

        Snapshot.Check("ProjectTreeMenus.txt", lines);
    }

    private static string Marks(IAsset asset) => asset is Folder folder ? $" [{folder.Mark}]" : string.Empty;

    [AvaloniaFact]
    public void TheScenesMenusAreTheSnapshots()
    {
        _project.BuildProjectTree(Path.Combine(Ps2.Name, "levels"));
        AddCrashAndASurface();
        var beach = CreateChunk(_project.GetFolder(Ps2, "levels"), "beach");
        var bare = _project.Add(new LevelChunk { AdditionalPath = "levels/bare" }, "bare", package: Ps2);

        var lines = new List<string>();
        void Describe(string what, ViewportViewModel viewport, LevelChunk chunk)
        {
            foreach (var canCreate in new[] { true, false })
            {
                lines.Add($"{what}, {(canCreate ? "the cursor placed" : "no cursor")}:");
                lines.AddRange(viewport.CreateMenuEntries(chunk, canCreate).Select(entry => "  " + MenuLines.Of(entry)));
            }
        }

        var viewport = OpenViewport(beach, out _);
        Describe("A chunk's instances", viewport, beach);
        viewport.SetEditModeCommand.Execute(ViewportEditMode.Scenery).Subscribe();
        Describe("A chunk's placed meshes", viewport, beach);
        viewport.EditCollisionCommand.Execute().Subscribe();
        Describe("A chunk's collision", viewport, beach);
        viewport.Close();
        var bareViewport = OpenViewport(bare, out _);
        Describe("A chunk without resources", bareViewport, bare);
        bareViewport.SetEditModeCommand.Execute(ViewportEditMode.Scenery).Subscribe();
        Describe("A chunk without resources' placed meshes", bareViewport, bare);
        bareViewport.EditCollisionCommand.Execute().Subscribe();
        Describe("A chunk without resources' collision", bareViewport, bare);
        bareViewport.Close();
        Snapshot.Check("ViewportMenus.txt", lines);
    }

    [AvaloniaFact]
    public void TheChunkResourcesMenusAreTheSnapshots()
    {
        _project.BuildProjectTree(Path.Combine(Ps2.Name, "levels"), Path.Combine(Global.Name, "Startup"));
        AddCrashAndASurface();
        var beach = CreateChunk(_project.GetFolder(Ps2, "levels"), "beach");
        AddInstance<Camera>(beach, "View", asset => new CameraData(asset), 4);
        AddInstance<AiPosition>(beach, "Waypoint", asset => new AiPositionData(asset), 6);
        var startup = DefaultChunk();
        startup.Chunk.ChunkResources.Add(AssetManager.Get().GetAllAssetsOf<CollisionSurface>().Single().URI);

        var lines = new List<string>();
        void Describe(string what, LevelChunk chunk, bool withScene)
        {
            var viewport = new ViewportViewModel();
            var document = withScene ? new DocumentViewModel(chunk, viewport) : new DocumentViewModel(chunk);
            document.Initialize();
            viewport.Init(document);
            var tree = Assert.IsType<ChunkResourcesTreeViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.ChunkResources")!).Construct());
            var window = new Window { Content = new ContentControl { Content = tree }, Width = 400, Height = 700 };
            window.Show();
            for (var i = 0; i < 10; i++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            lines.Add($"# {what}");
            foreach (var row in tree.Folders.SelectMany(Rows))
            {
                lines.Add($"{row.Kind} '{row.Caption}'");
                lines.AddRange(tree.GetMenu(row).Select(entry => "  " + MenuLines.Of(entry)));
            }

            window.Close();
            viewport.Close();
        }

        Describe("A chunk with its scene", beach, true);
        Describe("A chunk without its scene", beach, false);
        Describe("The startup chunk", startup.Chunk, true);
        Snapshot.Check("ChunkResourcesMenus.txt", lines);
    }

    private static IEnumerable<ChunkResourceRow> Rows(ChunkResourceRow row) => row.Children.SelectMany(Rows).Prepend(row);

    [AvaloniaFact]
    public async Task ThePropertyMenusAreTheSnapshots()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "levels"));
        AddCrashAndASurface();
        var camera = _project.Add(new Camera { Chunk = "default", LayoutID = 4 }, "Camera");
        camera.SetData(new CameraData(camera) { BlendTime = 2.0f });
        var cameraDocument = new DocumentViewModel(camera);
        cameraDocument.Initialize();
        var blendTime = Activated(cameraDocument, "Root.AssetData.BlendTime");
        var chunk = CreateChunk(_project.GetFolder(Global, "levels"), "hub");
        var chunkDocument = new DocumentViewModel(chunk);
        chunkDocument.Initialize();
        const string crashFloat = "Root.ChunkResources[3][data].AssetData.ObjectId[data].AssetData.FloatProperties[0]";
        var shared = Activated(chunkDocument, crashFloat);

        var lines = new List<string>();
        void Describe(string what, DocumentNodeViewModel node, string? whyNot)
        {
            lines.Add($"{what}:");
            lines.AddRange(PropertyMenu.Items(node, whyNot).Select(item => "  " + MenuLines.Of(item)));
        }

        Describe("A value with values copied", blendTime, null);
        Describe("A value without values copied", blendTime, "No values are copied");
        Describe("An asset's header", Activated(cameraDocument, "Root"), null);
        Describe("A chunk's shared value", shared, null);
        chunkDocument.PropertyGraph.Find(crashFloat)!.SetValue(2.5f);
        await Task.Yield();
        Describe("A chunk's own value", shared, "This value is grayed out");
        Snapshot.Check("PropertyMenus.txt", lines);
    }

    private static DocumentNodeViewModel Activated(DocumentViewModel document, string path)
    {
        var editor = EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find(path)!).Construct();
        editor.Activator.Activate();
        return editor;
    }

    private void AddCrashAndASurface()
    {
        var crash = _project.Add(new GameObject(), "Crash", 0x0);
        var crashData = new GameObjectData(crash) { Name = "Crash" };
        crashData.FloatProperties.Add(1.5f);
        crash.SetData(crashData);
        crash.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var surface = new CollisionSurface { Chunk = "default", LayoutID = ChunkLayouts.CollisionSurfaces };
        surface.Parameters.Add(CollisionSurface.EditorColorParameter, CollisionSurface.DefaultColors[0]);
        _project.Add(surface, "Surface", 0x0);
        surface.SetData(new CollisionSurfaceData(surface));
    }

    // Made the way Create Asset makes it
    private static T Create<T>(Folder folder, string name, Func<IAsset, AbstractAssetData> data) where T : IAsset
    {
        var asset = (T)AssetFactory.CreateAsset(typeof(T), folder, name, string.Empty, TwinIdGeneratorServiceProvider.GetGenerator(typeof(T)), created =>
        {
            created.SetData(data(created));
            return AssetCreationStatus.Success;
        })!;
        asset.Serialize(SerializationFlags.FixReferences);
        return asset;
    }

    private static LevelChunk CreateChunk(Folder folder, string name)
    {
        return (LevelChunk)AssetFactory.CreateAsset(typeof(LevelChunk), folder, name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<LevelChunk>(), asset => AssetDataFactory.CreateChunkData(folder, asset))!;
    }

    // The global package's default chunk in a folder of its own, the way opening a project finds it
    private (LevelChunk Chunk, LabURI Folder) DefaultChunk()
    {
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "startup" }, "default");
        var startup = _project.GetFolder(Global, "Startup");
        var folder = new Folder("default")
        {
            Parent = startup.URI,
            Mark = FolderMark.Normal | FolderMark.IsChunk,
            Package = Global.URI,
        };
        _project.AssetManager.AddAsset(folder);
        folder.AddChild(chunk.URI);
        startup.AddChild(folder.URI);
        return (chunk, folder.URI);
    }

    private T AddInstance<T>(LevelChunk chunk, string name, Func<IAsset, AbstractAssetData> data, int layout) where T : SerializableInstance, new()
    {
        var instance = _project.Add(new T { Chunk = chunk.AdditionalPath!, AdditionalPath = chunk.AdditionalPath, LayoutID = layout }, name, package: chunk.Package == Ps2.URI ? Ps2 : Global);
        instance.SetData(data(instance));
        chunk.ChunkResources.Add(instance.URI);
        return instance;
    }

    private static ViewportViewModel OpenViewport(LevelChunk chunk, out DocumentViewModel document)
    {
        document = new DocumentViewModel(chunk);
        document.Initialize();
        var viewport = new ViewportViewModel();
        viewport.Init(document);
        return viewport;
    }

    private sealed class Panels(object[] panels) : IServiceProvider
    {
        public object? GetService(Type serviceType) => panels.FirstOrDefault(panel => panel.GetType() == serviceType);
    }
}
