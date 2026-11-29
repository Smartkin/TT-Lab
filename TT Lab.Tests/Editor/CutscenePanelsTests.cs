using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model.Core;
using Dock.Serializer;
using Splat;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Controls;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Composite;
using TT_Lab.ViewModels.Editors.Cutscenes;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.Views.Editors.Cutscenes;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// A cutscene's timeline is the Cutscene Timeline panel's, which opening the cutscene shows in a pane of its own with the focus, and what it
// selects goes to the Inspector panel: the tab keeps the cutscene's own settings (its preview chunk, queuing object, music)
[Collection(ProjectCollection.Name)]
public sealed class CutscenePanelsTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly ProjectTreeController _tree = new(new TestProject.NullEventAggregator());
    private readonly Cutscene _cutscene;
    private readonly GameObject _other;

    public CutscenePanelsTests()
    {
        var package = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(package.Name, "levels"), Path.Combine(package.Name, "Code"));
        _other = _project.Add(new GameObject(), "OTHER", 0x31);
        _other.SetData(new GameObjectData(_other) { ModelSlots = [new ModelSlot()] });
        _cutscene = _project.Add(new Cutscene(), "CUT", 0);
        _cutscene.SetData(new CutsceneData(_cutscene)
        {
            Frames = 200,
            Camera = new CutsceneCamera { Shots = [new CutsceneShot { Name = "Wide", X = CutsceneChannel.Of(2), FieldOfView = CutsceneChannel.Of(45) }] }
        });
        _project.GetFolder(package, "Code").AddChild(_cutscene);
    }

    public void Dispose()
    {
        Locator.CurrentMutable.UnregisterAll<DockFactory>();
        _tree.Dispose();
        _project.Dispose();
    }

    [AvaloniaFact]
    public async Task OpeningACutsceneShowsItsTimelineWithTheFocus()
    {
        var (factory, resources, inspector, timeline) = CreateShellFactory();
        var window = Show(factory);
        var errors = new BindingErrors(window);
        var sink = Avalonia.Logging.Logger.Sink;
        Avalonia.Logging.Logger.Sink = errors;
        try
        {
            Assert.False(factory.IsInLayout(timeline));
            var tab = await Open(resources, _cutscene);
            var editor = tab.CutsceneEditor!;

            await WaitUntil(() => timeline.Editor == editor && factory.IsInLayout(timeline));
            var pane = Assert.IsAssignableFrom<IDock>(timeline.Owner);
            Assert.Equal("CutsceneTimelinePane", pane.Id);
            Assert.Same(timeline, pane.ActiveDockable);
            await WaitUntil(() => TimelineControl(window) is { IsFocused: true });

            // The tab has the settings and the viewport, the timeline is the panel's only. The shell shows the Resources panel opening the
            // editor, the factory alone doesn't
            factory.SetActiveDockable(resources);
            await WaitUntil(() => window.GetVisualDescendants().OfType<CutsceneEditorView>().Any());
            var tabView = window.GetVisualDescendants().OfType<CutsceneEditorView>().Single();
            Assert.Same(editor.Document.Root, tabView.FindControl<ContentControl>("Settings")!.Content);
            Assert.Empty(tabView.GetVisualDescendants().OfType<CutsceneTimeline>());
            Assert.Null(editor.Document.Inspector);

            // A shot picked is inspected in the Inspector panel, the tab keeps the cutscene's settings
            editor.Selection = new TimelineSelection(editor.Lanes.ToList().FindIndex(lane => lane.Kind == TimelineLaneKind.Shots), Shot: 0);
            await WaitUntil(() => inspector.Inspected?.Property == editor.ShotNode(0));
            Assert.Same(editor.Document.Root, tabView.FindControl<ContentControl>("Settings")!.Content);
            Assert.Same(inspector, ((IDock)inspector.Owner!).ActiveDockable);
            errors.Settle();
            Assert.Empty(errors.Lines);
        }
        finally
        {
            Avalonia.Logging.Logger.Sink = sink;
            window.Close();
        }
    }

    // The panel follows the Resources panel's tab: another resource leaves it empty, the cutscene's tab again shows its timeline, even with
    // the panel closed meanwhile, and so does a cutscene opened again
    [AvaloniaFact]
    public async Task TheTimelineFollowsTheActiveTab()
    {
        var (factory, resources, _, timeline) = CreateShellFactory();
        var window = Show(factory);
        try
        {
            var tab = await Open(resources, _cutscene);
            await WaitUntil(() => timeline.Editor == tab.CutsceneEditor && TimelineControl(window) != null);

            await Open(resources, _other);
            await WaitUntil(() => timeline.Editor == null);
            factory.HideDockable(timeline);
            Assert.False(factory.IsInLayout(timeline));

            resources.TabsFactory.SetActiveDockable(tab);
            await WaitUntil(() => timeline.Editor == tab.CutsceneEditor && factory.IsInLayout(timeline) && TimelineControl(window) != null);

            factory.HideDockable(timeline);
            resources.TabsFactory.CloseDockable(tab);
            await WaitUntil(() => !resources.Tabs.Contains(tab) && timeline.Editor == null);
            var again = await Open(resources, _cutscene);
            await WaitUntil(() => timeline.Editor == again.CutsceneEditor && factory.IsInLayout(timeline));
            await WaitUntil(() => TimelineControl(window) is { IsFocused: true });
        }
        finally
        {
            window.Close();
        }
    }

    private static CutsceneTimeline? TimelineControl(Window window) =>
        window.GetVisualDescendants().OfType<CutsceneTimeline>().FirstOrDefault(control => control.IsEffectivelyVisible);

    private static async Task<TabbedEditorViewModel> Open(ResourcesEditorsViewModel resources, IAsset asset)
    {
        resources.OpenEditor(asset);
        var tab = resources.Tabs.Single(tab => tab.EditableResource == asset.URI);
        await WaitUntil(() => tab.IsLoaded && (asset is not Cutscene || tab.CutsceneEditor != null));
        return tab;
    }

    private static Window Show(DockFactory factory)
    {
        var dock = new DockControl { Factory = factory, InitializeFactory = true, InitializeLayout = true, Layout = factory.CreateLayout() };
        var window = new Window { Content = dock, Width = 1280, Height = 900 };
        window.Show();
        return window;
    }

    private (DockFactory, ResourcesEditorsViewModel, ChunkInspectorViewModel, CutsceneTimelineViewModel) CreateShellFactory()
    {
        var aggregator = new TestProject.NullEventAggregator();
        var projectManager = new ProjectManager();
        var scenes = new ScenesEditorsViewModel();
        var resources = new ResourcesEditorsViewModel();
        var log = new LogViewModel(aggregator, projectManager);
        var projectTree = new ProjectTreeViewModel(_tree, aggregator, scenes, resources);
        var chunkResources = new ChunkResourcesViewModel(scenes);
        var inspector = new ChunkInspectorViewModel(scenes, resources);
        var history = new HistoryViewModel(scenes, resources);
        var prefabs = new PrefabsViewModel(scenes, aggregator, new TT_Lab.Project.Prefabs.PrefabPictures());
        var timeline = new CutsceneTimelineViewModel(resources);
        var panels = new Panels([scenes, resources, log, projectTree, chunkResources, inspector, history, prefabs, timeline]);
        var factory = new DockFactory(new DockSerializer(panels), scenes, resources, log, projectTree, chunkResources, inspector, history, prefabs, timeline);
        // The panels show themselves through the shell's factory
        Locator.CurrentMutable.RegisterConstant(factory);
        return (factory, resources, inspector, timeline);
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

    private sealed class Panels(object[] panels) : IServiceProvider
    {
        public object? GetService(Type serviceType) => panels.FirstOrDefault(panel => panel.GetType() == serviceType);
    }
}
