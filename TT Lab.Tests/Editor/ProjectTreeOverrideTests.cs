using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Blueprints;
using TT_Lab.Commands;
using TT_Lab.Project;
using TT_Lab.Tests.Commands;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.ResourceTree;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// The project tree marks the game's assets while their packages are read-only and what the project's overrides have of their own, lists what's
// taken out of a game's chunk under the chunk's row and offers Revert override and Put back; the project's package's folders of the game's
// chunks aren't folders of the tree
[Collection(ProjectCollection.Name)]
public sealed class ProjectTreeOverrideTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new(legacy: false);
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _asked = OverrideCommands.Ask;

    public void Dispose()
    {
        OverrideCommands.Ask = _asked;
        _project.Dispose();
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private GameObject AddCrabObject()
    {
        var crab = _project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2 });
        return crab;
    }

    private ObjectInstance AddInstance(string name, UInt32 id)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = Beach, AdditionalPath = Beach, LayoutID = 0 }, name, id, Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance));
        return instance;
    }

    private LevelChunk AddBeach(params IAsset[] resources)
    {
        return _project.Add(new LevelChunk { AdditionalPath = Beach, ChunkResources = [..resources.Select(resource => resource.URI)] }, "beach", 0, Project.Ps2Package);
    }

    private void WriteRetail()
    {
        _project.WriteRetail();
        _project.BuildProjectTree();
    }

    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task<MenuItem> Item(ResourceTreeElementViewModel row, string startsWith)
    {
        await row.CreateContextMenuAction();
        return row.MenuOptions.Single(item => MenuLines.Of(item).StartsWith(startsWith, StringComparison.Ordinal));
    }

    private static async Task<List<string>> Menu(ResourceTreeElementViewModel row)
    {
        await row.CreateContextMenuAction();
        return row.MenuOptions.Select(MenuLines.Of).ToList();
    }

    private static async Task Until(Func<bool> done)
    {
        for (var tries = 0; tries < 200 && !done(); tries++)
        {
            Pump();
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    // The game's assets are marked read-only, a game's package's row shows a lock, and an asset's row follows what the project's override
    // has of its own as it's saved and reverted
    [AvaloniaFact]
    public async Task RowsFollowTheProjectsOverrides()
    {
        var crab = AddCrabObject();
        WriteRetail();
        var row = crab.GetResourceTreeElement();
        var changed = new List<string?>();
        row.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.True(row.IsReadOnlyPackageAsset);
        Assert.False(row.IsOverridden);
        Assert.Equal("Retail (read-only): edits become overrides in Test", row.RowTip);
        Assert.True(Project.GlobalPackagePS2.GetPackageFolder().GetResourceTreeElement().ShowsLock);
        Assert.False(Project.BasePackage.GetPackageFolder().GetResourceTreeElement().ShowsLock);
        Assert.DoesNotContain(await Menu(row), line => line.StartsWith("Revert override", StringComparison.Ordinal));

        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;
        crab.Save();
        Pump();

        Assert.True(row.IsOverridden);
        Assert.Contains(nameof(ResourceTreeElementViewModel.IsOverridden), changed);
        Assert.Contains("Overridden in Test: values", row.RowTip);

        // Reverted from its row, after asking
        var asked = new List<string>();
        OverrideCommands.Ask = (title, message, answers) =>
        {
            asked.Add(message);
            return Task.FromResult<int?>(0);
        };
        (await Item(row, "Revert override")).Command!.Execute(null);
        await Until(() => !Project.Overrides.HasProjectOverride(crab));

        Assert.Contains("Crab goes back to the game's", Assert.Single(asked));
        Assert.Equal((byte)2, ((IAsset)crab).GetData<GameObjectData>().ExitPointCount);
        Pump();
        Assert.False(row.IsOverridden);
        Assert.False(File.Exists(OverrideStore.PathOf(Project.Overrides.Layers.Single(layer => layer.IsWritable), crab.URI)));
    }

    // A game's graph whose blueprint layout alone the project moved is overridden all the same, its row's tip says it's the layout
    // (decision 10 of the blueprints' plan)
    [AvaloniaFact]
    public void ALayoutOnlyOverrideIsTheBlueprintLayout()
    {
        var walk = _project.Add(new BehaviourGraph(), "COM_WALK", 0x11);
        walk.SetData(new BehaviourGraphData(walk)
        {
            Graph = "behaviour COM_WALK {\n   state Idle() {\n   }\n}\n", Blueprint = BlueprintLayout.Empty.WithState("Idle", new BlueprintPoint(0, 0))
        });
        WriteRetail();
        var row = walk.GetResourceTreeElement();
        Assert.False(row.IsOverridden);

        var data = ((IAsset)walk).GetData<BehaviourGraphData>();
        data.Blueprint = data.Blueprint!.WithState("Idle", new BlueprintPoint(40, 0));
        walk.Save();
        Pump();

        Assert.True(row.IsOverridden);
        Assert.Contains("Overridden in Test: blueprint layout", row.RowTip);
    }

    // What's taken out of a game's chunk is listed in a group under the chunk's row, grayed, and put back from its row
    [AvaloniaFact]
    public async Task AChunksRowListsWhatsTakenOutOfIt()
    {
        var first = AddInstance("Crab 0", 0);
        var second = AddInstance("Crab 1", 1);
        var beach = AddBeach(first, second);
        WriteRetail();
        var chunkRow = (FolderElementViewModel)beach.GetChunkFolder().GetResourceTreeElement();
        Assert.Null(chunkRow.TakenOut);
        Assert.Null(chunkRow.Children);

        Assert.True(await ChunkTakeOut.TakeOutAsync([first]));
        Pump();

        var group = Assert.IsType<TakenOutGroupViewModel>(Assert.Single(chunkRow.Children!));
        var takenOut = Assert.Single(group.Children!);
        Assert.Same(first, takenOut.Asset);
        Assert.True(takenOut.IsTakenOut);
        Assert.False(takenOut.IsEnabled);
        Assert.Contains("Taken out of beach", takenOut.RowTip);
        Assert.True(chunkRow.IsOverridden);
        // The group has nothing to do of its own
        Assert.Empty(await Menu(group));
        Assert.Contains(await Menu(takenOut), line => line.StartsWith("Put back into beach", StringComparison.Ordinal));

        (await Item(takenOut, "Put back into beach")).Command!.Execute(null);
        await Until(() => beach.ChunkResources.Contains(first.URI));
        Pump();

        Assert.Equal([first.URI, second.URI], beach.ChunkResources);
        Assert.Null(chunkRow.TakenOut);
        Assert.Null(chunkRow.Children);
        Assert.False(chunkRow.IsOverridden);
    }

    // Reverting a chunk's override can delete what the project added to it, which isn't among its resources once it's reverted
    [AvaloniaFact]
    public async Task RevertingAChunkOffersToDeleteItsAdditions()
    {
        var first = AddInstance("Crab 0", 0);
        var beach = AddBeach(first);
        WriteRetail();
        var added = (ObjectInstance)TT_Lab.Assets.Factory.AssetFactory.CreateAsset(typeof(ObjectInstance), beach.GetChunkFolder(), "Crab 1", string.Empty,
            TT_Lab.ServiceProviders.TwinIdGeneratorServiceProvider.GetGeneratorForChunk(typeof(ObjectInstance), beach, Twinsanity.TwinsanityInterchange.Enumerations.Enums.Layouts.LAYER_1),
            asset =>
            {
                var instance = (ObjectInstance)asset;
                instance.Chunk = Beach;
                instance.AdditionalPath = Beach;
                instance.RegenerateLinks();
                asset.SetData(new ObjectInstanceData(asset));
                return TT_Lab.Assets.Factory.AssetCreationStatus.Success;
            }, Twinsanity.TwinsanityInterchange.Enumerations.Enums.Layouts.LAYER_1)!;
        beach.ChunkResources.Add(added.URI);
        beach.Save();
        var asked = new List<IReadOnlyList<string>>();
        OverrideCommands.Ask = (_, _, answers) =>
        {
            asked.Add(answers);
            return Task.FromResult<int?>(0);
        };

        var chunkRow = beach.GetChunkFolder().GetResourceTreeElement();
        (await Item(chunkRow, "Revert override")).Command!.Execute(null);
        await Until(() => !_project.AssetManager.DoesAssetExist(added.URI));

        Assert.Equal(["Revert and Delete What Was Added", "Revert, Keep What Was Added"], Assert.Single(asked));
        Assert.Equal([first.URI], beach.ChunkResources);
        Assert.False(Project.Overrides.HasProjectOverride(beach));
        Assert.False(File.Exists(Path.Combine(_project.AssetsPath, "Test", "PS2", Beach, "ObjectInstance", "Layout_0", "Crab 1.json")));
    }

    // The project's package keeps its overrides and additions of the game's chunks under the game's packages' names: no folders of the tree,
    // and neither are folders of nothing but those. What the project made there for the game's assets shows
    [AvaloniaFact]
    public void TheProjectsFoldersOfTheGamesChunksArentFolders()
    {
        var crab = AddInstance("Crab 0", 0);
        var beach = AddBeach(crab);
        WriteRetail();
        ((IAsset)crab).GetData<ObjectInstanceData>().RefListIndex = 4;
        crab.Save();
        _project.Manager.SyncProjectTree();

        var own = Project.BasePackage.GetPackageFolder();
        Assert.True(Directory.Exists(Path.Combine(_project.AssetsPath, "Test", "PS2", Beach)));
        Assert.DoesNotContain(own.Children.Select(_project.AssetManager.GetAsset), child => child.Alias == RetailPackages.Ps2);

        var placeholder = PlaceholderAssets.GetOrCreate(typeof(GameObject), Project.Ps2Package.URI);
        Assert.Equal($"res://Test/PS2/GameObject/{PlaceholderAssets.PlaceholderName}", placeholder.ToString());
        _project.Manager.SyncProjectTree();

        var games = _project.GetFolder(Project.BasePackage, RetailPackages.Ps2);
        Assert.Equal(["GameObject"], games.Children.Select(_project.AssetManager.GetAsset).Select(child => child.Alias));
        Assert.Contains(placeholder, _project.GetFolder(Project.BasePackage, RetailPackages.Ps2, "GameObject").Children);
        Assert.Same(beach, LevelChunk.Owning(crab));
    }
}
