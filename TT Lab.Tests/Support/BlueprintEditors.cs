using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nodify;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Blueprints;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.Views.Editors.Behaviour;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.Support;

// Behaviour graphs' editors of a test project shown in a window with their blueprints, and what the blueprint tests drive them with: clicks
// and drags by what the compositor got last, the canvas's containers and their controls, the history's steps
internal sealed class BlueprintEditors : IDisposable
{
    private readonly string _mode = Preferences.GetPreference<string>(UiPreferences.BehaviourEditorMode);
    private readonly double _split = Preferences.GetPreference<double>(UiPreferences.BehaviourEditorSplit);
    private UInt32 _nextId = 0x11;
    private Window? _window;

    public BlueprintEditors(bool legacy = true)
    {
        Project = new TestProject(legacy);
    }

    public TestProject Project { get; }

    public Window Window => _window ?? throw new InvalidOperationException("No editor is shown");

    public void Dispose()
    {
        _window?.Close();
        Preferences.SetPreference(UiPreferences.BehaviourEditorMode, _mode);
        Preferences.SetPreference(UiPreferences.BehaviourEditorSplit, _split);
        Project.Dispose();
    }

    // A guard's script: a start state of a child behaviour, a packet two states share and comments above it, a body of values and a jump to its
    // own state, a state running an object slot with five commands, and one that ends the behaviour
    public static string Guard()
    {
        var packet = AgentLabFormat.Text(AgentLabFormat.NewControlPacket("ControlPacket_0"), "   ", "   ", "\n");
        return "[StartFrom(Idle)]\n" +
               "behaviour COM_GUARD {\n" +
               packet +
               "\n" +
               "   // Waits for the player\n" +
               "   // to come close\n" +
               "   [ControlPacket(ControlPacket_0)]\n" +
               "   state Idle(COM_LOOK) {\n" +
               "      if IsCollidable() > 0.5 {\n" +
               "         window = 0.2;\n" +
               "         weight = 2.0;\n" +
               "         NextKey();\n" +
               "         execute Walk;\n" +
               "      }\n" +
               "      else {\n" +
               "         restart = true;\n" +
               "         execute Idle;\n" +
               "      }\n" +
               "   }\n" +
               "\n" +
               "\n" +
               "   [ControlPacket(ControlPacket_0)]\n" +
               "   [UseObjectSlot(OnSpawn)]\n" +
               "   [Interrupting]\n" +
               "   state Walk() {\n" +
               "      completion {\n" +
               "         ClearTrail();\n" +
               "         NextKey();\n" +
               "         ClearWobble();\n" +
               "         ToggleState();\n" +
               "         StopMoving();\n" +
               "         execute Done;\n" +
               "      }\n" +
               "   }\n" +
               "\n" +
               "\n" +
               "   state Done() {\n" +
               "   }\n" +
               "}\n";
    }

    // A graph of 59 states by default, the largest of the game's: each with two bodies of three commands, chained to the next and back to the
    // first
    public static string Largest(int states = 59)
    {
        var script = new StringBuilder("behaviour COM_LARGEST {\n");
        for (var i = 0; i < states; i++)
        {
            script.Append($"   state State_{i}() {{\n");
            script.Append("      if IsCollidable() > 0.5 {\n         NextKey();\n         ClearTrail();\n         StopMoving();\n");
            script.Append($"         execute State_{(i + 1) % states};\n      }}\n");
            script.Append("      else {\n         ClearFocus();\n         ToggleState();\n         ClearWobble();\n         execute State_0;\n      }\n");
            script.Append("   }\n");
            if (i < states - 1)
            {
                script.Append("\n\n");
            }
        }

        return script.Append("}\n").ToString();
    }

