using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Model.Controls;
using Dock.Model.Core;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using Splat;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Commands;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.ViewModels.Panels;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.Views.Editors;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Commands;

// What a feature registers shows where TT Lab's own entries do: shell commands under their menu with their gestures and enabled states, asset
// commands on the rows, in Chunk Resources and in the asset header's More menu where they apply, property commands on the values they're for,
// viewport commands in their modes, panels in the Window menu and in layouts. The registries are global: what a test registers it takes out
// again, and the tests run with the menu snapshots' collection
[Collection(ProjectCollection.Name)]
public sealed class CommandRegistryTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private Package Global => _project.Project.GlobalPackagePS2;

    private static ProjectManager Manager => Locator.Current.GetService<ProjectManager>()!;

    [Fact]
    public void EntriesGoByTheirGroupsLowestOrderThenTheirOwnAndGroupLessOnesLast()
    {
        var entries = new (string Name, string? Group, int Order)[]
        {
            ("loose", null, 0), ("b2", "B", 300), ("a1", "A", 200), ("b1", "B", 100), ("a0", "A", 200), ("c", "C", 100),
        };

        var groups = CommandMenus.Arrange(entries, entry => entry.Group, entry => entry.Order);

        // B and C both start at 100, B was registered first; an order's tie goes by registration too
        Assert.Equal(["b1 b2", "c", "a1 a0", "loose"], groups.Select(group => string.Join(' ', group.Select(entry => entry.Name))));
    }

    [AvaloniaFact]
    public void AShellCommandShowsUnderItsMenuWithItsGestureAndEnabledState()
    {
        var canPing = false;
        var pinged = 0;
        var gesture = new KeyGesture(Key.K, KeyModifiers.Control | KeyModifiers.Alt);
        ShellMenus.Add(new MenuCommand("test.tools.ping", ShellMenus.Tools, "Ping")
        {
            Group = "Test",
            Order = 50,
            Gesture = gesture,
            Name = "TestPingItem",
            ToolTip = "Pings",
            HeaderOf = _ => pinged == 0 ? "Ping" : $"Ping again ({pinged})",
            IsChecked = _ => pinged > 0,
            WhyDisabled = _ => canPing ? null : "Nothing to ping",
            Run = _ =>
            {
                pinged++;
                return Task.CompletedTask;
            },
        });
        ShellMenus.Add(new MenuCommand("test.edit.thing", ShellMenus.Edit, "Undo the thing") { Run = _ => Task.CompletedTask });
        ShellMenus.Add(new MenuCommand("test.own-menu.thing", "Test Menu", "Thing") { Run = _ => Task.CompletedTask });
        using var shell = new TestShell(Manager, _project.Tree);
        try
        {
            var menu = shell.Window.FindControl<Menu>("MainMenu")!;
            var tops = menu.Items.OfType<MenuItem>().ToList();
            var tools = tops.Single(top => ShellMenuPlacement.GetMenu(top) == ShellMenus.Tools);
            // A group of a lower order goes first, a separator after it
            var ping = Assert.IsType<MenuItem>(tools.Items[0]);
            Assert.IsType<Separator>(tools.Items[1]);
            Assert.Equal("Ping", ping.Header);
            Assert.Same(ping, shell.Window.FindControl<MenuItem>("TestPingItem"));
            Assert.Equal(gesture, ping.InputGesture);
            Assert.Equal(gesture, HotKeyManager.GetHotKey(ping));

            // Worked out as the menu opens, its reason as its tooltip
            tools.IsSubMenuOpen = true;
            Assert.False(ping.IsEnabled);
            Assert.Equal("Nothing to ping", ToolTip.GetTip(ping));
            Assert.True(ToolTip.GetShowOnDisabled(ping));
            Assert.Equal(MenuItemToggleType.CheckBox, ping.ToggleType);
            Assert.False(ping.IsChecked);
            tools.IsSubMenuOpen = false;

            // Shown grayed out when the menu was last open, its hot key runs it once it can: the menu closing turned the item on again (the
            // hot key goes by the item being enabled), and the command says whether it can run when it's pressed
            canPing = true;
            shell.Window.KeyPress(Key.K, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.K, "k");
            Assert.Equal(1, pinged);

            tools.IsSubMenuOpen = true;
            Assert.True(ping.IsEnabled);
            Assert.Equal("Pings", ToolTip.GetTip(ping));
            Assert.Equal("Ping again (1)", ping.Header);
            Assert.True(ping.IsChecked);
            tools.IsSubMenuOpen = false;

            // Shown enabled last, the gesture still asks the command
            canPing = false;
            shell.Window.KeyPress(Key.K, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.K, "k");
            Assert.Equal(1, pinged);

            // The Edit menu shows what it has (Undo Replace, then the command of no group), a menu of another key is a menu of its own before
            // Preferences
            var edit = tops.Single(top => ShellMenuPlacement.GetMenu(top) == ShellMenus.Edit);
            Assert.True(edit.IsVisible);
            Assert.Equal(["Undo Replace", "Undo the thing"], edit.Items.OfType<MenuItem>().Select(item => item.Header));
            var headers = menu.Items.OfType<MenuItem>().Select(item => item.Header as string).ToList();
            Assert.Equal(headers.IndexOf("Preferences") - 1, headers.IndexOf("Test Menu"));
        }
        finally
        {
            ShellMenus.Remove("test.tools.ping");
            ShellMenus.Remove("test.edit.thing");
            ShellMenus.Remove("test.own-menu.thing");
        }
    }

    // While the shell shows (from its window's Opened to its Closed), what's registered and taken out shows at once
    [AvaloniaFact]
    public async Task AShownShellFollowsTheCommands()
    {
        var undoReplace = ShellMenus.All.Single(command => command.Id == ReplaceEverywhereCommands.UndoId);
        using var shell = new TestShell(Manager, _project.Tree);
        shell.Window.Menus.Follow();
        try
        {
            // Edit's own command taken out, it has nothing and hides
            var edit = shell.Window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>().Single(top => ShellMenuPlacement.GetMenu(top) == ShellMenus.Edit);
            Assert.True(edit.IsVisible);
            ShellMenus.Remove(undoReplace.Id);
            await WaitUntil(() => !edit.IsVisible);

            ShellMenus.Add(new MenuCommand("test.edit.later", ShellMenus.Edit, "Later") { Name = "TestLaterItem", Run = _ => Task.CompletedTask });
            await WaitUntil(() => edit.IsVisible);
            Assert.NotNull(shell.Window.FindControl<MenuItem>("TestLaterItem"));
            ShellMenus.Remove("test.edit.later");
            await WaitUntil(() => !edit.IsVisible);
            Assert.Null(shell.Window.FindControl<MenuItem>("TestLaterItem"));
            // The window's own names stay
            Assert.NotNull(shell.Window.FindControl<MenuItem>("OpenRecentSubMenu"));
        }
        finally
        {
            ShellMenus.Remove("test.edit.later");
            if (ShellMenus.All.All(command => command.Id != undoReplace.Id))
            {
                ShellMenus.Add(undoReplace);
            }

            shell.Window.Menus.Dispose();
        }
    }

    [AvaloniaFact]
    public async Task AnAssetCommandShowsWhereItApplies()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"), Path.Combine(Global.Name, "levels"));
        var crate = AddObject("Crate");
        var barrel = AddObject("Barrel");
        var ran = new List<(IAsset Asset, AssetCommandPlaces Place, DocumentViewModel? Document)>();
        var busy = false;
        AssetCommands.Add(new AssetCommand("test.assets.open-crate", "Open the crate")
        {
            AppliesTo = context => context.Asset is GameObject or ObjectInstance,
            WhyDisabled = context => busy ? "Busy" : context.Asset.Alias is "Crate" or "Instance 0" ? null : "Only crates open",
            Run = context =>
            {
                ran.Add((context.Asset, context.Place, context.Document));
                return Task.CompletedTask;
            },
        });

        // Picked once it can't run any more (what it goes by changed while its menu was open), it asks again and doesn't; then it runs
        async Task Pick(Action pick)
        {
            var before = ran.Count;
            busy = true;
            pick();
            Assert.Equal(before, ran.Count);
            busy = false;
            pick();
            await WaitUntil(() => ran.Count > before);
        }

        try
        {
            // After TT Lab's own items, a separator between
            var row = crate.GetResourceTreeElement();
            await row.CreateContextMenuAction();
            var item = row.MenuOptions.Last();
            Assert.Equal("Open the crate", item.Header);
            Assert.Equal("-", row.MenuOptions[^2].Header);
            Assert.True(item.IsEnabled);
            await Pick(() => item.Command!.Execute(null));
            Assert.Equal(((IAsset)crate, AssetCommandPlaces.ProjectTree, (DocumentViewModel?)null), Assert.Single(ran));

            // Grayed out with its reason under it
            var barrelRow = barrel.GetResourceTreeElement();
            await barrelRow.CreateContextMenuAction();
            var grayed = barrelRow.MenuOptions.Last();
            Assert.False(grayed.IsEnabled);
            Assert.Equal(["Open the crate", "Only crates open"], ((StackPanel)grayed.Header!).Children.OfType<TextBlock>().Select(text => text.Text));

            // Not where it doesn't apply
            var folder = _project.GetFolder(Global, "GameObject").GetResourceTreeElement();
            await folder.CreateContextMenuAction();
            Assert.DoesNotContain(folder.MenuOptions, option => Equals(option.Header, "Open the crate"));

            // A chunk's resources, with the chunk's document
            var chunk = CreateChunk(_project.GetFolder(Global, "levels"), "beach");
            var (document, tree, window) = OpenResources(chunk);
            var instance = tree.Folders.Single(kind => kind.Caption == "Object Instance").Children.Single().Children.Single();
            var entries = tree.GetMenu(instance);
            Assert.True(entries[^2].IsSeparator);
            Assert.Equal(("Open the crate", true), (entries[^1].Header, entries[^1].IsEnabled));
            await Pick(entries[^1].Action!);
            Assert.Equal(AssetCommandPlaces.ChunkResources, ran[1].Place);
            Assert.Same(document, ran[1].Document);
            Assert.DoesNotContain(tree.GetMenu(tree.Folders.Single(kind => kind.Caption == "Scenery").Children.Single()), entry => entry.Header == "Open the crate");
            window.Close();

            // The asset header's More menu shows what applies to its asset, worked out as it opens, run with the header's document
            var (headerWindow, headerDocument, more) = ShowHeader(crate);
            try
            {
                Assert.True(more.IsEffectivelyVisible);
                Click(headerWindow, more);
                var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
                await WaitUntil(() => flyout.IsOpen);
                // Find usages is every asset's
                var open = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Open the crate"));
                Assert.True(open.IsEnabled);
                await Pick(() => open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
                Assert.Equal(((IAsset)crate, AssetCommandPlaces.AssetHeader, (DocumentViewModel?)headerDocument), ran[2]);
            }
            finally
            {
                headerWindow.Close();
                headerDocument.Close();
            }

            var camera = _project.Add(new Camera { Chunk = "default", LayoutID = 4 }, "Camera");
            camera.SetData(new CameraData(camera));
            Assert.DoesNotContain("Open the crate", await MoreItems(camera));
        }
        finally
        {
            AssetCommands.Remove("test.assets.open-crate");
        }
    }

    // Only the places it's for
    [AvaloniaFact]
    public async Task AnAssetCommandOfOnePlaceShowsOnlyThere()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "GameObject"));
        var crate = AddObject("Crate");
        AssetCommands.Add(new AssetCommand("test.assets.header-only", "Header only")
        {
            Places = AssetCommandPlaces.AssetHeader,
            Run = _ => Task.CompletedTask,
        });
        try
        {
            var row = crate.GetResourceTreeElement();
            await row.CreateContextMenuAction();
            Assert.DoesNotContain(row.MenuOptions, option => Equals(option.Header, "Header only"));
            Assert.Contains("Header only", await MoreItems(crate));
        }
        finally
        {
            AssetCommands.Remove("test.assets.header-only");
        }
    }

    [AvaloniaFact]
    public async Task APropertyCommandShowsOnTheValuesItsFor()
    {
        var camera = _project.Add(new Camera { Chunk = "default", LayoutID = 4 }, "Camera");
        camera.SetData(new CameraData(camera) { BlendTime = 2.0f });
        var document = new DocumentViewModel(camera);
        document.Initialize();
        PropertyCommands.Add(new PropertyCommand("test.values.halve", "Halve")
        {
            AppliesTo = context => context.Property.GetValue() is float,
            Run = context =>
            {
                context.Property.SetValue((float)context.Property.GetValue()! / 2);
                return Task.CompletedTask;
            },
        });
        try
        {
            var blendTime = Activated(document, "Root.AssetData.BlendTime");
            var items = PropertyMenu.Items(blendTime, null);
            Assert.IsType<Separator>(items[^2]);
            var halve = Assert.IsType<MenuItem>(items[^1]);
            Assert.Equal("Halve", halve.Header);
            Assert.DoesNotContain(PropertyMenu.Items(Activated(document, "Root.AssetData"), null), item => item is MenuItem { Header: "Halve" });

            halve.Command!.Execute(null);
            await WaitUntil(() => Equals(document.PropertyGraph.Find("Root.AssetData.BlendTime")!.GetValue(), 1.0f));
            document.Undo();
            Assert.Equal(2.0f, document.PropertyGraph.Find("Root.AssetData.BlendTime")!.GetValue());
        }
        finally
        {
            PropertyCommands.Remove("test.values.halve");
        }
    }

    [AvaloniaFact]
    public async Task AViewportCommandShowsInItsModes()
    {
        _project.BuildProjectTree(Path.Combine(Global.Name, "levels"));
        var chunk = CreateChunk(_project.GetFolder(Global, "levels"), "beach");
        var document = new DocumentViewModel(chunk);
        document.Initialize();
        var viewport = new ViewportViewModel();
        viewport.Init(document);
        ViewportMenuContext? ran = null;
        var busy = false;
        ViewportCommands.Add(new ViewportCommand("test.viewport.marker", "Marker")
        {
            Modes = ViewportMenuModes.Instances | ViewportMenuModes.SceneryCollision,
            WhyDisabled = context => context.IsCursorPlaced && !busy ? null : string.Empty,
            IsChecked = context => context.Mode == ViewportMenuModes.Instances,
            Run = context =>
            {
                ran = context;
                return Task.CompletedTask;
            },
        });
        try
        {
            var entries = viewport.CreateMenuEntries(chunk, true);
            Assert.True(entries[^2].IsSeparator);
            Assert.Equal(("Marker", true, (bool?)true), (entries[^1].Header, entries[^1].IsEnabled, entries[^1].IsChecked));
            Assert.False(viewport.CreateMenuEntries(chunk, false)[^1].IsEnabled);
            // Picked once it can't run any more, it asks again and doesn't
            busy = true;
            entries[^1].Action!();
            Assert.Null(ran);
            busy = false;
            entries[^1].Action!();
            await WaitUntil(() => ran != null);
            Assert.Same(chunk, ran!.Chunk);
            Assert.Same(document, ran.Document);
            Assert.Equal(ViewportMenuModes.Instances, ran.Mode);

            viewport.SetEditModeCommand.Execute(ViewportEditMode.Scenery).Subscribe();
            Assert.DoesNotContain(viewport.CreateMenuEntries(chunk, true), entry => entry.Header == "Marker");
            viewport.EditCollisionCommand.Execute().Subscribe();
            Assert.Equal((bool?)false, viewport.CreateMenuEntries(chunk, true).Single(entry => entry.Header == "Marker").IsChecked);
        }
        finally
        {
            ViewportCommands.Remove("test.viewport.marker");
            viewport.Close();
        }
    }

    [AvaloniaFact]
    public void ARegisteredPanelOpensFromTheWindowMenuAndSavesInALayout()
    {
        var panel = new TestPanel();
        Locator.CurrentMutable.RegisterConstant(panel);
        DockPanels.Register<TestPanel>(new DockPanelInfo("test.panel", "Test Panel", DockArea.Bottom) { Order = 500 });
        using var shell = new TestShell(Manager, _project.Tree, otherPanels: [panel]);
        try
        {
            var window = shell.Window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>().Single(top => ShellMenuPlacement.GetMenu(top) == ShellMenus.Window);
            var headers = window.Items.Select(item => (item as MenuItem)?.Header as string ?? "---").ToList();
            // With the panels, after TT Lab's own (the Usages panel the last of them)
            Assert.Equal(headers.IndexOf("Usages") + 1, headers.IndexOf("Test Panel"));
            Assert.False(shell.Factory.IsInLayout(panel));

            window.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Test Panel")).Command!.Execute(null);

            Assert.True(shell.Factory.IsInLayout(panel));
            Assert.Equal("LogPane", ((IDock)panel.Owner!).Id);
            var saved = shell.Factory.SerializeLayout();
            Assert.Contains(typeof(TestPanel).FullName!, saved);
            var loaded = shell.Factory.DeserializeLayout(saved);
            Assert.Contains(PanelsOf(loaded), dockable => ReferenceEquals(dockable, panel));
        }
        finally
        {
            DockPanels.Remove("test.panel");
            Locator.CurrentMutable.UnregisterAll<TestPanel>();
        }
    }

    // A layout saved with a plugin's panel loads without it once the plugin is gone, so do layouts naming types of nobody
    [AvaloniaFact]
    public void ALayoutNamingAPanelNobodyRegisteredLoadsWithoutIt()
    {
        var panel = new TestPanel();
        Locator.CurrentMutable.RegisterConstant(panel);
        DockPanels.Register<TestPanel>(new DockPanelInfo("test.panel", "Test Panel", DockArea.Bottom));
        string saved;
        using var shell = new TestShell(Manager, _project.Tree, otherPanels: [panel]);
        var warnings = new List<string>();
        void Warned(string line, Log.LogType type)
        {
            if (type == Log.LogType.Warning)
            {
                warnings.Add(line);
            }
        }

        try
        {
            shell.Factory.ShowPanel("test.panel");
            // The panel is the pane's active one, its dock refers to it
            shell.Factory.SetActiveDockable(panel);
            saved = shell.Factory.SerializeLayout();
        }
        finally
        {
            DockPanels.Remove("test.panel");
            Locator.CurrentMutable.UnregisterAll<TestPanel>();
        }

        Log.LineWritten += Warned;
        try
        {
            var loaded = shell.Factory.DeserializeLayout(saved);

            Assert.DoesNotContain(PanelsOf(loaded), dockable => dockable is TestPanel);
            Assert.Equal(8, PanelsOf(loaded).Count(dockable => DockPanels.IsPanel(dockable.GetType())));
            Assert.Contains(warnings, line => line.Contains(typeof(TestPanel).FullName!));

            // A panel of an assembly TT Lab never had
            var foreign = saved.Replace($"{typeof(TestPanel).FullName}, {typeof(TestPanel).Assembly.GetName().Name}", "Some.Plugin.NotesPanel, Some.Plugin");
            var withoutForeign = shell.Factory.DeserializeLayout(foreign);
            Assert.Equal(8, PanelsOf(withoutForeign).Count(dockable => DockPanels.IsPanel(dockable.GetType())));
            Assert.Contains(warnings, line => line.Contains("Some.Plugin.NotesPanel"));
        }
        finally
        {
            Log.LineWritten -= Warned;
        }
    }

    // A layout whose root isn't one of Dock's docks is refused before anything of it is made: loading one closes the floating windows first
    [AvaloniaFact]
    public void ALayoutThatIsNoDockIsRefused()
    {
        using var shell = new TestShell(Manager, _project.Tree);
        var saved = shell.Factory.SerializeLayout();
        var withoutType = JObject.Parse(saved);
        withoutType.Remove("$type");

        Assert.Equal(saved, shell.Factory.ValidateLayout(saved));
        Assert.Throws<InvalidDataException>(() => shell.Factory.ValidateLayout($"[{saved}]"));
        Assert.Throws<InvalidDataException>(() => shell.Factory.ValidateLayout(withoutType.ToString()));
        // A panel is no layout either
        Assert.Throws<InvalidDataException>(() => shell.Factory.ValidateLayout($$"""{ "$type": "{{typeof(LogViewModel).FullName}}, {{typeof(LogViewModel).Assembly.GetName().Name}}" }"""));
    }

    // A registered panel is one of TT Lab's services' singletons, TT Lab's own (which its scan of its view models finds) and other assemblies'
    // (after it): the shell, the dock factory, the editors and the layouts' serializer have to get the same panel
    [AvaloniaFact]
    public void ARegisteredPanelIsASingletonOfTheServices()
    {
        DockPanels.Register<TestPanel>(new DockPanelInfo("test.panel", "Test Panel", DockArea.Bottom));
        try
        {
            var services = new ServiceCollection().AddViewModels(typeof(App).Assembly);
            ServiceLifetime LifetimeOf(Type type) => services.Single(service => service.ServiceType == type).Lifetime;

            Type[] ownPanels =
            [
                typeof(ProjectTreeViewModel), typeof(ChunkResourcesViewModel), typeof(ChunkInspectorViewModel), typeof(ScenesEditorsViewModel),
                typeof(ResourcesEditorsViewModel), typeof(LogViewModel), typeof(HistoryViewModel), typeof(PrefabsViewModel), typeof(CutsceneTimelineViewModel),
            ];
            Assert.All(ownPanels, panel => Assert.True(DockPanels.IsPanel(panel)));
            Assert.All(DockPanels.All, panel => Assert.Equal(ServiceLifetime.Singleton, LifetimeOf(panel.PanelType)));
            Assert.Equal(ServiceLifetime.Singleton, LifetimeOf(typeof(TestPanel)));
            // A view model of no panel is made for whoever asks
            Assert.Equal(ServiceLifetime.Transient, LifetimeOf(typeof(PreferencesViewModel)));
        }
        finally
        {
            DockPanels.Remove("test.panel");
        }
    }

    private static List<IDockable> PanelsOf(IDockable dockable) => dockable switch
    {
        IRootDock root => (root.VisibleDockables ?? []).Concat(root.HiddenDockables ?? []).SelectMany(PanelsOf).ToList(),
        IDock dock => (dock.VisibleDockables ?? []).SelectMany(PanelsOf).ToList(),
        _ => [dockable],
    };

    // What the asset header's More menu offers, none when it doesn't show
    private static async Task<List<string>> MoreItems(IAsset asset)
    {
        var (window, document, more) = ShowHeader(asset);
        try
        {
            if (!more.IsEffectivelyVisible)
            {
                return [];
            }

            Click(window, more);
            var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
            await WaitUntil(() => flyout.IsOpen);
            return flyout.Items.OfType<MenuItem>().Select(item => item.Header as string ?? string.Empty).ToList();
        }
        finally
        {
            window.Close();
            document.Close();
        }
    }

    // The asset's document shown in a window, with its header's More button
    private static (Window Window, DocumentViewModel Document, Button More) ShowHeader(IAsset asset)
    {
        var document = new DocumentViewModel(asset);
        document.Initialize();
        var window = new Window { Content = new DocumentView { ViewModel = document }, Width = 900, Height = 600 };
        window.Show();
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }

        return (window, document, window.GetVisualDescendants().OfType<Button>().Single(button => Equals(ToolTip.GetTip(button), DocumentModelView.MoreHint)));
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

    private GameObject AddObject(string name)
    {
        var folder = _project.GetFolder(Global, "GameObject");
        var gameObject = (GameObject)AssetFactory.CreateAsset(typeof(GameObject), folder, name, string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<GameObject>(), created =>
        {
            created.SetData(new GameObjectData(created) { Name = name });
            return AssetCreationStatus.Success;
        })!;
        gameObject.Serialize(SerializationFlags.FixReferences);
        return gameObject;
    }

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

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    public sealed class TestPanel : Dock.Model.ReactiveUI.Controls.Document
    {
        public TestPanel()
        {
            Id = "TestPanel";
            Title = "Test Panel";
        }
    }
}
