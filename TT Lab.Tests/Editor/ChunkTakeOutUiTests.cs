using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.AssetData;
using TT_Lab.Tests.Commands;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.ResourceTree;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// Taking resources out of a chunk in its scene fixes the links of the chunk's other resources to them in the same step of its history
[Collection(ProjectCollection.Name)]
public sealed class ChunkTakeOutUiTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    private T AddInstance<T>(LevelChunk chunk, string name, UInt32 id, Func<IAsset, AbstractAssetData> data, int layout = 0) where T : SerializableInstance, new()
    {
        var instance = _project.Add(new T { Chunk = Beach, AdditionalPath = Beach, LayoutID = layout }, name, id, _project.Project.Ps2Package);
        instance.SetData(data(instance));
        chunk.ChunkResources.Add(instance.URI);
        return instance;
    }

    private static (DocumentViewModel Document, ViewportViewModel Viewport) Open(LevelChunk chunk)
    {
        var viewport = new ViewportViewModel();
        var document = new DocumentViewModel(chunk, viewport);
        document.Initialize();
        viewport.Init(document);
        return (document, viewport);
    }

    // The game's folders make nothing while they're read-only, a folder of the user's own does
    [AvaloniaFact]
    public async Task TheGamesFoldersMakeNothing()
    {
        _project.WriteRetail();
        _project.BuildProjectTree(Path.Combine(_project.Project.Ps2Package.Name, "Texture"), Path.Combine(_project.Project.BasePackage.Name, "Texture"));
        async Task<string> CreateItem(ResourceTreeElementViewModel row)
        {
            await row.CreateContextMenuAction();
            return row.MenuOptions.Select(MenuLines.Of).Single(line => line.StartsWith("Create Asset", StringComparison.Ordinal));
        }

        Assert.Contains("disabled", await CreateItem(_project.GetFolder(_project.Project.Ps2Package, "Texture").GetResourceTreeElement()));
        Assert.Contains("make it in one of your packages", await CreateItem(_project.GetFolder(_project.Project.Ps2Package, "Texture").GetResourceTreeElement()));
        Assert.DoesNotContain("disabled", await CreateItem(_project.GetFolder(_project.Project.BasePackage, "Texture").GetResourceTreeElement()));
    }

    // The game finds the default chunk's collision surfaces by their IDs: neither its scene nor its Chunk Resources panel takes one out, the
    // panel's Delete says why
    [AvaloniaFact]
    public void TheDefaultChunksSurfacesStayInItsSceneAndPanel()
    {
        var global = _project.Project.GlobalPackagePS2;
        var defaultChunk = _project.Add(new LevelChunk { AdditionalPath = "startup" }, "default", 0, global);
        var surface = _project.Add(new CollisionSurface { Chunk = "startup", AdditionalPath = "startup", LayoutID = ChunkLayouts.CollisionSurfaces }, "Wood", 0, global);
        surface.SetData(new CollisionSurfaceData(surface));
        defaultChunk.ChunkResources.Add(surface.URI);
        var crab = _project.Add(new ObjectInstance { Chunk = "startup", AdditionalPath = "startup", LayoutID = 0 }, "Crab 0", 0, global);
        crab.SetData(new ObjectInstanceData(crab));
        defaultChunk.ChunkResources.Add(crab.URI);
        var (document, viewport) = Open(defaultChunk);
        var resources = document.PropertyGraph.Root.Find(nameof(LevelChunk.ChunkResources))!;
        Assert.Contains("default chunk's collision surfaces", ChunkTakeOut.WhyStays(surface));
        Assert.Null(ChunkTakeOut.WhyStays(crab));

        viewport.DeleteResources([resources.Children[0], resources.Children[1]]);

        Assert.Equal([surface.URI], defaultChunk.ChunkResources);
        // The panel's rows are made as it's shown
        var tree = Assert.IsType<ChunkResourcesTreeViewModel>(EditorDescRegistry.GetDesc(document, resources).Construct());
        var window = new Window { Content = new ContentControl { Content = tree }, Width = 400, Height = 700 };
        window.Show();
        for (var i = 0; i < 200 && !Rows(tree.Folders).Any(row => row.Uri == surface.URI); i++)
        {
            Dispatcher.UIThread.RunJobs();
        }

        var row = Rows(tree.Folders).Single(row => row.Uri == surface.URI);
        var delete = tree.GetMenu(row).Single(entry => entry.Header.StartsWith("Delete", StringComparison.Ordinal));
        Assert.False(delete.IsEnabled);
        Assert.Contains("default chunk's collision surfaces", delete.Reason);
        tree.Delete(row);
        Assert.Equal([surface.URI], defaultChunk.ChunkResources);
        window.Close();

        static IEnumerable<ChunkResourceRow> Rows(IEnumerable<ChunkResourceRow> rows) => rows.SelectMany(row => Rows(row.Children).Prepend(row));
    }

    [AvaloniaFact]
    public void DeletingInTheSceneFixesTheLinksInTheSameStep()
    {
        var chunk = _project.Add(new LevelChunk { AdditionalPath = Beach }, "beach", 0, _project.Project.Ps2Package);
        var crab = AddInstance<ObjectInstance>(chunk, "Crab 0", 0, asset => new ObjectInstanceData(asset));
        var other = AddInstance<ObjectInstance>(chunk, "Crab 1", 1, asset => new ObjectInstanceData(asset) { Instances = [crab.URI] });
        var box = AddInstance<Trigger>(chunk, "Box", 0, asset => new TriggerData(asset) { Instances = [crab.URI, other.URI] });
        var (document, viewport) = Open(chunk);
        var resources = document.PropertyGraph.Root.Find(nameof(LevelChunk.ChunkResources))!;
        var steps = document.History.Root.Children.Count;

        viewport.DeleteResources([resources.Children[0]]);

        Assert.Equal([other.URI, box.URI], chunk.ChunkResources);
        Assert.Empty(((IAsset)other).GetData<ObjectInstanceData>().Instances);
        Assert.Equal([other.URI], ((IAsset)box).GetData<TriggerData>().Instances);
        // One step for all of it
        Assert.Equal(steps + 1, document.History.Root.Children.Count);

        document.History.Undo();
        Assert.Equal([crab.URI, other.URI, box.URI], chunk.ChunkResources);
        Assert.Equal([crab.URI], ((IAsset)other).GetData<ObjectInstanceData>().Instances);
        Assert.Equal([crab.URI, other.URI], ((IAsset)box).GetData<TriggerData>().Instances);

        document.History.Redo();
        Assert.Equal([other.URI, box.URI], chunk.ChunkResources);
        Assert.Empty(((IAsset)other).GetData<ObjectInstanceData>().Instances);
        Assert.Equal([other.URI], ((IAsset)box).GetData<TriggerData>().Instances);
    }
}