    // Clicks and hit tests go by what the compositor got last (see PrefabDragAndSearchTests)
    public static void Render()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    // Until the view is loaded, which activates it, then its first frame: each time the jobs a frame waits for and a render, never the work
    // left for when the UI thread is idle (Background priority, below Input: a blueprint's cards the canvas doesn't show), which Render does
    public static void RenderFirstFrame(Control view)
    {
        var watch = Stopwatch.StartNew();
        while (!view.IsLoaded)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "The view never loaded");
            RenderBeforeIdleWork();
        }

        RenderBeforeIdleWork();
    }

    private static void RenderBeforeIdleWork()
    {
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
    }

    public static void WaitFor(Func<bool> condition, string what = "It never happened")
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), what);
            Render();
            Thread.Sleep(10);
        }
    }

    public BehaviourGraph AddGraph(string name, string script, BlueprintLayout? layout = null, Package? package = null)
    {
        var graph = Project.Add(new BehaviourGraph(), name, _nextId++, package ?? Project.Project.Ps2Package);
        graph.SetData(new BehaviourGraphData(graph) { Graph = script, Blueprint = layout });
        return graph;
    }

    // A new graph's document and its editor in the side pane
    public (DocumentViewModel Document, BehaviourEditorViewModel Editor) Open(string script, BlueprintLayout? layout = null) =>
        Open(AddGraph($"COM_GRAPH_{_nextId}", script, layout));

    // Its data loaded first, as a tab loads it before making its document
    public (DocumentViewModel Document, BehaviourEditorViewModel Editor) Open(IAsset graph)
    {
        graph.GetData<AbstractAssetData>();
        var document = new DocumentViewModel(graph);
        document.Initialize();
        return (document, Assert.IsType<BehaviourEditorViewModel>(Assert.Single(document.SideEditors)));
    }

    // The editor in a window, its view once it's loaded and its canvas's cards are laid out, every card's view made (the ones the canvas doesn't
    // show are made while the UI thread is idle)
    public BehaviourEditorView Show(BehaviourEditorViewModel editor, BehaviourEditorMode mode = BehaviourEditorMode.Both, int width = 1200, int height = 900)
    {
        var view = ShowFirstLayout(editor, mode, width, height);
        WaitFor(() => view.IsLoaded);
        WaitFor(() => Containers(view).Count() == editor.Blueprint!.Items.Count && Containers(view).All(container => container.Bounds.Height > 0));
        WaitFor(() => Cards(view).All(card => card.IsMade));
        return view;
    }

    // The editor in a window as the window's first layout pass leaves it
    public BehaviourEditorView ShowFirstLayout(BehaviourEditorViewModel editor, BehaviourEditorMode mode, int width = 1200, int height = 900)
    {
        editor.Mode = mode;
        _window?.Close();
        _window = new Window { Content = new ContentControl { Content = editor }, Width = width, Height = height };
        _window.Show();
        return _window.GetVisualDescendants().OfType<BehaviourEditorView>().Single();
    }

    public static IEnumerable<ItemContainer> Containers(Visual view) => view.GetVisualDescendants().OfType<ItemContainer>();

    // The cards on the canvas, their views made or not yet
    public static IEnumerable<LazyCard> Cards(Visual view) => view.GetVisualDescendants().OfType<LazyCard>();

    public static ItemContainer ContainerOf(Visual view, object item) => Containers(view).Single(container => container.DataContext == item);

    // The first control of the kind (that the condition takes) in the item's container
    public static T Within<T>(Visual view, object item, Func<T, bool>? which = null) where T : Visual =>
        ContainerOf(view, item).GetVisualDescendants().OfType<T>().First(control => which?.Invoke(control) ?? true);

    public Point Middle(Visual control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;

    public void Click(Visual control, MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Render();
        var place = Middle(control);
        Window.MouseDown(place, button, modifiers);
        Window.MouseUp(place, button, modifiers);
        Render();
    }

    // Two clicks in a row at the control's middle, a double click to the gestures
    public void DoubleClick(Visual control)
    {
        Render();
        var place = Middle(control);
        Window.MouseDown(place, MouseButton.Left);
        Window.MouseUp(place, MouseButton.Left);
        Render();
        Window.MouseDown(place, MouseButton.Left);
        Window.MouseUp(place, MouseButton.Left);
        Render();
    }

    // A click on a control of a popup (a flyout's), through the top level it's in
    public static void ClickIn(Control control)
    {
        Render();
        var root = TopLevel.GetTopLevel(control) ?? throw new InvalidOperationException($"{control} isn't shown");
        var place = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
        root.MouseDown(place, MouseButton.Left);
        root.MouseUp(place, MouseButton.Left);
        Render();
    }

    // Pressed on the control, moved in two steps (past Nodify's threshold) and let go of the given way from where it started
    public void Drag(Visual control, Vector by)
    {
        Render();
        var start = Middle(control);
        Drag(start, start + by);
    }

    public void Drag(Point from, Point to)
    {
        Window.MouseDown(from, MouseButton.Left);
        Window.MouseMove(from + (to - from) / 4);
        Window.MouseMove(to);
        Window.MouseUp(to, MouseButton.Left);
        Render();
    }

    public static int Steps(UndoHistory history)
    {
        var steps = 0;
        for (var entry = history.Current; entry != history.Root; entry = entry.Parent!)
        {
            steps++;
        }

        return steps;
    }

    // What typing in the code editor sets: the script's node, a step of the history that typing on goes on changing
    public static void Type(DocumentViewModel document, string text) => document.PropertyGraph.Find("Root.AssetData.Graph")!.SetValue(text);
}
