using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Controls;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Services.Hosting;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Composite;
using TT_Lab.Views;
using Path = System.IO.Path;

namespace TT_Lab.Tests;

// The core reaches TT Lab through what CoreWiring connects once per process, the app, the tests' application and their projects
// connecting it: the UI thread, the open editors (EditorsViewModel, found through the service locator) and the dialogues moving and
// duplicating ask with
[Collection(ProjectCollection.Name)]
public sealed class CoreWiringTests : IDisposable
{
    private const string LevelSelectText = "\"nsanity isle and jungle bungle\"\t\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n";

    private readonly TestProject _project = new();

    public void Dispose()
    {
        Locator.CurrentMutable.UnregisterAll<EditorsViewModel>();
        _project.Dispose();
    }

    [Fact]
    public void TheCoreReachesTheUiThreadTheEditorsAndTheDialogues()
    {
        Assert.Same(AvaloniaMainThread.Instance, MainThread.Current);
        Assert.IsType<EditorsHost>(EditorHost.Current);
        Assert.Equal(new Func<string, string, IReadOnlyList<string>, Task<int?>>(ChoiceDialogue.Ask), AssetRelocation.Ask);
        Assert.Equal(new Func<AssetRelocation.NameRequest, Task<AssetRelocation.NameAnswer?>>(NameDialogue.Ask), AssetRelocation.AskName);
        Assert.Equal(new Func<IAsset, Task<Folder?>>(FolderPickerDialogue.Ask), AssetRelocation.AskFolder);
    }

    // Connecting again (another test's project, the tests' application starting) keeps what was set since: a test answering the
    // dialogues itself got them back in its middle
    [Fact]
    public void ConnectingAgainKeepsWhatWasSetSince()
    {
        var host = EditorHost.Current;
        var ask = AssetRelocation.Ask;
        Func<string, string, IReadOnlyList<string>, Task<int?>> answer = (_, _, _) => Task.FromResult<int?>(0);
        try
        {
            EditorHost.Current = null;
            AssetRelocation.Ask = answer;

            CoreWiring.Connect();

            Assert.Null(EditorHost.Current);
            Assert.Same(answer, AssetRelocation.Ask);
            Assert.Same(AvaloniaMainThread.Instance, MainThread.Current);
        }
        finally
        {
            EditorHost.Current = host;
            AssetRelocation.Ask = ask;
        }
    }

    // Deleting an asset closes the editors showing it first, and an editor of it closed before can't be opened again
    [AvaloniaFact]
    public async Task DeletingAnAssetClosesItsEditorFirst()
    {
        var package = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(package.Name, "Code"));
        var folder = _project.GetFolder(package, "Code");
        var crash = CreateGameObject(folder, "Crash");
        var kong = CreateGameObject(folder, "Kong");
        var (editors, window) = ShowEditors();
        await Open(editors, crash);
        var kongsTab = await Open(editors, kong);
        kongsTab.RequestClose();
        await WaitUntil(() => editors.RecentlyClosed.Any(closed => closed.Uri == kong.URI));

        Assert.True(await AssetDeletion.DeleteAsync(crash));
        Assert.True(await AssetDeletion.DeleteAsync(kong));

        Assert.Empty(editors.ResourcesEditorsViewModel.Tabs);
        Assert.DoesNotContain(editors.RecentlyClosed, closed => closed.Uri == kong.URI);
        window.Close();
    }

    // The level select open in its editor takes a new chunk as an edit of the editor's own, undone with it, and its file stays as it was
    [AvaloniaFact]
    public async Task AnOpenLevelSelectTakesANewChunkAsAnEditOfItsEditor()
    {
        var file = _project.Add(new TextFile(_project.Project.GlobalPackagePS2.URI, true, "startup_levelselect.txt", LevelSelect.FileName, LevelSelectText)
            { GlobalPath = "Startup" }, LevelSelect.FileName);
        file.Serialize(SerializationFlags.SaveData);
        var (editors, window) = ShowEditors();
        var document = (await Open(editors, file)).Document!;
        var chunk = _project.Add(new LevelChunk { AdditionalPath = Path.Combine("levels", "mymod", "start") }, "start", package: _project.Project.Ps2Package);

        LevelSelect.AddChunk(chunk);

        var text = document.PropertyGraph.Find("Root.AssetData.Text")!;
        Assert.Equal(LevelSelect.WithLevel(LevelSelectText, "start", "levels\\mymod\\start"), text.GetValue());
        Assert.True(document.IsDirty);
        Assert.Equal(LevelSelectText, File.ReadAllText(file.FullDataPath, System.Text.Encoding.Latin1));
        document.Undo();
        Assert.Equal(LevelSelectText, text.GetValue());
        window.Close();
    }

    // A package open in its editor gets a dependency as an edit of the editor's own, saved right away
    [AvaloniaFact]
    public async Task AnOpenPackageTakesADependencyAsAnEditOfItsEditor()
    {
        var package = _project.Project.Ps2Package;
        var dependency = _project.Project.XboxPackage;
        var (editors, window) = ShowEditors();
        var document = (await Open(editors, package)).Document!;

        PackageDependencies.Add(package, dependency);

        Assert.Single(package.Dependencies, uri => uri == dependency.URI);
        Assert.True(document.History.CanUndo);
        Assert.False(document.IsDirty);
        window.Close();
    }

    private static GameObject CreateGameObject(Folder folder, string name)
    {
        return (GameObject)AssetFactory.CreateAsset(typeof(GameObject), folder, name, string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<GameObject>(),
            AssetDataFactory.CreateGameObjectData)!;
    }

    // The editors as TT Lab has them, its resources' panel shown
    private static (EditorsViewModel Editors, Window Window) ShowEditors()
    {
        var editors = new EditorsViewModel(new ScenesEditorsViewModel(), new ResourcesEditorsViewModel(), Locator.Current.GetService<ProjectManager>()!);
        Locator.CurrentMutable.RegisterConstant(editors);
        var window = new Window { Content = new EditorsViewerView { DataContext = editors.ResourcesEditorsViewModel }, Width = 1200, Height = 800 };
        window.Show();
        return (editors, window);
    }

    private static async Task<TabbedEditorViewModel> Open(EditorsViewModel editors, IAsset asset)
    {
        editors.OpenEditor(asset);
        var tab = editors.ResourcesEditorsViewModel.Tabs.Single(tab => tab.EditableResource == asset.URI);
        await WaitUntil(() => tab.IsLoaded);
        Assert.True(tab.IsLoaded);
        return tab;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var waited = 0; waited < 5000 && !condition(); waited += 20)
        {
            await Task.Delay(20);
        }
    }
}
