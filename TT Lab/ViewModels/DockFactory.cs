using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.ReactiveUI.Controls;
using Newtonsoft.Json.Linq;
using Splat;
using TT_Lab.Extensions;
using TT_Lab.ViewModels.Panels;

namespace TT_Lab.ViewModels;

internal class DockFactory : DockFactoryBase
{
    private const string DocumentsAreaPaneId = "DocumentsAreaPane";
    private const string DocumentsPaneId = "DocumentsPane";
    private const string LogPaneId = "LogPane";
    private const string ProjectTreePaneId = "ProjectTreePane";
    private const string CutsceneTimelinePaneId = "CutsceneTimelinePane";
    private const double LogPaneProportion = 0.15;
    private const double ProjectTreePaneProportion = 0.2;
    // The documents' share the timeline takes under them, its lanes need the height the log's pane doesn't have
    private const double CutsceneTimelinePaneProportion = 0.35;
    private static readonly HashSet<string> AllowedLayoutAssemblies = ["Dock.Model", "Dock.Model.ReactiveUI"];

    private readonly IDockSerializer _serializer;
    private readonly ScenesEditorsViewModel _scenes;
    private readonly ResourcesEditorsViewModel _resources;
    private readonly LogViewModel _log;
    private readonly ProjectTreeViewModel _projectTree;
    private readonly ChunkResourcesViewModel _chunkResources;
    private readonly ChunkInspectorViewModel _chunkInspector;
    private readonly HistoryViewModel _history;
    private readonly PrefabsViewModel _prefabs;
    // TT Lab's own panels, made with the shell: the ones of the default layout and the cutscene timeline, which a cutscene opened shows.
    // The others are the service locator's singletons (DockPanels)
    private readonly IReadOnlyList<IDockable> _ownPanels;
    private bool _isClosingWindow;

    public DockFactory(IDockSerializer serializer, ScenesEditorsViewModel scenes, ResourcesEditorsViewModel resources,
        LogViewModel log, ProjectTreeViewModel projectTree, ChunkResourcesViewModel chunkResources, ChunkInspectorViewModel chunkInspector,
        HistoryViewModel history, PrefabsViewModel prefabs, CutsceneTimelineViewModel cutsceneTimeline)
    {
        _serializer = serializer;
        _scenes = scenes;
        _resources = resources;
        _log = log;
        _projectTree = projectTree;
        _chunkResources = chunkResources;
        _chunkInspector = chunkInspector;
        _history = history;
        _prefabs = prefabs;
        _ownPanels = [scenes, resources, log, projectTree, chunkResources, chunkInspector, history, prefabs, cutsceneTimeline];

        HideDocumentsOnClose = true;
        // Switching the shell's tab to Scenes or Resources uses that viewer's active editor, which its own tabs don't tell
        ActiveDockableChanged += (_, args) => NoteViewerUsed(args.Dockable);
        FocusedDockableChanged += (_, args) => NoteViewerUsed(args.Dockable);
    }

    public IRootDock? MainLayout { get; private set; }

    private static void NoteViewerUsed(IDockable? dockable)
    {
        if (dockable is EditorsViewerViewModel viewer)
        {
            viewer.NoteUsed();
        }
    }

    public override IRootDock CreateLayout()
    {
        var documentsPane = new DocumentDock
        {
            Id = DocumentsPaneId,
            IsCollapsable = false,
            VisibleDockables = CreateList<IDockable>(_scenes, _resources),
            ActiveDockable = _scenes
        };
        var logPane = new DocumentDock
        {
            Id = LogPaneId,
            Proportion = LogPaneProportion,
            VisibleDockables = CreateList<IDockable>(_log, _prefabs),
            ActiveDockable = _log
        };
        var projectTreePane = new DocumentDock
        {
            Id = ProjectTreePaneId,
            Proportion = ProjectTreePaneProportion,
            VisibleDockables = CreateList<IDockable>(_projectTree, _chunkResources, _chunkInspector, _history),
            ActiveDockable = _projectTree
        };
        var documentsArea = new ProportionalDock
        {
            Id = DocumentsAreaPaneId,
            Orientation = Orientation.Vertical,
            VisibleDockables = CreateList<IDockable>(documentsPane, new ProportionalDockSplitter(), logPane)
        };
        var mainLayout = new ProportionalDock
        {
            Id = "MainLayout",
            Orientation = Orientation.Horizontal,
            VisibleDockables = CreateList<IDockable>(documentsArea, new ProportionalDockSplitter(), projectTreePane)
        };

        var root = CreateRootDock();
        root.Id = "Root";
        root.IsCollapsable = false;
        root.VisibleDockables = CreateList<IDockable>(mainLayout);
        root.ActiveDockable = mainLayout;
        root.DefaultDockable = mainLayout;

        return AdoptLayout(root);
    }

    public string SerializeLayout()
    {
        var layout = MainLayout ?? throw new InvalidDataException("There is no layout to save");
        if (layout.Windows != null)
        {
            foreach (var window in layout.Windows)
            {
                window.Save();
            }
        }

        return _serializer.Serialize(layout);
    }

