using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Splat;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Project.Links;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.ViewModels.Usages;
using TT_Lab.Views.Editors;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// Find usages lists what links to an asset in the Usages panel, from the project tree's rows, an asset's header and a link's menu: the holders
// with where each keeps its links, captioned like the inspector. Opening a link opens its holder's editor at the link's node
[Collection(ProjectCollection.Name)]
public sealed class FindUsagesTests : IDisposable
{
    private static readonly LinkIndexOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(20),
        MostDelay = TimeSpan.FromMilliseconds(200),
        PersistDelay = TimeSpan.FromMilliseconds(200),
    };

    private readonly TestProject _project = new();
    private readonly UsagesViewModel _panel = new();
    private LinkIndex? _index;

    public FindUsagesTests()
    {
        Locator.CurrentMutable.RegisterConstant(_panel);
    }

    public void Dispose()
    {
        _index?.Stop();
        Locator.CurrentMutable.UnregisterAll<UsagesViewModel>();
        _project.Dispose();
    }

    private Package Global => _project.Project.GlobalPackagePS2;

    private GameObject AddObject(string name, params LabURI[] slots)
    {
        var folder = _project.GetFolder(Global, "GameObject");
        var gameObject = (GameObject)AssetFactory.CreateAsset(typeof(GameObject), folder, name, string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<GameObject>(), created =>
        {
            var data = new GameObjectData(created) { Name = name };
            data.ObjectSlots.AddRange(slots);
            created.SetData(data);
            return AssetCreationStatus.Success;
        })!;
        gameObject.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
        return gameObject;
    }

    private async Task StartIndex()
    {
        _index = LinkIndex.Start(_project.Manager, _project.Project, Fast);
        await _index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private async Task ShowsTheCratesLink(GameObject wumpa, GameObject crate, Action find)
    {
        _panel.Holders.Clear();
        find();
        await WaitUntil(() => _panel.Holders.Count == 1 && !_panel.IsSearching);
        Assert.Equal(wumpa.URI, _panel.Target);
        Assert.Equal("Usages of Wumpa", _panel.Heading);
        var holder = Assert.Single(_panel.Holders);
        Assert.Equal((crate.URI.ToString(), "Crate", "Game Object, Global PS2"), (holder.Key, holder.Caption, holder.Detail));
        var location = Assert.Single(holder.Locations);
        Assert.Equal(("Object Slots › 0", LinkExtractors.Data), (location.Caption, location.Usage.Location.Kind));
    }

    // The tree's row, the asset header's More menu and a link's menu show what links to the asset in the panel, nothing links to an asset
    // nothing links to
    [AvaloniaFact]
    public async Task TheEntryPointsShowWhatLinksToTheAsset()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"));
        var wumpa = AddObject("Wumpa");
        var crate = AddObject("Crate", wumpa.URI);
        await StartIndex();

        var row = wumpa.GetResourceTreeElement();
        await row.CreateContextMenuAction();
        await ShowsTheCratesLink(wumpa, crate, () => row.MenuOptions.Single(option => Equals(option.Header, "Find usages")).Command!.Execute(null));

        var document = new DocumentViewModel(wumpa);
        document.Initialize();
        var window = new Window { Content = new DocumentView { ViewModel = document }, Width = 900, Height = 600 };
        window.Show();
        try
        {
            for (var i = 0; i < 10; i++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            var more = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(ToolTip.GetTip(button), DocumentModelView.MoreHint));
            Click(window, more);
            var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
            await WaitUntil(() => flyout.IsOpen);
            var find = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Find usages"));
            await ShowsTheCratesLink(wumpa, crate, () => find.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        }
        finally
        {
            window.Close();
            document.Close();
        }

        ((IAsset)crate).GetData<GameObjectData>();
        var crateDocument = new DocumentViewModel(crate);
        crateDocument.Initialize();
        try
        {
            var slot = EditorDescRegistry.GetDesc(crateDocument, crateDocument.PropertyGraph.Find("Root.AssetData.ObjectSlots[0]")!).Construct();
            slot.Activator.Activate();
            var items = PropertyMenu.Items(slot, null).OfType<MenuItem>().ToList();
            var findLinked = items.Single(item => Equals(item.Header, "Find usages of Wumpa"));
            await ShowsTheCratesLink(wumpa, crate, () => findLinked.Command!.Execute(null));
            // What isn't a link isn't offered it, the list of links either
            var slots = EditorDescRegistry.GetDesc(crateDocument, crateDocument.PropertyGraph.Find("Root.AssetData.ObjectSlots")!).Construct();
            slots.Activator.Activate();
            Assert.DoesNotContain(PropertyMenu.Items(slots, null).OfType<MenuItem>(), item => item.Header is string header && header.StartsWith("Find usages"));
        }
        finally
        {
            crateDocument.Close();
        }

        await _panel.FindAsync(crate.URI);
        Assert.Empty(_panel.Holders);
        Assert.Equal("Nothing links to Crate", _panel.Status);
    }

    // Opening a link opens its holder's editor with the link's node revealed and highlighted
    [AvaloniaFact]
    public async Task OpeningALinkOpensItsHolderAtItsNode()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"));
        var wumpa = AddObject("Wumpa");
        var crate = AddObject("Crate", LabURI.Empty, wumpa.URI);
        await StartIndex();
        using var editors = new TestEditors();

        await _panel.FindAsync(wumpa.URI);
        var location = Assert.Single(Assert.Single(_panel.Holders).Locations);
        Assert.Equal("Object Slots › 1", location.Caption);
        await _panel.OpenAsync(location);

        var tab = Assert.Single(editors.Tabs);
        Assert.Equal(crate.URI, tab.EditableResource);
        DocumentNodeViewModel? highlighted = null;
        await WaitUntil(() => (highlighted = Highlighted(tab.Document!.Root)) != null);
        Assert.Equal("Root.AssetData.ObjectSlots[1]", highlighted!.Property.Path);
    }

    private static DocumentNodeViewModel? Highlighted(DocumentNodeViewModel node)
    {
        if (node.IsHighlighted)
        {
            return node;
        }

        return node is DocumentCompositeViewModel composite ? composite.Nodes.Select(Highlighted).FirstOrDefault(found => found != null) : null;
    }

    // Clicks are hit tested by what the compositor got last (PrefabDragAndSearchTests.Render)
    private static void Click(Window window, Control control)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.True(condition());
    }
}
