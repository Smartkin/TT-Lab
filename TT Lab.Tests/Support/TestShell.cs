using Dock.Serializer;
using TT_Lab.Project;
using TT_Lab.Project.Prefabs;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.Views;

namespace TT_Lab.Tests.Support;

/// <summary>
/// The shell with TT Lab's panels as the app has them: its window made when asked and never shown (closing it saves the preferences and the
/// layout next to the executable). The shell gives the log its panel, disposing it takes the panel back
/// </summary>
internal sealed class TestShell : IDisposable
{
    private ShellView? _window;

    /// <param name="otherPanels">What the layouts' serializer makes besides TT Lab's panels (a test's registered panel)</param>
    public TestShell(ProjectManager manager, ProjectTreeController tree, ScenesEditorsViewModel? scenes = null, ResourcesEditorsViewModel? resources = null,
        IReadOnlyList<object>? otherPanels = null)
    {
        var aggregator = new TestProject.NullEventAggregator();
        Scenes = scenes ?? new ScenesEditorsViewModel();
        Resources = resources ?? new ResourcesEditorsViewModel();
        Log = new LogViewModel(aggregator, manager);
        Tree = new ProjectTreeViewModel(tree, aggregator, Scenes, Resources);
        ChunkResources = new ChunkResourcesViewModel(Scenes);
        Inspector = new ChunkInspectorViewModel(Scenes, Resources);
        var history = new HistoryViewModel(Scenes, Resources);
        var prefabs = new PrefabsViewModel(Scenes, aggregator, new PrefabPictures());
        CutsceneTimeline = new CutsceneTimelineViewModel(Resources);
        var panels = new Panels([Scenes, Resources, Log, Tree, ChunkResources, Inspector, history, prefabs, CutsceneTimeline, .. otherPanels ?? []]);
        Factory = new DockFactory(new DockSerializer(panels), Scenes, Resources, Log, Tree, ChunkResources, Inspector, history, prefabs, CutsceneTimeline);
        Shell = new ShellViewModel(null!, Log, new EditorsViewModel(Scenes, Resources, manager), Tree, ChunkResources, Factory, aggregator, manager);
    }

    public ScenesEditorsViewModel Scenes { get; }

    public ResourcesEditorsViewModel Resources { get; }

    public LogViewModel Log { get; }

    public ProjectTreeViewModel Tree { get; }

    public ChunkResourcesViewModel ChunkResources { get; }

    public ChunkInspectorViewModel Inspector { get; }

    public CutsceneTimelineViewModel CutsceneTimeline { get; }

    public DockFactory Factory { get; }

    public ShellViewModel Shell { get; }

    public ShellView Window => _window ??= new ShellView(Shell);

    public void Dispose()
    {
        LogPanel.Attach(null);
    }

    private sealed class Panels(object[] panels) : IServiceProvider
    {
        public object? GetService(Type serviceType) => panels.FirstOrDefault(panel => panel.GetType() == serviceType);
    }
}
