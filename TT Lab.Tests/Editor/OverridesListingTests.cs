using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Commands;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Commands;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.Tests.Editor;

// The project's own package lists what it changed of the game's packages and its mods' where those have it, under a group named after the
// package: the assets its overrides have something of their own of, and the chunks it changed anything in with what it changed of them under
// them (overridden and added resources, a Taken out group). The rows are the listing's own, they follow what changes and the tree's search
[Collection(ProjectCollection.Name)]
public sealed class OverridesListingTests : IDisposable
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

    private ResourceTreeElementViewModel ProjectRow => Project.BasePackage.GetPackageFolder().GetResourceTreeElement();

    private GameObject AddObject(string name, UInt32 id, Package? package = null)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package);
        gameObject.SetData(new GameObjectData(gameObject) { Name = name.ToUpperInvariant(), ExitPointCount = 2 });
        return gameObject;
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

    private static void Change(GameObject gameObject, byte exitPoints)
    {
        ((IAsset)gameObject).GetData<GameObjectData>().ExitPointCount = exitPoints;
        gameObject.Save();
        Pump();
    }

    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task Until(Func<bool> done)
    {
        for (var tries = 0; tries < 250 && !done(); tries++)
        {
            Pump();
            await Task.Delay(20);
        }

        Assert.True(done());
    }

    // The row of the names under the row, among all it has
    private static ResourceTreeElementViewModel Row(ResourceTreeElementViewModel row, params string[] names)
    {
        foreach (var name in names)
        {
            row = Assert.Single(row.GetInternalChildren() ?? [], child => child.Alias == name);
        }

        return row;
    }

    private static bool Lists(ResourceTreeElementViewModel row, string name) => row.GetInternalChildren()?.Any(child => child.Alias == name) == true;

    private ListedChunkViewModel BeachRow() => Assert.IsType<ListedChunkViewModel>(Row(ProjectRow, RetailPackages.Ps2, "levels", "earth", "hub", "beach"));

    private static async Task<List<string>> Menu(ResourceTreeElementViewModel row)
    {
        await row.CreateContextMenuAction();
        return row.MenuOptions.Select(MenuLines.Of).ToList();
    }

    private static async Task<MenuItem> Item(ResourceTreeElementViewModel row, string startsWith)
    {
        await row.CreateContextMenuAction();
        return row.MenuOptions.Single(item => MenuLines.Of(item).StartsWith(startsWith, StringComparison.Ordinal));
    }

    // An override saved shows in the project's package under its package's group and folders, with the game's row's marks and menu; it goes
    // with the override and comes back with the project opened again
    [AvaloniaFact]
    public async Task AnOverrideShowsWhereItsPackageHasItAndGoesWithIt()
    {
        var crab = AddObject("Crab", 0x10);
        var shell = AddObject("Shell", 0x11);
        WriteRetail();
        Assert.False(Lists(ProjectRow, RetailPackages.GlobalPs2));

        Change(crab, 5);
        var group = Row(ProjectRow, RetailPackages.GlobalPs2);
        var folder = Row(group, "GameObject");
        var row = Assert.IsType<ListedAssetViewModel>(Row(folder, "Crab"));
        Assert.Same(crab, row.Asset);
        Assert.True(row.IsOverridden);
        Assert.False(row.IsAddition);
        Assert.Equal(crab.GetResourceTreeElement().RowTip, row.RowTip);
        Assert.Contains("Overridden in Test: values", row.RowTip);
        Assert.Contains(await Menu(row), line => line.StartsWith("Revert override", StringComparison.Ordinal));
        // The game's own row keeps its badge, the listing's folders are no assets and have nothing to do
        Assert.True(crab.GetResourceTreeElement().IsOverridden);
        Assert.IsType<ListedFolderViewModel>(group);
        Assert.Empty(await Menu(group));
        Assert.Empty(await Menu(folder));

        // Another override goes among them in the order of their names, the folders that stay stay open
        group.IsExpanded = true;
        folder.IsExpanded = true;
        Change(shell, 6);
        Assert.Same(group, Row(ProjectRow, RetailPackages.GlobalPs2));
        Assert.Same(folder, Row(group, "GameObject"));
        Assert.True(folder.IsExpanded);
        Assert.Equal(["Crab", "Shell"], folder.GetInternalChildren()!.Select(child => child.Alias));

        OverrideCommands.Ask = (_, _, _) => Task.FromResult<int?>(0);
        (await Item(row, "Revert override")).Command!.Execute(null);
        await Until(() => !Project.Overrides.HasProjectOverride(crab));
        Pump();
        Assert.Equal(["Shell"], folder.GetInternalChildren()!.Select(child => child.Alias));

        await _project.ReopenAsync();
        _project.Manager.BuildProjectTree(follows: false);
        var reopened = Assert.IsType<ListedAssetViewModel>(Row(ProjectRow, RetailPackages.GlobalPs2, "GameObject", "Shell"));
        Assert.Same(Project.AssetManager.GetAsset(shell.URI), reopened.Asset);

        var shellAgain = Project.AssetManager.GetAsset<GameObject>(shell.URI);
        Change(shellAgain, 2);
        Assert.False(Lists(ProjectRow, RetailPackages.GlobalPs2));
    }

    // Locating an asset finds its own row where its package has it, not the listing's: the project's package (Test) comes before XBOX
    [AvaloniaFact]
    public void LocatingFindsTheAssetsOwnRow()
    {
        var crab = AddObject("Crab", 0x10, Project.XboxPackage);
        WriteRetail();
        Change(crab, 5);
        Assert.IsType<ListedAssetViewModel>(Row(ProjectRow, RetailPackages.Xbox, "GameObject", "Crab"));

        var path = ProjectTreeViewModel.RowPathFor(crab, _project.Tree.FullProjectTree)!;
        Assert.Same(crab.GetResourceTreeElement(), path[^1]);
        Assert.DoesNotContain(path, row => row.IsOverrideListing);
    }

    // A chunk whose instance alone the project overrides is listed for it: the chunk's row like the game's, the instance's row under it
    [AvaloniaFact]
    public async Task AChunkIsListedWithTheResourcesItsOverridesChanged()
    {
        var crab = AddInstance("Crab 0", 0);
        var other = AddInstance("Crab 1", 1);
        var beach = AddBeach(crab, other);
        WriteRetail();
        Assert.False(Lists(ProjectRow, RetailPackages.Ps2));

        ((IAsset)crab).GetData<ObjectInstanceData>().RefListIndex = 4;
        crab.Save();
        Pump();

        var chunkRow = BeachRow();
        Assert.Same(beach, chunkRow.Chunk);
        Assert.Same(beach.GetChunkFolder(), chunkRow.Asset);
        Assert.False(chunkRow.IsOverridden);
        var row = Assert.IsType<ListedAssetViewModel>(Assert.Single(chunkRow.Children!));
        Assert.Same(crab, row.Asset);
        Assert.True(row.IsOverridden);
        Assert.Contains(await Menu(row), line => line.StartsWith("Revert override", StringComparison.Ordinal));
        // The chunk's row offers what the game's chunk's row does
        Assert.Equal(await Menu(beach.GetChunkFolder().GetResourceTreeElement()), await Menu(chunkRow));
    }

    // Opening a level chunk's resource's row opens the chunk's scene inspecting it
    [AvaloniaFact]
    public async Task OpeningAResourcesRowOpensItsChunkInspectingIt()
    {
        var crab = AddInstance("Crab 0", 0);
        var beach = AddBeach(crab);
        WriteRetail();
        ((IAsset)crab).GetData<ObjectInstanceData>().RefListIndex = 4;
        crab.Save();
        Pump();
        using var editors = new TestEditors();

        Assert.Single(BeachRow().Children!).CreateEditor();

        var scenes = editors.Editors.ScenesEditorsViewModel;
        await Until(() => scenes.Tabs.FirstOrDefault(tab => tab.EditableResource == beach.URI) is { IsLoaded: true, Document.Inspector: not null });
        var document = scenes.Tabs.Single(tab => tab.EditableResource == beach.URI).Document!;
        Assert.Same(document.FindChunkResource(crab.URI), document.Inspector!.Property);
    }

    // A chunk the project only took an instance out of is listed with its Taken out group, the instance's row the listing's own, and leaves
    // the listing once it's put back
    [AvaloniaFact]
    public async Task AChunkWithATakeOutIsListedWithItsTakenOutGroup()
    {
        var first = AddInstance("Crab 0", 0);
        var second = AddInstance("Crab 1", 1);
        var beach = AddBeach(first, second);
        WriteRetail();

        Assert.True(await ChunkTakeOut.TakeOutAsync([first]));
        Pump();

        var chunkRow = BeachRow();
        Assert.True(chunkRow.IsOverridden);
        var group = Assert.IsType<TakenOutGroupViewModel>(Assert.Single(chunkRow.Children!));
        Assert.Same(group, chunkRow.TakenOut);
        var takenOut = Assert.IsType<ListedAssetViewModel>(Assert.Single(group.Children!));
        Assert.Same(first, takenOut.Asset);
        Assert.False(takenOut.IsEnabled);
        // The game's chunk's row keeps its own group and rows
        var gamesRow = (FolderElementViewModel)beach.GetChunkFolder().GetResourceTreeElement();
        var gamesTakenOut = Assert.Single(gamesRow.TakenOut!.Children!);
        Assert.NotSame(takenOut, gamesTakenOut);
        Assert.Same(gamesRow.TakenOut, gamesTakenOut.Parent);
        Assert.Contains(await Menu(takenOut), line => line.StartsWith("Put back into beach", StringComparison.Ordinal));

        (await Item(takenOut, "Put back into beach")).Command!.Execute(null);
        await Until(() => beach.ChunkResources.Contains(first.URI));
        Pump();
        Assert.False(Lists(ProjectRow, RetailPackages.Ps2));
    }

    // What the project added to a game's chunk is listed under it with the Added badge, and goes when reverting the chunk deletes it
    [AvaloniaFact]
    public async Task AnAdditionIsListedUnderItsChunk()
    {
        var first = AddInstance("Crab 0", 0);
        var beach = AddBeach(first);
        WriteRetail();
        var added = AssetFactory.CreateAsset(typeof(ObjectInstance), beach.GetChunkFolder(), "Crab 1", string.Empty,
            TwinIdGeneratorServiceProvider.GetGeneratorForChunk(typeof(ObjectInstance), beach, Enums.Layouts.LAYER_1), asset =>
            {
                var instance = (ObjectInstance)asset;
                instance.Chunk = Beach;
                instance.AdditionalPath = Beach;
                instance.RegenerateLinks();
                asset.SetData(new ObjectInstanceData(asset));
                return AssetCreationStatus.Success;
            }, Enums.Layouts.LAYER_1)!;
        beach.ChunkResources.Add(added.URI);
        beach.Save();
        Pump();

        var chunkRow = BeachRow();
        Assert.True(chunkRow.IsOverridden);
        var row = Assert.IsType<ListedAssetViewModel>(Assert.Single(chunkRow.Children!));
        Assert.Same(added, row.Asset);
        Assert.True(row.IsAddition);
        Assert.False(row.IsOverridden);
        Assert.Contains("Added to beach in Test", row.RowTip);
        Assert.DoesNotContain(await Menu(row), line => line.StartsWith("Revert override", StringComparison.Ordinal));

        OverrideCommands.Ask = (_, _, _) => Task.FromResult<int?>(0);
        (await Item(chunkRow, "Revert override")).Command!.Execute(null);
        await Until(() => !_project.AssetManager.DoesAssetExist(added.URI));
        Pump();
        Assert.False(Lists(ProjectRow, RetailPackages.Ps2));
    }

    // The project's package's folder of a package's name (what it made for the package's assets, a placeholder) is the listing's group, the
    // listed rows among its own, whichever came first
    [AvaloniaFact]
    public void TheProjectsFolderOfAPackagesNameIsItsGroup()
    {
        var crab = AddObject("Crab", 0x10, Project.Ps2Package);
        var shell = AddObject("Shell", 0x11, Project.Ps2Package);
        WriteRetail();
        Change(crab, 5);
        Assert.IsType<ListedFolderViewModel>(Row(ProjectRow, RetailPackages.Ps2));
        var crabRow = Row(ProjectRow, RetailPackages.Ps2, "GameObject", "Crab");

        var placeholder = PlaceholderAssets.GetOrCreate(typeof(GameObject), Project.Ps2Package.URI);
        _project.Manager.SyncProjectTree();
        Pump();

        var group = Assert.Single(ProjectRow.GetInternalChildren()!, child => ProjectManager.TreeOrder.Equals(child.Alias, RetailPackages.Ps2));
        Assert.IsType<FolderElementViewModel>(group);
        var folder = Row(group, "GameObject");
        Assert.False(folder.IsOverrideListing);
        Assert.Equal(["Crab", PlaceholderAssets.PlaceholderName], folder.GetInternalChildren()!.Select(child => child.Alias));
        Assert.Same(crabRow, Row(folder, "Crab"));
        Assert.Same(folder, crabRow.Parent);
        Assert.Same(_project.AssetManager.GetAsset(placeholder), Row(folder, PlaceholderAssets.PlaceholderName).Asset);

        Change(shell, 6);
        Assert.Equal(["Crab", PlaceholderAssets.PlaceholderName, "Shell"], folder.GetInternalChildren()!.Select(child => child.Alias));
        Assert.IsType<ListedAssetViewModel>(Row(folder, "Shell"));
    }

    // The tree's search finds the listed rows like the others, a chunk's by its name whatever is listed under it
    [AvaloniaFact]
    public void TheSearchFindsListedRows()
    {
        var crab = AddObject("Crab", 0x10);
        AddObject("Shell", 0x11);
        var lobster = AddInstance("Lobster 0", 0);
        AddBeach(lobster);
        WriteRetail();
        Change(crab, 5);
        ((IAsset)lobster).GetData<ObjectInstanceData>().RefListIndex = 4;
        lobster.Save();
        Pump();

        _project.Tree.SearchAsset = "Cra";

        var assets = Assert.Single(_project.Tree.ProjectTree, row => row.Alias == "assets");
        ResourceTreeElementViewModel Shown(ResourceTreeElementViewModel row, params string[] names)
        {
            foreach (var name in names)
            {
                row = Assert.Single(row.Children!, child => child.Alias == name);
            }

            return row;
        }

        Assert.IsType<ListedAssetViewModel>(Shown(assets, Project.BasePackage.Name, RetailPackages.GlobalPs2, "GameObject", "Crab"));
        Assert.Same(crab.GetResourceTreeElement(), Shown(assets, RetailPackages.GlobalPs2, "GameObject", "Crab"));
        Assert.DoesNotContain(Shown(assets, RetailPackages.GlobalPs2, "GameObject").Children!, row => row.Alias == "Shell");

        _project.Tree.SearchAsset = "beach";
        var chunkRow = Assert.IsType<ListedChunkViewModel>(Shown(assets, Project.BasePackage.Name, RetailPackages.Ps2, "levels", "earth", "hub", "beach"));
        Assert.Empty(chunkRow.Children!);
    }

    // A big data file as long as the game's that changed while the project was closed (a sound's samples edited, a model Blender exported) is
    // taken for the game's while the tree looks without reading it, then read off the UI thread and listed once it isn't the game's bytes
    [AvaloniaFact]
    public async Task ABigDataFileAsLongAsTheGamesIsListedOnceItsComparedInTheBackground()
    {
        var walk = _project.Add(new BehaviourGraph(), "COM_WALK", 0x12);
        walk.SetData(new BehaviourGraphData(walk) { Graph = $"behaviour COM_WALK {{}}\n// a{new string(' ', 300 * 1024)}" });
        WriteRetail();
        var data = ((IAsset)walk).GetData<BehaviourGraphData>();
        data.Graph = data.Graph.Replace("// a", "// b");
        walk.Save();
        Pump();
        Assert.Equal(OverrideKinds.DataFile, OverrideMarks.Of(walk, readsBigFiles: false));
        Assert.IsType<ListedAssetViewModel>(Row(ProjectRow, RetailPackages.GlobalPs2, "BehaviourGraph", "COM_WALK"));

        // Written outside TT Lab in place of what it wrote while the project was closed, nothing compared the new bytes
        var replacement = Project.Overrides.ReplacementPath(walk)!;
        File.WriteAllText(replacement, File.ReadAllText(replacement).Replace("// b", "// c"));
        File.SetLastWriteTimeUtc(replacement, File.GetLastWriteTimeUtc(replacement).AddMinutes(1));
        await _project.ReopenAsync();
        var reopened = _project.AssetManager.GetAsset(walk.URI);
        Assert.True(OverrideMarks.IsUnread(reopened));
        _project.BuildProjectTree();

        await Until(() => !OverrideMarks.IsUnread(reopened) && Lists(ProjectRow, RetailPackages.GlobalPs2)
                          && Lists(Row(ProjectRow, RetailPackages.GlobalPs2), "BehaviourGraph")
                          && Lists(Row(ProjectRow, RetailPackages.GlobalPs2, "BehaviourGraph"), "COM_WALK"));
        Assert.Same(reopened, Row(ProjectRow, RetailPackages.GlobalPs2, "BehaviourGraph", "COM_WALK").Asset);
    }

    // A mod's asset the project overrides is listed under a group of the mod's package like the game's
    [AvaloniaFact]
    public async Task AModsAssetTheProjectOverridesIsListedUnderItsPackage()
    {
        var mod = new TestMod(_project, "a.b");
        var lobster = AddObject("Lobster", 0x11, mod.Package());
        mod.Install();
        await _project.ReopenAsync();
        _project.BuildProjectTree();
        Assert.False(Lists(ProjectRow, "a.b"));

        Change(_project.AssetManager.GetAsset<GameObject>(lobster.URI), 7);

        var row = Assert.IsType<ListedAssetViewModel>(Row(ProjectRow, "a.b", "GameObject", "Lobster"));
        Assert.True(row.IsOverridden);
        Assert.StartsWith("Mod Mod a.b 1.0.0 (read-only)", row.RowTip);
    }
}
