using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Newtonsoft.Json;
using Splat;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;

using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.Views;

namespace TT_Lab.Tests.Editor;

// The project tree lists what the project's folders hold, in the order of their names, and follows the file system
[Collection(ProjectCollection.Name)]
public sealed class ProjectTreeTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private ProjectManager Manager => Locator.Current.GetService<ProjectManager>()!;

    private ResourceTreeElementViewModel PackageElement(Package package)
    {
        var assets = Assert.Single(_project.Tree.FullProjectTree, element => element.Alias == "assets");
        return Assert.Single(assets.GetInternalChildren()!, element => element.Alias == package.Name);
    }

    private static IEnumerable<string> Names(ResourceTreeElementViewModel element) => element.GetInternalChildren()!.Select(child => child.Alias);

    private GameObject AddObject(string name)
    {
        var gameObject = _project.Add(new GameObject(), name);
        gameObject.SetData(new GameObjectData(gameObject));
        return gameObject;
    }

    [Fact]
    public void FoldersComeBeforeAssetsInTheOrderOfTheirNames()
    {
        AddObject("zebra");
        AddObject("Apple");
        AddObject("mango");
        Directory.CreateDirectory(Path.Combine(_project.Project.ProjectPath, "prefabs"));
        Directory.CreateDirectory(Path.Combine(_project.Project.ProjectPath, "profiles"));
        _project.BuildProjectTree("Global PS2_Test/GameObject/beta", "Global PS2_Test/GameObject/Alpha");

        var objects = Assert.Single(PackageElement(_project.Project.GlobalPackagePS2).GetInternalChildren()!, element => element.Alias == "GameObject");
        Assert.Equal(["Alpha", "beta", "Apple", "mango", "zebra"], Names(objects));
        // What builds write, the prefabs (the Prefabs panel's) and the build profiles aren't assets, the tree doesn't show them
        Directory.CreateDirectory(Path.Combine(_project.Project.ProjectPath, "build", "archives"));
        Manager.SyncProjectTree();
        Assert.DoesNotContain(_project.Tree.FullProjectTree, element => element.Alias is "prefabs" or "profiles" or "build");
        Assert.Contains(_project.Tree.FullProjectTree, element => element.Alias == "assets");
    }

    // A project kept in a repository has .git and the repository's other folders next to its own: the tree only shows the project's
    // assets and the disc's files, and an asset's file elsewhere isn't one of the project's
    [Fact]
    public void OnlyTheAssetsAndTheDiscAreShown()
    {
        var root = _project.Project.ProjectPath;
        Directory.CreateDirectory(Path.Combine(root, ".git", "objects", "ab"));
        File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/master");
        var stray = new GameObject { Package = _project.Project.GlobalPackagePS2.URI, InvariantName = "stray", Alias = "stray", Variation = string.Empty, ID = 5 };
        stray.RegenerateUri();
        Directory.CreateDirectory(Path.Combine(root, "source"));
        File.WriteAllText(Path.Combine(root, "source", "stray.json"), JsonConvert.SerializeObject(stray, Formatting.Indented));
        File.WriteAllText(Path.Combine(root, "stray.json"), JsonConvert.SerializeObject(stray, Formatting.Indented));
        _project.BuildProjectTree();

        Assert.Equal(["assets", "disc"], _project.Tree.FullProjectTree.Select(element => element.Alias));

        // Folders made next to them later stay out of it too
        Directory.CreateDirectory(Path.Combine(root, "notes"));
        Directory.CreateDirectory(Path.Combine(root, ".git", "refs"));
        Manager.SyncProjectTree();

        Assert.Equal(["assets", "disc"], _project.Tree.FullProjectTree.Select(element => element.Alias));
        Assert.False(_project.AssetManager.DoesAssetExist(stray.URI));
    }

    // The top folders come and go with their directories, in the order of their names, and the tree shows it
    [Fact]
    public void TheTopFoldersFollowTheFileSystem()
    {
        _project.BuildProjectTree();
        var disc = Path.Combine(_project.Project.ProjectPath, "disc");

        Directory.Delete(disc, true);
        Manager.SyncProjectTree();

        Assert.Equal(["assets"], _project.Tree.FullProjectTree.Select(element => element.Alias));
        Assert.Equal(["assets"], _project.Tree.ProjectTree.Select(element => element.Alias));
        Directory.CreateDirectory(disc);
        Manager.SyncProjectTree();
        Assert.Equal(["assets", "disc"], _project.Tree.FullProjectTree.Select(element => element.Alias));
        Assert.Equal(["assets", "disc"], _project.Tree.ProjectTree.Select(element => element.Alias));
    }

    // The tree's rows hold the project's assets, a closed project's go with it
    [Fact]
    public void ClosingTheProjectEmptiesTheTree()
    {
        AddObject("kept");
        _project.BuildProjectTree();
        Assert.NotEmpty(_project.Tree.FullProjectTree);

        Manager.CloseProject();

        Assert.Empty(_project.Tree.FullProjectTree);
        Assert.Empty(_project.Tree.ProjectTree);
    }

    // The folders are the core's and the rows TT Lab's: a program without the tree has the same folders
    [Fact]
    public void TheFoldersDontNeedTheTree()
    {
        var kept = AddObject("kept");
        _project.Tree.Dispose();

        _project.BuildProjectTree();

        Assert.Empty(_project.Tree.FullProjectTree);
        Assert.Contains(kept.URI, _project.GetFolder(_project.Project.GlobalPackagePS2, "GameObject").Children);
    }

    [Fact]
    public void NewRowsGoInTheOrderOfTheirNames()
    {
        AddObject("mango");
        _project.BuildProjectTree("Global PS2_Test/GameObject/beta");
        var objects = Assert.Single(PackageElement(_project.Project.GlobalPackagePS2).GetInternalChildren()!, element => element.Alias == "GameObject");

        var apple = AddObject("Apple");
        objects.AddNewChild(apple.GetResourceTreeElement(objects));
        var zebra = AddObject("zebra");
        objects.AddNewChild(zebra.GetResourceTreeElement(objects));
        var folder = _project.Add(new Folder("Alpha") { Parent = objects.Asset.URI }, "Alpha");
        objects.AddNewChild(folder.GetResourceTreeElement(objects));

        Assert.Equal(["Alpha", "beta", "Apple", "mango", "zebra"], Names(objects));
        Assert.Equal(["Alpha", "beta", "Apple", "mango", "zebra"], objects.Children!.Select(child => child.Alias));
    }

    [Fact]
    public void TheTreeFollowsTheFileSystem()
    {
        AddObject("kept");
        var gone = AddObject("gone");
        _project.BuildProjectTree();
        var package = PackageElement(_project.Project.GlobalPackagePS2);
        var objects = Assert.Single(package.GetInternalChildren()!, element => element.Alias == "GameObject");
        Assert.Equal(["gone", "kept"], Names(objects));

        // An asset file written by something else, a file deleted and a new folder with a file in it
        var added = new GameObject { Package = _project.Project.GlobalPackagePS2.URI, InvariantName = "added", Alias = "added", Variation = string.Empty, ID = 5 };
        added.RegenerateUri();
        var objectsPath = Path.Combine(_project.AssetsPath, _project.Project.GlobalPackagePS2.Name, "GameObject");
        File.WriteAllText(Path.Combine(objectsPath, "added.json"), JsonConvert.SerializeObject(added, Formatting.Indented));
        File.Delete(Path.Combine(objectsPath, "gone.json"));
        var chunkPath = Path.Combine(_project.AssetsPath, _project.Project.GlobalPackagePS2.Name, "Levels", "Cave");
        Directory.CreateDirectory(chunkPath);
        var chunk = new LevelChunk { Package = _project.Project.GlobalPackagePS2.URI, InvariantName = "Cave", Alias = "Cave", Variation = string.Empty, AdditionalPath = "Levels/Cave" };
        chunk.RegenerateUri();
        File.WriteAllText(Path.Combine(chunkPath, "Cave.json"), JsonConvert.SerializeObject(chunk, Formatting.Indented));

        Manager.SyncProjectTree();

        Assert.Equal(["added", "kept"], Names(objects));
        Assert.True(_project.AssetManager.DoesAssetExist(added.URI));
        Assert.False(_project.AssetManager.DoesAssetExist(gone.URI));
        Assert.Contains(added.URI, ((Folder)objects.Asset).Children);
        var levels = Assert.Single(package.GetInternalChildren()!, element => element.Alias == "Levels");
        var cave = Assert.Single(levels.GetInternalChildren()!);
        Assert.Equal("Cave", cave.Alias);
        Assert.True(((Folder)cave.Asset).Mark.HasFlag(FolderMark.IsChunk));
        Assert.True(_project.AssetManager.DoesAssetExist(chunk.URI));

        // Syncing again with nothing changed changes nothing, and a deleted folder goes with everything in it
        Manager.SyncProjectTree();
        Assert.Equal(["added", "kept"], Names(objects));
        Directory.Delete(Path.Combine(_project.AssetsPath, _project.Project.GlobalPackagePS2.Name, "Levels"), true);
        Manager.SyncProjectTree();
        Assert.DoesNotContain(package.GetInternalChildren()!, element => element.Alias == "Levels");
        Assert.False(_project.AssetManager.DoesAssetExist(chunk.URI));
    }

    // Assets made in TT Lab have no file until what they were made for gets saved, the tree keeps them meanwhile. An asset listed in
    // another folder than the one its file is in moves there instead of leaving the project, the tree took placed instances out of it
    [Fact]
    public void UnsavedAssetsStayAndMisplacedOnesMoveToTheirFilesFolder()
    {
        var kept = AddObject("kept");
        _project.BuildProjectTree();
        var package = PackageElement(_project.Project.GlobalPackagePS2);
        var packageFolder = (Folder)package.Asset;
        var objects = (Folder)Assert.Single(package.GetInternalChildren()!, element => element.Alias == "GameObject").Asset;
        var unsaved = new GameObject { Package = _project.Project.GlobalPackagePS2.URI, InvariantName = "unsaved", Alias = "unsaved", Variation = string.Empty, ID = 6, IsUnsaved = true };
        _project.AssetManager.AddAsset(unsaved);
        objects.AddChild(unsaved);
        objects.Children.Remove(kept.URI);
        packageFolder.AddChild(kept);

        Manager.SyncProjectTree();

        Assert.Same(unsaved, _project.AssetManager.GetAsset(unsaved.URI));
        Assert.Contains(unsaved.URI, objects.Children);
        Assert.Same(kept, _project.AssetManager.GetAsset(kept.URI));
        Assert.Contains(kept.URI, objects.Children);
        Assert.DoesNotContain(kept.URI, packageFolder.Children);

        // Saved, it's an asset like the others
        unsaved.Serialize();
        Assert.False(unsaved.IsUnsaved);
        Manager.SyncProjectTree();
        Assert.Single(objects.Children, uri => uri == unsaved.URI);
    }
    // A row moved to the folder its asset's file is in (the tree follows the file system) was taken out of the folder it was made in
    // when the asset got deleted, and stayed in the tree
    [AvaloniaFact]
    public async Task ADeletedAssetLeavesTheFolderShowingIt()
    {
        AddObject("kept");
        _project.BuildProjectTree(Path.Combine(_project.Project.GlobalPackagePS2.Name, "My Folder"));
        var package = PackageElement(_project.Project.GlobalPackagePS2);
        var objects = Assert.Single(package.GetInternalChildren()!, element => element.Alias == "GameObject");
        var myFolder = Assert.Single(package.GetInternalChildren()!, element => element.Alias == "My Folder");
        // Listed in one folder with its file in another, the way new assets used to be
        var late = AddObject("late");
        late.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);
        ((Folder)myFolder.Asset).AddChild(late);
        var row = late.GetResourceTreeElement(myFolder);
        myFolder.AddNewChild(row);
        Manager.SyncProjectTree();
        Assert.Contains(row, objects.GetInternalChildren()!);
        Assert.DoesNotContain(row, myFolder.GetInternalChildren()!);

        Assert.True(await row.DeleteAsync());

        Assert.DoesNotContain(row, objects.GetInternalChildren()!);
        Assert.DoesNotContain(row, objects.Children!);
        Assert.Equal(["kept"], Names(objects));
    }

    // The tree's rows change in place: making a folder's rows again gave every folder under it lists its rows in the tree didn't show
    [AvaloniaFact]
    public async Task TheTreeShowsWhatsDeletedAndMadeGoneAndThere()
    {
        AddObject("kept");
        var doomed = AddObject("doomed");
        _project.BuildProjectTree();
        var window = new Window { Content = new ProjectTreeView { ViewModel = new ProjectTreeViewModel(_project.Tree, new TestProject.NullEventAggregator(), new ScenesEditorsViewModel(), new ResourcesEditorsViewModel()) }, Width = 400, Height = 900 };
        window.Show();
        Expand(window, "assets", _project.Project.GlobalPackagePS2.Name, "GameObject");
        Assert.Contains("doomed", ShownNames(window));

        Assert.True(await doomed.GetResourceTreeElement().DeleteAsync());
        var made = AssetFactory.CreateAsset(typeof(GameObject), _project.GetFolder(_project.Project.GlobalPackagePS2, "GameObject"), "made", string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<GameObject>(), AssetDataFactory.CreateGameObjectData)!;
        Render(window);

        Assert.DoesNotContain("doomed", ShownNames(window));
        Assert.Contains("made", ShownNames(window));
        Assert.True(File.Exists(Path.Combine(made.FullPath, $"{made.Name}.json")));
        window.Close();
    }

    private static void Render(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    private static List<string> ShownNames(Window window) =>
        window.GetVisualDescendants().OfType<TreeViewItem>().Where(item => item.IsVisible)
            .Select(item => item.DataContext).OfType<ResourceTreeElementViewModel>().Select(element => element.Alias).ToList();

    // Each row of the path expanded once its parent's items are made
    private static void Expand(Window window, params string[] path)
    {
        foreach (var name in path)
        {
            Render(window);
            var item = window.GetVisualDescendants().OfType<TreeViewItem>().First(candidate => candidate.DataContext is ResourceTreeElementViewModel { Alias: var alias } && alias == name);
            item.IsExpanded = true;
        }

        Render(window);
    }
}