    // The layout with only what may be made of it: layouts are deserialized with type name handling, so only Dock's own model and the
    // registered panels (DockPanels) are. Anything else (the panel of a plugin that isn't loaded any more) is taken out with what refers to
    // it, the rest of the layout loads; a layout whose root isn't an object of Dock's model is refused, before loading a layout closes the
    // floating windows
    public string ValidateLayout(string json)
    {
        if (JToken.Parse(json) is not JObject root)
        {
            throw new InvalidDataException("A layout is an object of JSON");
        }

        var rootType = (root["$type"] as JValue)?.Value as string;
        if (rootType == null || !IsDockModel(rootType))
        {
            throw new InvalidDataException($"A layout's root is a dock of Dock's model, not {rootType ?? "an object without a type"}");
        }

        var panelTypes = DockPanels.All.Select(panel => TypeNameOf(panel.PanelType)).ToHashSet(StringComparer.Ordinal);
        var takenOut = new List<string>();
        var goneIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var made in root.Descendants().OfType<JObject>().ToList())
        {
            if (made["$type"] is not JValue { Value: string typeName } || IsAllowed(typeName, panelTypes))
            {
                continue;
            }

            // Inside what's taken out already
            if (!IsUnder(made, root))
            {
                continue;
            }

            goneIds.UnionWith(made.DescendantsAndSelf().OfType<JObject>().Select(inner => inner["$id"]?.ToString()).OfType<string>());
            TakeOut(made);
            takenOut.Add(typeName);
        }

        if (takenOut.Count == 0)
        {
            return json;
        }

        foreach (var reference in root.Descendants().OfType<JObject>().Where(reference => reference["$ref"]?.ToString() is { } id && goneIds.Contains(id)).ToList())
        {
            if (IsUnder(reference, root))
            {
                TakeOut(reference);
            }
        }

        foreach (var typeName in takenOut.Distinct())
        {
            Log.WriteLine($"The layout has {typeName}, which isn't a panel of TT Lab (a plugin's that isn't loaded?): it's left out", Log.LogType.Warning);
        }

