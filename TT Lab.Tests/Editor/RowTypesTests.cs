using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.ResourceTree;
using Path = TT_Lab.Assets.Instance.Path;

namespace TT_Lab.Tests.Editor;

// Each asset's project tree row is of the kind its type has (their menus, double clicks and children differ), made once and kept with
// the asset, and an unsaved asset forgotten takes its row out of the tree without making one
[Collection(ProjectCollection.Name)]
public sealed class RowTypesTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    public static TheoryData<Type, Type> Rows => new()
    {
        { typeof(Folder), typeof(FolderElementViewModel) },
        { typeof(DiscFile), typeof(DiscFileElementViewModel) },
        { typeof(Package), typeof(PackageElementViewModel) },
        { typeof(LevelChunk), typeof(ChunkElementViewModel) },
        { typeof(ChunkLinks), typeof(ChunkLinksElementViewModel) },
        { typeof(Collision), typeof(CollisionElementViewModel) },
        { typeof(DynamicScenery), typeof(DynamicSceneryElementViewModel) },
        { typeof(Particles), typeof(ParticlesElementViewModel) },
        // The default chunk's particles have every chunk's particles' row
        { typeof(DefaultParticles), typeof(ParticlesElementViewModel) },
        { typeof(Scenery), typeof(SceneryElementViewModel) },
        { typeof(AiPath), typeof(InstanceElementGenericViewModel<AiPath>) },
        { typeof(AiPosition), typeof(InstanceElementGenericViewModel<AiPosition>) },
        { typeof(Camera), typeof(InstanceElementGenericViewModel<Camera>) },
        { typeof(CollisionSurface), typeof(InstanceElementGenericViewModel<CollisionSurface>) },
        { typeof(InstanceTemplate), typeof(InstanceElementGenericViewModel<InstanceTemplate>) },
        { typeof(ObjectInstance), typeof(InstanceElementGenericViewModel<ObjectInstance>) },
        { typeof(Path), typeof(InstanceElementGenericViewModel<Path>) },
        { typeof(Position), typeof(InstanceElementGenericViewModel<Position>) },
        { typeof(Trigger), typeof(InstanceElementGenericViewModel<Trigger>) },
        // Every other asset has the plain row
        { typeof(GameObject), typeof(ResourceTreeElementViewModel) },
        { typeof(Texture), typeof(ResourceTreeElementViewModel) },
    };

    private IAsset Make(Type type)
    {
        if (type == typeof(DiscFile))
        {
            var video = System.IO.Path.Combine(_project.Project.ProjectPath, "disc", "ps2", "FMV", "Attract.pss");
            var file = new DiscFile(_project.Project.ProjectPath, DiscFileTool.Video, video, [video]);
            _project.AssetManager.AddAsset(file);
            return file;
        }

        var asset = (SerializableAsset)Activator.CreateInstance(type)!;
        if (asset is SerializableInstance instance)
        {
            instance.Chunk = "levels/rows";
        }

        return _project.Add(asset, $"Row of {type.Name}");
    }

    private ObjectInstance AddInstance(string name, uint id) =>
        _project.Add(new ObjectInstance { Chunk = "levels/rows", LayoutID = 0 }, name, id);

    [Theory]
    [MemberData(nameof(Rows))]
    public void EveryAssetHasTheRowOfItsKind(Type assetType, Type rowType)
    {
        var asset = Make(assetType);

        var row = asset.GetResourceTreeElement();

        Assert.Equal(rowType, row.GetType());
        Assert.Same(asset, row.Asset);
    }

    [Fact]
    public void AnAssetsRowIsMadeOnceUnderTheParentItWasFirstAskedFor()
    {
        var folderRow = _project.Add(new Folder(), "Rows").GetResourceTreeElement();
        var otherRow = _project.Add(new Folder(), "Other").GetResourceTreeElement();
        var gameObject = _project.Add(new GameObject(), "Crate");

        var row = gameObject.GetResourceTreeElement(folderRow);

        Assert.Same(folderRow, row.Parent);
        Assert.Same(row, gameObject.GetResourceTreeElement());
        Assert.Same(row, gameObject.GetResourceTreeElement(otherRow));
        Assert.Same(folderRow, row.Parent);
    }

    [Fact]
    public void AFolderMakesTheRowsOfWhatItHolds()
    {
        var folder = _project.Add(new Folder(), "Layout");
        var kept = AddInstance("Kept", 1);
        var placed = AddInstance("Placed", 2);
        folder.AddChild(kept);
        folder.AddChild(placed);

        var folderRow = folder.GetResourceTreeElement();

        Assert.Equal(["Kept", "Placed"], folderRow.GetInternalChildren()!.Select(row => row.Alias));
        Assert.Same(kept.GetResourceTreeElement(), folderRow.GetInternalChildren()![0]);
        Assert.Same(folderRow, placed.GetResourceTreeElement().Parent);
    }

    [Fact]
    public void ForgettingAnUnsavedAssetTakesItsRowOutOfTheTreeWithoutMakingOne()
    {
        var folder = _project.Add(new Folder(), "Layout");
        var kept = AddInstance("Kept", 1);
        var placed = AddInstance("Placed", 2);
        var rowless = AddInstance("Rowless", 3);
        folder.AddChild(kept);
        folder.AddChild(placed);
        var folderRow = folder.GetResourceTreeElement();
        var placedRow = placed.GetResourceTreeElement();

        AssetDeletion.ForgetUnsaved(placed);

        Assert.Equal(["Kept"], folderRow.GetInternalChildren()!.Select(row => row.Alias));
        Assert.Equal(["Kept"], folderRow.Children!.Select(row => row.Alias));
        Assert.Null(placedRow.Parent);
        Assert.Equal([kept.URI], folder.Children);
        Assert.False(_project.AssetManager.DoesAssetExist(placed.URI));

        AssetDeletion.ForgetUnsaved(rowless);

        Assert.Equal(["Kept"], folderRow.GetInternalChildren()!.Select(row => row.Alias));
        Assert.False(_project.AssetManager.DoesAssetExist(rowless.URI));
        // Had forgetting made it a row, the one asked for now would be that one, under nothing
        _project.AssetManager.AddAsset(rowless);
        Assert.Same(folderRow, rowless.GetResourceTreeElement(folderRow).Parent);
    }

    // A plugin's kind of asset
    private interface IPluginAsset : IAsset
    {
    }

    // Rows go by an asset's class and its base classes, a row registered for an interface would never be made
    [Fact]
    public void ARowRegisteredForAnInterfaceIsRefused()
    {
        Assert.Throws<ArgumentException>(() => ResourceTreeRows.Register<IPluginAsset>((asset, parent) => new ResourceTreeElementViewModel(asset.URI, parent)));
        Assert.Throws<ArgumentException>(() => ResourceTreeRows.Register<IAsset>((asset, parent) => new ResourceTreeElementViewModel(asset.URI, parent)));
    }
}
