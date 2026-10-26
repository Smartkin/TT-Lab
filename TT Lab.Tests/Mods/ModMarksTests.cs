using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Tests.Commands;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.Views.Editors;

namespace TT_Lab.Tests.Mods;

// What the project shows of its mods: the tree's lock on a mod's packages says Mod and the rows' tooltips name the mod (and the mods
// changing a game's asset), the inspector says which mod sets a value and Revert puts the mod's value back, "Revert to <mod>"
[Collection(ProjectCollection.Name)]
public sealed class ModMarksTests : IDisposable
{
    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    private static OverrideDelta Values(params (string Path, object Value)[] values)
    {
        var delta = new OverrideDelta();
        foreach (var (path, value) in values)
        {
            delta.Set[path] = JToken.FromObject(value);
        }

        return delta;
    }

    private GameObject AddObject(string name, UInt32 id, Package package)
    {
        var gameObject = _project.Add(new GameObject(), name, id, package);
        gameObject.SetData(new GameObjectData(gameObject) { Name = name.ToUpperInvariant(), ExitPointCount = 2, JointIdCount = 1, IntProperties = [0, 255] });
        return gameObject;
    }

    // The game's crab, which the mod a.b gives 4 exit points, and the mod's own lobster; the project opened again with the mod, off the UI
    // thread (TestProject.ReopenAsync)
    private async Task<(GameObject Crab, GameObject Lobster)> InstallModAsync()
    {
        var crab = AddObject("Crab", 0x10, _project.Project.Ps2Package);
        var mod = new TestMod(_project, "a.b").Override(crab.URI, typeof(GameObject), Values(("AssetData.ExitPointCount", 4)));
        var lobster = AddObject("Lobster", 0x11, mod.Package());
        mod.Install();
        await _project.ReopenAsync();
        var assets = _project.Project.AssetManager;
        return (assets.GetAsset<GameObject>(crab.URI), assets.GetAsset<GameObject>(lobster.URI));
    }

    private static DocumentViewModel Open(IAsset asset)
    {
        asset.GetData<AbstractAssetData>();
        var document = new DocumentViewModel(asset);
        document.Initialize();
        return document;
    }

    private static DocumentNodeViewModel Show(DocumentViewModel document, string path)
    {
        var editor = EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find(path)!).Construct();
        editor.Activator.Activate();
        return editor;
    }

    private static void Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static MenuItem MenuItemOf(DocumentNodeViewModel editor, string header)
    {
        return PropertyMenu.Items(editor, null).OfType<MenuItem>().Single(item => MenuLines.Of(item).StartsWith(header));
    }

    [AvaloniaFact]
    public async Task TheTreeNamesTheModOfItsPackagesAndTheModsChangingAGamesAsset()
    {
        var (crab, lobster) = await InstallModAsync();
        _project.BuildProjectTree();
        var project = _project.Project;

        var lobsterRow = lobster.GetResourceTreeElement();
        Assert.True(lobsterRow.IsReadOnlyPackageAsset);
        Assert.Equal("Mod Mod a.b 1.0.0 (read-only): edits become overrides in Test", lobsterRow.RowTip);
        var package = project.AssetManager.GetAsset<Package>(new LabURI("res://a.b")).GetPackageFolder().GetResourceTreeElement();
        Assert.True(package.ShowsLock);
        Assert.Equal("Mod", package.LockText);
        Assert.StartsWith("Mod Mod a.b 1.0.0 (read-only)", package.RowTip);
        Assert.Equal("Read-only", project.Ps2Package.GetPackageFolder().GetResourceTreeElement().LockText);

        var crabRow = crab.GetResourceTreeElement();
        Assert.Equal("Retail (read-only): edits become overrides in Test\nChanged by Mod a.b", crabRow.RowTip);
        // The mod's override is no override of the project's
        Assert.False(crabRow.IsOverridden);
    }

    // A value a mod's layer sets says so; the project's own value over it says what the mod has, and Revert puts that back
    [AvaloniaFact]
    public async Task AValueAModSetsSaysSoAndRevertPutsTheModsBack()
    {
        var (crab, lobster) = await InstallModAsync();
        var document = Open(crab);
        var exits = Show(document, "Root.AssetData.ExitPointCount");
        var joints = Show(document, "Root.AssetData.JointIdCount");
        Settle();

        Assert.Equal((Byte)4, document.PropertyGraph.Find("Root.AssetData.ExitPointCount")!.GetValue());
        Assert.Contains("Set by Mod a.b", exits.Hint);
        Assert.False(exits.IsOverridden);
        Assert.DoesNotContain("Set by", joints.Hint ?? string.Empty);

        document.PropertyGraph.Find("Root.AssetData.ExitPointCount")!.SetValue((Byte)6);
        Settle();

        Assert.True(exits.IsOverridden);
        Assert.Contains("Overridden in Test; Mod a.b: 4", exits.Hint);
        var revert = MenuItemOf(exits, "Revert to Mod a.b");
        revert.Command!.Execute(revert.CommandParameter);
        Settle();

        Assert.Equal((Byte)4, document.PropertyGraph.Find("Root.AssetData.ExitPointCount")!.GetValue());
        Assert.Equal("Reverted Crab › ExitPointCount to Mod a.b", document.History.Current.Description);
        Assert.False(exits.IsOverridden);
        Assert.Contains("Set by Mod a.b", exits.Hint);

        // The asset's top goes back to the mod's values
        document.PropertyGraph.Find("Root.AssetData.JointIdCount")!.SetValue((Byte)3);
        var top = document.Root;
        top.Activator.Activate();
        Settle();
        Assert.Equal("Revert Crab to Mod a.b", top.RevertAssetHeader);
        document.Close();

        // A mod's own asset's values are its mod's: what the project changes of them goes back to them
        var lobsterDocument = Open(lobster);
        lobsterDocument.PropertyGraph.Find("Root.AssetData.ExitPointCount")!.SetValue((Byte)7);
        var lobsterExits = Show(lobsterDocument, "Root.AssetData.ExitPointCount");
        Settle();
        Assert.Contains("Overridden in Test; Mod a.b: 2", lobsterExits.Hint);
        Assert.Equal("Revert to Mod a.b", lobsterExits.RevertHeader);
        lobsterDocument.Close();
    }
}