        return root.ToString(Newtonsoft.Json.Formatting.None);
    }

    private static string TypeNameOf(Type type) => $"{type.FullName}, {type.Assembly.GetName().Name}";

    private static bool IsAllowed(string typeName, HashSet<string> panelTypes) => IsDockModel(typeName) || panelTypes.Contains(typeName);

    private static bool IsDockModel(string typeName) => AllowedLayoutAssemblies.Contains(typeName[(typeName.IndexOf(',') + 1)..].Trim());

    private static bool IsUnder(JToken token, JToken root) => token.AncestorsAndSelf().Last() == root;

    // An element of a list leaves it, a property's value takes the property along
    private static void TakeOut(JToken token)
    {
        switch (token.Parent)
        {
            case JArray:
                token.Remove();
                break;
            case JProperty property:
                property.Remove();
                break;
        }
    }

    public IRootDock DeserializeLayout(string json)
    {
        var layout = _serializer.Deserialize<IRootDock>(ValidateLayout(json)) ?? throw new InvalidDataException("Layout is empty");
        return AdoptLayout(layout);
    }

    // Shows the registered panel of the ID (DockPanels)
    public void ShowPanel(string id)
    {
        if (DockPanels.Find(id) is not { } registered)
        {
            Log.WriteLine($"There's no panel {id} to show", Log.LogType.Warning);
            return;
        }

        if (PanelOf(registered.PanelType) is not { } panel)
        {
            Log.WriteLine($"{registered.Info.Title} couldn't be made, it isn't shown", Log.LogType.Warning);
            return;
        }

        ShowPanel(panel);
    }

    // TT Lab's own given to the factory, else the one in the layout, else the panel's singleton
    private IDockable? PanelOf(Type type)
    {
        return _ownPanels.FirstOrDefault(panel => panel.GetType() == type)
               ?? MainLayout?.EnumerateDockables().Select(entry => entry.Dockable).FirstOrDefault(dockable => dockable.GetType() == type)
               ?? Locator.Current.GetService(type) as IDockable;
    }

    private static bool IsPanel(IDockable dockable) => DockPanels.IsPanel(dockable.GetType());

    // The pane of the panel's default area, the documents' for what isn't a registered panel. The timeline gets a pane of its own under the
    // documents
    private static string DefaultDockOf(IDockable panel) => panel is CutsceneTimelineViewModel ? CutsceneTimelinePaneId : DockPanels.Of(panel.GetType())?.Info.DefaultArea switch
    {
        DockArea.Bottom => LogPaneId,
        DockArea.Side => ProjectTreePaneId,
        _ => DocumentsPaneId,
    };

    public void ShowPanel(IDockable panel)
    {
        if (MainLayout == null)
        {
            return;
        }

        if (MainLayout.EnumerateDockables().All(entry => entry.Dockable != panel))
        {
            var defaultDockId = DefaultDockOf(panel);
            var target = FindDockInLayout(panel.OriginalOwner)
                         ?? FindDockInLayout(defaultDockId)
                         ?? RecreatePanelDock(defaultDockId)
                         ?? FindDockInLayout(DocumentsPaneId)
                         ?? MainLayout.EnumerateDocks().OfType<IDocumentDock>().FirstOrDefault();
            if (target == null)
            {
                Log.WriteLine($"Couldn't find a place to open {panel.Title} in, try resetting the layout", Log.LogType.Warning);
                return;
            }

            MainLayout.HiddenDockables?.Remove(panel);
            panel.OriginalOwner = null;
            AddDockable(target, panel);
        }

        SetActiveDockable(panel);
        if (panel.Owner is IDock owner)
        {
            SetFocusedDockable(owner, panel);
        }
    }

    /// <summary>
    /// Brings a panel's tab to the front without taking the focus from where the user is, opening the panel when it's closed
    /// </summary>
    public void RevealPanel(IDockable panel)
    {
        if (MainLayout == null)
        {
            return;
        }

        if (!IsInLayout(panel))
        {
            ShowPanel(panel);
            return;
        }

        SetActiveDockable(panel);
    }

    public bool IsInLayout(IDockable panel)
    {
        return MainLayout != null && MainLayout.EnumerateDockables().Any(entry => entry.Dockable == panel);
    }

    public override void HideDockable(IDockable dockable)
    {
        var owner = dockable.Owner as IDock;
        base.HideDockable(dockable);
        if (MainLayout == null || !IsPanel(dockable))
        {
            return;
        }

        // Panels closed inside a floating window get hidden in that window's root which is thrown away together with the window
        if (dockable.Owner is IRootDock hiddenIn && hiddenIn != MainLayout)
        {
            hiddenIn.HiddenDockables?.Remove(dockable);
            MainLayout.HiddenDockables ??= CreateList<IDockable>();
            MainLayout.HiddenDockables.Add(dockable);
            dockable.Owner = MainLayout;
        }

        // Hiding doesn't collapse the emptied pane. Collapsing inside a closing window would try to remove that window again
        if (owner != null && !_isClosingWindow)
        {
            CollapseDock(owner);
        }
    }

    public override void CloseWindow(IDockWindow window)
    {
        if (window.Layout == null)
        {
            return;
        }

        _isClosingWindow = true;
        try
        {
            foreach (var (_, dockable) in window.Layout.EnumerateDockables().ToList())
            {
                if (!IsPanel(dockable))
                {
                    CloseDockable(dockable);
                    continue;
                }

                // A freshly loaded layout may have already taken the panel out of this window
                if (!dockable.IsDescendantOf(window.Layout))
                {
                    continue;
                }

                HideDockable(dockable);
            }
        }
        finally
        {
            _isClosingWindow = false;
        }
    }

    private IRootDock AdoptLayout(IRootDock layout)
    {
        layout.Factory = this;
        MainLayout = layout;
        return layout;
    }

    private IDock? RecreatePanelDock(string dockId)
    {
        var (anchor, operation, proportion) = dockId switch
        {
            LogPaneId => (FindDockInLayout(DocumentsPaneId), DockOperation.Bottom, LogPaneProportion),
            ProjectTreePaneId => (FindDockInLayout(DocumentsAreaPaneId) ?? FindDockInLayout(DocumentsPaneId), DockOperation.Right, ProjectTreePaneProportion),
            CutsceneTimelinePaneId => (FindDockInLayout(DocumentsPaneId), DockOperation.Bottom, CutsceneTimelinePaneProportion),
            _ => (null, DockOperation.Fill, double.NaN)
        };
        if (anchor == null)
        {
            return null;
        }

        var paneDock = new DocumentDock
        {
            Id = dockId,
            VisibleDockables = CreateList<IDockable>()
        };
        SplitToDock(anchor, paneDock, operation);
        if (FindDockInLayout(paneDock) == null)
        {
            return null;
        }

        // Splitting gives both docks half of the anchor's space, restore the pane's default share of it instead
        var sharedProportion = anchor.Proportion + paneDock.Proportion;
        paneDock.Proportion = double.IsNaN(sharedProportion) ? proportion : sharedProportion * proportion;
        paneDock.CollapsedProportion = paneDock.Proportion;
        if (!double.IsNaN(sharedProportion))
        {
            anchor.Proportion = sharedProportion - paneDock.Proportion;
            anchor.CollapsedProportion = anchor.Proportion;
        }

        return paneDock;
    }

    private IDock? FindDockInLayout(IDockable? dock)
    {
        return dock is IDock candidate && MainLayout!.EnumerateDocks().Contains(candidate) ? candidate : null;
    }

    private IDock? FindDockInLayout(string id)
    {
        return MainLayout!.EnumerateDocks().FirstOrDefault(dock => dock.Id == id);
    }
}
