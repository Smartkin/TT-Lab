using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Panels;

namespace TT_Lab.Commands;

// TT Lab's own panels, in the Window menu's order (Locate in Project Tree goes between the Project Tree and Chunk Resources, ShellCommands)
internal sealed class PanelCommands : ICommandSet
{
    public void Register()
    {
        DockPanels.Register<ProjectTreeViewModel>(new DockPanelInfo("ProjectTree", "Project Tree", DockArea.Side) { Order = 100 });
        DockPanels.Register<ChunkResourcesViewModel>(new DockPanelInfo("ChunkResources", "Chunk Resources", DockArea.Side) { Order = 120 });
        DockPanels.Register<ChunkInspectorViewModel>(new DockPanelInfo("ChunkInspector", "Inspector", DockArea.Side) { Order = 130 });
        DockPanels.Register<ScenesEditorsViewModel>(new DockPanelInfo("ScenesPane", "Scenes", DockArea.Documents) { Order = 140 });
        DockPanels.Register<ResourcesEditorsViewModel>(new DockPanelInfo("ResourcesPane", "Resources", DockArea.Documents) { Order = 150 });
        DockPanels.Register<LogViewModel>(new DockPanelInfo("Logger", "Log", DockArea.Bottom) { Order = 160 });
        DockPanels.Register<HistoryViewModel>(new DockPanelInfo("History", "History", DockArea.Side) { Order = 170 });
        DockPanels.Register<PrefabsViewModel>(new DockPanelInfo("Prefabs", "Prefabs", DockArea.Bottom) { Order = 180 });
        // Docks in a pane of its own under the documents (DockFactory), a cutscene opened shows it
        DockPanels.Register<CutsceneTimelineViewModel>(new DockPanelInfo("CutsceneTimeline", "Cutscene Timeline", DockArea.Bottom) { Order = 190 });
    }
}
