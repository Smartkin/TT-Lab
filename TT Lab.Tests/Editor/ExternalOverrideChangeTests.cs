using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Newtonsoft.Json.Linq;
using Splat;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Composite;
using TT_Lab.Views;

namespace TT_Lab.Tests.Editor;

// Another program writing the project's override of one of the game's assets (a merge of a repository, a text editor) changes the asset:
// its metadata is read again with the override and the editors showing it are made again, through the project's watcher like in TT Lab
[Collection(ProjectCollection.Name)]
public sealed class ExternalOverrideChangeTests : IDisposable
{
    private const string ExitPoints = "Root.AssetData.ExitPointCount";

    private readonly TestProject _project = new(legacy: false) { FollowsFiles = true };

    public void Dispose() => _project.Dispose();

    private static async Task WaitUntil(Func<bool> condition, int milliseconds = 5000)
    {
        for (var waited = 0; waited < milliseconds && !condition(); waited += 20)
        {
            await Task.Delay(20);
        }
    }

    [AvaloniaFact]
    public async Task AnOverrideAnotherProgramWroteShowsInItsEditor()
    {
        var crab = _project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2 });
        _project.WriteRetail();
        _project.BuildProjectTree();
        Locator.Current.GetService<ProjectManager>()!.WorkableProject = true;
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 4;
        crab.Save();
        var path = OverrideStore.PathOf(_project.Project.Overrides.Layers.Single(layer => layer.IsWritable), crab.URI);
        var resources = new ResourcesEditorsViewModel();
        _ = new EditorsViewModel(new ScenesEditorsViewModel(), resources, Locator.Current.GetService<ProjectManager>()!);
        var window = new Window { Content = new EditorsViewerView { DataContext = resources }, Width = 1200, Height = 800 };
        window.Show();
        resources.OpenEditor(crab);
        var tab = resources.Tabs.Single(tab => tab.EditableResource == crab.URI);
        await WaitUntil(() => tab.IsLoaded);
        var document = tab.Document;
        Assert.Equal((byte)4, document!.PropertyGraph.Find(ExitPoints)!.GetValue());

        var json = JObject.Parse(await File.ReadAllTextAsync(path));
        var set = (JObject)json["Set"]!;
        set.Properties().Single(value => value.Name.EndsWith("ExitPointCount", StringComparison.Ordinal)).Value = 6;
        set["Alias"] = "Hermit";
        await File.WriteAllTextAsync(path, json.ToString());
        await WaitUntil(() => tab.IsLoaded && tab.Document != document);

        Assert.NotSame(document, tab.Document);
        Assert.Equal((byte)6, tab.Document!.PropertyGraph.Find(ExitPoints)!.GetValue());
        Assert.Equal("Hermit", crab.Alias);
        Assert.False(tab.Document.IsDirty);
        window.Close();
    }

    // Saving the game's value back deletes the override, which the watcher hands back: TT Lab's own deletion leaves the editor as it is (it
    // was made again as if another program had changed the asset, a scene built again)
    [AvaloniaFact]
    public async Task AnOverrideTTLabDeletedLeavesTheEditorAsItIs()
    {
        var crab = _project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2 });
        _project.WriteRetail();
        var manager = Locator.Current.GetService<ProjectManager>()!;
        manager.WorkableProject = true;
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 4;
        crab.Save();
        var path = OverrideStore.PathOf(_project.Project.Overrides.Layers.Single(layer => layer.IsWritable), crab.URI);
        var resources = new ResourcesEditorsViewModel();
        var editors = new EditorsViewModel(new ScenesEditorsViewModel(), resources, manager);
        var window = new Window { Content = new EditorsViewerView { DataContext = resources }, Width = 1200, Height = 800 };
        window.Show();
        resources.OpenEditor(crab);
        var tab = resources.Tabs.Single(tab => tab.EditableResource == crab.URI);
        await WaitUntil(() => tab.IsLoaded);
        var document = tab.Document!;

        document.PropertyGraph.Find(ExitPoints)!.SetValue((byte)2);
        document.Save();
        Assert.False(File.Exists(path));
        await editors.ReloadChangedFiles([path]);

        Assert.Same(document, tab.Document);
        Assert.True(tab.IsLoaded);
        window.Close();
    }
}
