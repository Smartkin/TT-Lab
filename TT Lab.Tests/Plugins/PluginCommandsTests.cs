using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Dock.Model.Controls;
using Dock.Model.Core;
using GlmSharp;
using Microsoft.Extensions.DependencyInjection;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Commands;
using TT_Lab.Plugins;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Panels;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.Views.Editors;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Plugins;

// What the test plugin's editor part registers shows where TT Lab's own entries do and is its own: its shell command under Tools with its
// gesture and enabled state, its asset command on a folder's, a chunk's and an instance's rows, its kind of note and its command in a scene's
// menu (placing a note one step to undo), its property command on text values, its panel from the Window menu into a layout, which loads
// without it once it's gone
[Collection(PluginCollection.Name)]
public sealed class PluginCommandsTests(LoadedEditorPlugin plugin) : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private Package Global => _project.Project.GlobalPackagePS2;

    private object? Static(string property) => plugin.EditorType("TestEditor").GetProperty(property)!.GetValue(null);

    private void SetStatic(string property, object? value) => plugin.EditorType("TestEditor").GetProperty(property)!.SetValue(null, value);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    [AvaloniaFact]
    public void ThePluginsShellCommandShowsUnderToolsWithItsGestureAndEnabledState()
    {
        using var shell = new TestShell(_project.Manager, _project.Tree);
        var tools = shell.Window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>().Single(top => ShellMenuPlacement.GetMenu(top) == ShellMenus.Tools);
        var hello = tools.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Hello from the test plugin"));
        var gesture = new KeyGesture(Key.H, KeyModifiers.Control | KeyModifiers.Alt);
        var before = (int)Static("Hellos")!;
        try
        {
            Assert.Equal(gesture, hello.InputGesture);
            SetStatic("HelloAllowed", false);
            tools.IsSubMenuOpen = true;
            Assert.False(hello.IsEnabled);
            Assert.Equal("Not now", ToolTip.GetTip(hello));
            tools.IsSubMenuOpen = false;

            SetStatic("HelloAllowed", true);
            shell.Window.KeyPress(Key.H, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.H, "h");
            Assert.Equal(before + 1, (int)Static("Hellos")!);
            Assert.Same(plugin.Core.Info, ExtensionLedger.OwnerOfKey(nameof(ShellMenus), "tests.core/hello"));
        }
        finally
        {
            SetStatic("HelloAllowed", true);
        }
    }

    [AvaloniaFact]
    public async Task ThePluginsAssetCommandShowsOnTheRowsItAppliesTo()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "levels"));
        var levels = _project.GetFolder(Global, "levels");
        var chunk = CreateChunk(levels, "beach");
        var described = (List<(IAsset Asset, AssetCommandPlaces Place)>)Static("Described")!;
        described.Clear();
        Assert.Same(plugin.Core.Info, ExtensionLedger.OwnerOfKey(nameof(AssetCommands), "tests.core/describe"));

        // A folder's row and a chunk's, after TT Lab's own items
        foreach (var row in new[] { levels.GetResourceTreeElement(), chunk.GetChunkFolder().GetResourceTreeElement() })
        {
            await row.CreateContextMenuAction();
            var describe = row.MenuOptions.Single(item => Equals(item.Header, "Describe (test plugin)"));
            describe.Command!.Execute(null);
            await WaitUntil(() => described.Count > 0 && described[^1].Asset == row.Asset);
        }

        // Not where it doesn't apply: a package
        var package = Global.GetResourceTreeElement();
        await package.CreateContextMenuAction();
        Assert.DoesNotContain(package.MenuOptions, item => Equals(item.Header, "Describe (test plugin)"));

        // An instance's row in Chunk Resources
        var (document, tree, window) = OpenResources(chunk);
        try
        {
            var instance = tree.Folders.Single(kind => kind.Caption == "Object Instance").Children.Single().Children.Single();
            var entry = tree.GetMenu(instance).Single(each => each.Header == "Describe (test plugin)");
            entry.Action!();
            await WaitUntil(() => described.Count == 3);
            Assert.Equal(AssetCommandPlaces.ChunkResources, described[2].Place);
            Assert.IsType<ObjectInstance>(described[2].Asset);
        }
        finally
        {
            window.Close();
            document.Close();
        }
    }

    // The plugin's kind of note is made by the scene's menu at its viewport order, one step to undo, next to its own command
    [AvaloniaFact]
    public async Task TheScenesMenuHasThePluginsCreationEntryAndCommand()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "levels"));
        var chunk = CreateChunk(_project.GetFolder(Global, "levels"), "beach");
        var document = new DocumentViewModel(chunk);
        document.Initialize();
        var viewport = new ViewportViewModel();
        viewport.Init(document);
        var marked = (List<vec3>)Static("Marked")!;
        marked.Clear();
        try
        {
            var entries = viewport.CreateMenuEntries(chunk, true);
            var headers = entries.Select(entry => entry.Header).ToList();
            Assert.Equal(headers.IndexOf("Path") + 1, headers.IndexOf("Test note"));
            Assert.Contains("Mark the cursor (test plugin)", headers);

            entries.Single(entry => entry.Header == "Test note").Action!();
            var noteType = plugin.CoreType("TestNote");
            var note = chunk.ChunkResources.Select(_project.AssetManager.GetAsset).Single(asset => asset.GetType() == noteType);
            Assert.Equal("A new note", note.GetData<AbstractAssetData>().GetType().GetProperty("Text")!.GetValue(note.GetData<AbstractAssetData>()));
            document.Undo();
            Assert.DoesNotContain(note.URI, chunk.ChunkResources);
            Assert.False(document.History.CanUndo);

            entries.Single(entry => entry.Header == "Mark the cursor (test plugin)").Action!();
            await WaitUntil(() => marked.Count == 1);
        }
        finally
        {
            viewport.Close();
            document.Close();
        }
    }

    [AvaloniaFact]
    public async Task ThePluginsPropertyCommandShowsOnTheValuesItsFor()
    {
        var note = _project.Add((SerializableAsset)Activator.CreateInstance(plugin.CoreType("TestNote"))!, "Note");
        var data = (AbstractAssetData)Activator.CreateInstance(plugin.CoreType("TestNoteData"), (IAsset)note)!;
        data.GetType().GetProperty("Text")!.SetValue(data, "quiet");
        note.SetData(data);
        var document = new DocumentViewModel(note);
        document.Initialize();
        try
        {
            var text = Activated(document, "Root.AssetData.Text");
            var shout = Assert.IsType<MenuItem>(PropertyMenu.Items(text, null).Single(item => item is MenuItem { Header: "Shout" }));
            Assert.DoesNotContain(PropertyMenu.Items(Activated(document, "Root.AssetData.Color"), null), item => item is MenuItem { Header: "Shout" });

            shout.Command!.Execute(null);
            await WaitUntil(() => Equals(document.PropertyGraph.Find("Root.AssetData.Text")!.GetValue(), "QUIET"));
            document.Undo();
            Assert.Equal("quiet", document.PropertyGraph.Find("Root.AssetData.Text")!.GetValue());
            Assert.Same(plugin.Core.Info, ExtensionLedger.OwnerOfKey(nameof(PropertyCommands), "tests.core/shout"));
        }
        finally
        {
            document.Close();
        }
    }

    // Opened from the Window menu into its dock, saved in a layout and read back with it; a layout of a plugin's panel nobody has any more
    // loads without it
    [AvaloniaFact]
    public void ThePluginsPanelOpensFromTheWindowMenuAndALayoutWithoutItsPluginLoadsWithoutIt()
    {
        var panelType = plugin.EditorType("TestPanelViewModel");
        using var services = plugin.Services.BuildServiceProvider();
        var panel = services.GetRequiredService(panelType);
        Locator.CurrentMutable.RegisterConstant(panel, panelType);
        using var shell = new TestShell(_project.Manager, _project.Tree, otherPanels: [panel]);
        try
        {
            var window = shell.Window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>().Single(top => ShellMenuPlacement.GetMenu(top) == ShellMenus.Window);
            window.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Test Panel")).Command!.Execute(null);

            var dockable = (IDockable)panel;
            Assert.True(shell.Factory.IsInLayout(dockable));
            Assert.Equal("LogPane", ((IDock)dockable.Owner!).Id);
            var saved = shell.Factory.SerializeLayout();
            Assert.Contains(panelType.FullName!, saved);
            Assert.Contains(PanelsOf(shell.Factory.DeserializeLayout(saved)), each => ReferenceEquals(each, panel));

            var gone = shell.Factory.DeserializeLayout(saved.Replace(panelType.FullName!, "TestPlugin.Editor.GonePanelViewModel"));
            Assert.DoesNotContain(PanelsOf(gone), each => each.GetType() == panelType);
            Assert.Equal(8, PanelsOf(gone).Count(each => DockPanels.IsPanel(each.GetType())));
        }
        finally
        {
            Locator.CurrentMutable.UnregisterAll(panelType);
        }
    }

    private static List<IDockable> PanelsOf(IDockable dockable) => dockable switch
    {
        IRootDock root => (root.VisibleDockables ?? []).Concat(root.HiddenDockables ?? []).SelectMany(PanelsOf).ToList(),
        IDock dock => (dock.VisibleDockables ?? []).SelectMany(PanelsOf).ToList(),
        _ => [dockable],
    };

    private LevelChunk CreateChunk(Folder folder, string name)
    {
        var crash = _project.Add(new GameObject(), "Crash", 0x0);
        crash.SetData(new GameObjectData(crash) { Name = "Crash" });
        var surface = new CollisionSurface { Chunk = "default", LayoutID = ChunkLayouts.CollisionSurfaces };
        surface.Parameters.Add(CollisionSurface.EditorColorParameter, CollisionSurface.DefaultColors[0]);
        _project.Add(surface, "Surface", 0x0);
        surface.SetData(new CollisionSurfaceData(surface));
        return (LevelChunk)AssetFactory.CreateAsset(typeof(LevelChunk), folder, name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<LevelChunk>(), asset => AssetDataFactory.CreateChunkData(folder, asset))!;
    }

    private static (DocumentViewModel Document, ChunkResourcesTreeViewModel Tree, Window Window) OpenResources(LevelChunk chunk)
    {
        var viewport = new ViewportViewModel();
        var document = new DocumentViewModel(chunk, viewport);
        document.Initialize();
        viewport.Init(document);
        var tree = Assert.IsType<ChunkResourcesTreeViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.ChunkResources")!).Construct());
        var window = new Window { Content = new ContentControl { Content = tree }, Width = 400, Height = 700 };
        window.Show();
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }

        return (document, tree, window);
    }

    private static DocumentNodeViewModel Activated(DocumentViewModel document, string path)
    {
        var editor = EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find(path)!).Construct();
        editor.Activator.Activate();
        return editor;
    }
}
