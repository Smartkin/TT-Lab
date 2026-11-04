using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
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
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.Views.Editors.Behaviour;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.Support;

// Behaviour graphs' editors of a test project shown in a window with their blueprints, and what the blueprint tests drive them with: clicks
// and drags by what the compositor got last, keys, menus, the canvas's containers, nodes, pins and their controls, the history's steps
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

    // A script of every kind of node and pin: a starter of two assigners, consts, a packet's data of an instance's float, a state of a child
    // behaviour with a completion, an if and an else body, a condition with a parameter, packed arguments, a tagged value of a const and one of
    // an instance's property, a hex word, references to an object, a collision surface and a particle system, and a state of an object slot
    public static string Everything()
    {
        return "[StartFrom(Idle)]\n" +
               "[Priority(1)]\n" +
               "behaviour COM_EVERYTHING {\n" +
               "   starter {\n" +
               "      assigner = {\n" +
               "         AssignType = ME;\n" +
               "      }\n" +
               "      assigner = {\n" +
               "         AssignType = GLOBAL_AGENT;\n" +
               "         RefListIndex = 3;\n" +
               "      }\n" +
               "   }\n" +
               "\n" +
               "   const SPEED = 2.5;\n" +
               "   const COUNT = 3;\n" +
               "\n" +
               "   packet ControlPacket_0 {\n" +
               "      data {\n" +
               "         MoveSpeed = InstanceFloat[2];\n" +
               "      }\n" +
               "   }\n" +
               "\n" +
               "   [ControlPacket(ControlPacket_0)]\n" +
               "   [Interrupting]\n" +
               "   state Idle(COM_LOOK) {\n" +
               "      completion {\n" +
               "         execute Walk;\n" +
               "      }\n" +
               "      if IsCollidable() > 0.5 {\n" +
               "         window = 0.2;\n" +
               "         DoAnimation({slotCount = 1, blendTimeGiven = true}, 0.2, SPEED, 0.0, 0.0, {slots1 = 255});\n" +
               "         NowMoveForwards(Prop(2));\n" +
               "         ModifyCounter({counter = 1}, 2, {id = any});\n" +
               "         TurnSenseOff(0x00000004);\n" +
               "         execute Walk;\n" +
               "      }\n" +
               "      else {\n" +
               "         restart = true;\n" +
               "         execute Idle;\n" +
               "      }\n" +
               "   }\n" +
               "\n" +
               "\n" +
               "   [UseObjectSlot(OnSpawn)]\n" +
               "   state Walk() {\n" +
               "      if CounterValue(COUNT) < 0.25 {\n" +
               "         DoParticle({system = 0}, {}, 1.0, 2.0, 3.0, 4.0);\n" +
               "         SetSurface({surface = 0});\n" +
               "         execute Idle;\n" +
               "      }\n" +
               "   }\n" +
               "}\n";
    }

    // A graph of the given size: commands spread over the states' bodies as evenly as they go (two bodies a state), a packet of its own for
    // each of the first states up to the packets' count, each state's first body going to the next state and its second back to the first.
    // The game's largest graph has 59 states, 173 commands and 28 packets, a median one 5 states, 6 commands and a packet
    public static string Sized(int states, int commands, int packets)
    {
        var script = new StringBuilder("behaviour COM_SIZED {\n");
        var names = new[] { "NextKey();", "ClearTrail();", "StopMoving();", "ClearFocus();", "ToggleState();", "ClearWobble();" };
        var command = 0;
        for (var i = 0; i < states; i++)
        {
            if (i < packets)
            {
                script.Append($"   packet ControlPacket_{i} {{\n      data {{\n         MoveSpeed = 1.5;\n      }}\n   }}\n\n");
                script.Append($"   [ControlPacket(ControlPacket_{i})]\n");
            }

            script.Append($"   state State_{i}() {{\n");
            for (var body = 0; body < 2; body++)
            {
                script.Append(body == 0 ? "      if IsCollidable() > 0.5 {\n" : "      else {\n");
                var count = commands / (states * 2) + ((i * 2 + body) < commands % (states * 2) ? 1 : 0);
                for (var c = 0; c < count; c++, command++)
                {
                    script.Append("         ").Append(names[command % names.Length]).Append('\n');
                }

                script.Append($"         execute State_{(body == 0 ? (i + 1) % states : 0)};\n      }}\n");
            }

            script.Append("   }\n");
            if (i < states - 1)
            {
                script.Append("\n\n");
            }
        }

        return script.Append("}\n").ToString();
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
    // left for when the UI thread is idle (Background priority, below Input: a blueprint's nodes the canvas doesn't show), which Render does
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

    // The editor in a window, its view once it's loaded and its canvas's nodes are laid out, every node's view made (the ones the canvas doesn't
    // show are made while the UI thread is idle). The app's look puts the Simple theme's controls over the tests' Fluent ones, as TT Lab's look
    // does: their templates differ (Simple's combo box has an arrow of its own taking presses, Fluent's hasn't)
    public BehaviourEditorView Show(BehaviourEditorViewModel editor, BehaviourEditorMode mode = BehaviourEditorMode.Both, int width = 1200, int height = 900,
        bool appLook = false)
    {
        var view = ShowFirstLayout(editor, mode, width, height, appLook);
        WaitFor(() => view.IsLoaded);
        WaitFor(() => Containers(view).Count() == editor.Blueprint!.Items.Count && Containers(view).All(container => container.Bounds.Height > 0));
        WaitFor(() => Nodes(view).All(node => node.IsMade));
        return view;
    }

    // The editor in a window as the window's first layout pass leaves it
    public BehaviourEditorView ShowFirstLayout(BehaviourEditorViewModel editor, BehaviourEditorMode mode, int width = 1200, int height = 900,
        bool appLook = false)
    {
        editor.Mode = mode;
        _window?.Close();
        _window = new Window { Content = new ContentControl { Content = editor }, Width = width, Height = height };
        if (appLook)
        {
            _window.Styles.Add(new Avalonia.Themes.Simple.SimpleTheme());
        }

        _window.Show();
        var view = _window.GetVisualDescendants().OfType<BehaviourEditorView>().Single();
        // A right click's menu opens as its button is let go of: the clicks of the tests come one after the other within any bounce window
        view.Blueprint.BounceWindow = TimeSpan.Zero;
        return view;
    }

    public static IEnumerable<ItemContainer> Containers(Visual view) => view.GetVisualDescendants().OfType<ItemContainer>();

    // The nodes on the canvas, their views made or not yet
    public static IEnumerable<LazyNode> Nodes(Visual view) => view.GetVisualDescendants().OfType<LazyNode>();

    // A node's made view, in the canvas or taken out of it (far from what the canvas shows)
    public static BlueprintNodeView ViewOf(Visual view, BlueprintNodeViewModel node) => Nodes(view).Single(lazy => lazy.Node == node).View!;

    // The wires Nodify draws
    public static HashSet<BlueprintWireViewModel> DrawnWires(Visual view) =>
        view.GetVisualDescendants().OfType<Connection>().Select(connection => (BlueprintWireViewModel)connection.DataContext!).ToHashSet();

    // The wires the canvas draws: the ones whose curves can reach what it shows or a quarter of the view past it
    public static HashSet<BlueprintWireViewModel> ReachableWires(BehaviourEditorView view)
    {
        var editor = view.Blueprint.Editor;
        var shown = new Rect(editor.ViewportLocation, editor.ViewportSize);
        var near = shown.Inflate(new Thickness(shown.Width / 4, shown.Height / 4));
        return ((BlueprintViewModel)view.Blueprint.DataContext!).Connections.Where(wire => BlueprintView.CanReach(wire, near)).ToHashSet();
    }

    public static ItemContainer ContainerOf(Visual view, object item) => Containers(view).Single(container => container.DataContext == item);

    // The first control of the kind (that the condition takes) in the item's container
    public static T Within<T>(Visual view, object item, Func<T, bool>? which = null) where T : Visual =>
        ContainerOf(view, item).GetVisualDescendants().OfType<T>().First(control => which?.Invoke(control) ?? true);

    public Point Middle(Visual control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;

    public void Click(Visual control, MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Render();
        ClickAt(Middle(control), button, modifiers);
    }

    // A click at a place of the window, the pointer moved there first like a mouse's: what it was over before (a tooltip it opened) doesn't
    // take the click
    public void ClickAt(Point place, MouseButton button = MouseButton.Left, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Render();
        Window.MouseMove(place, modifiers);
        Render();
        Window.MouseDown(place, button, modifiers);
        Window.MouseUp(place, button, modifiers);
        Render();
    }

    // A place of a node that picks it, no part of it: its title
    public Point NodePlace(Visual view, object node)
    {
        Render();
        var title = Within<TextBlock>(view, node, text => text.Name == "Title");
        return title.TranslatePoint(new Point(Math.Min(8, title.Bounds.Width / 2), title.Bounds.Height / 2), Window)!.Value;
    }

    // The connector of a pin where its node's view is made
    public static Connector ConnectorOf(Visual view, BlueprintPinViewModel pin) =>
        ContainerOf(view, pin.Node).GetVisualDescendants().OfType<Connector>().Single(connector => connector.DataContext == pin);

    // The editor of a pin's value where its node's view is made
    public static PinEditor EditorOf(Visual view, BlueprintPinViewModel pin) =>
        ContainerOf(view, pin.Node).GetVisualDescendants().OfType<PinEditor>().Single(editor => editor.Pin == pin);

    // Where a point of the canvas is in the window
    public Point WindowPointOf(BehaviourEditorView view, Point canvasPoint)
    {
        Render();
        var editor = view.Blueprint.Editor;
        var zoom = editor.ViewportZoom;
        var inEditor = new Point((canvasPoint.X - editor.ViewportLocation.X) * zoom, (canvasPoint.Y - editor.ViewportLocation.Y) * zoom);
        return editor.TranslatePoint(inEditor, Window)!.Value;
    }

    // A wire dragged out of a pin's connector and let go of at a place of the window, with the keys given held all along
    public void DragWire(Visual view, BlueprintPinViewModel pin, Point to, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Render();
        var from = Middle(ConnectorOf(view, pin));
        Window.MouseMove(from, modifiers);
        Render();
        Window.MouseDown(from, MouseButton.Left, modifiers);
        Window.MouseMove(from + (to - from) / 4, modifiers);
        Render();
        Window.MouseMove(to, modifiers);
        Render();
        Window.MouseUp(to, MouseButton.Left, modifiers);
        Render();
    }

    // A point of the window where a click hits the wire, not a node over it (the wires go under the nodes): along its curve from its middle
    public Point WirePoint(Visual view, BlueprintWireViewModel wire)
    {
        Render();
        var connection = view.GetVisualDescendants().OfType<Connection>().Single(control => control.DataContext == wire);
        var shape = connection.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Shape>().First();
        var geometry = shape.RenderedGeometry ?? throw new InvalidOperationException($"{wire} isn't drawn");
        for (var i = 0; i <= 18; i++)
        {
            var fraction = 0.5 + (i % 2 == 0 ? 1 : -1) * (i / 2) * 0.05;
            if (geometry.TryGetPointAtDistance(geometry.ContourLength * fraction, out var point) && shape.TranslatePoint(point, Window) is { } at &&
                Window.InputHitTest(at) is Visual hit && (hit == connection || connection.IsVisualAncestorOf(hit)))
            {
                return at;
            }
        }

        throw new InvalidOperationException($"No point of {wire} hits it");
    }

    // A place of the canvas with room below and right of it, away from the nodes, frames, notes and the minimap, in the window
    public Point EmptyPlace(BehaviourEditorView view, double width = 40, double height = 40)
    {
        Render();
        var taken = Containers(view).Select(container => WindowBounds(container).Inflate(16)).Append(WindowBounds(view.Blueprint.Minimap).Inflate(16)).ToList();
        var canvas = WindowBounds(view.Blueprint.Editor).Deflate(24);
        for (var y = canvas.Top; y + height < canvas.Bottom; y += 20)
        {
            for (var x = canvas.Left; x + width < canvas.Right; x += 20)
            {
                var room = new Rect(x, y, width, height);
                if (!taken.Any(rect => rect.Intersects(room)))
                {
                    return room.TopLeft;
                }
            }
        }

        throw new InvalidOperationException("The canvas has no empty place");
    }

    public Rect WindowBounds(Visual control)
    {
        var corner = control.TranslatePoint(default, Window)!.Value;
        var far = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), Window)!.Value;
        return new Rect(corner, far);
    }

    // What the canvas shows moved to an area of it, a little in
    public static void ShowArea(BehaviourEditorView view, Rect area)
    {
        view.Blueprint.Editor.ViewportLocation = new Point(area.X - 32, area.Y - 32);
        Render();
    }

    // The menu right clicking at the place opens, the one open before closed first
    public ContextMenu RightClickAt(BehaviourEditorView view, Point place)
    {
        var before = view.Blueprint.Menu;
        before?.Close();
        ClickAt(place, MouseButton.Right);
        var menu = view.Blueprint.Menu;
        Assert.True(menu != null && menu != before, $"Right clicking at {place} opened no menu");
        return menu!;
    }

    public ContextMenu RightClick(BehaviourEditorView view, Visual control) => RightClickAt(view, Middle(control));

    public static MenuItem ItemOf(ContextMenu menu, params string[] path)
    {
        var items = menu.ItemsSource!.Cast<object>().ToList();
        MenuItem? item = null;
        foreach (var header in path)
        {
            item = items.OfType<MenuItem>().FirstOrDefault(candidate => candidate.Header as string == header);
            Assert.True(item != null, $"The menu has no {header}: {string.Join(", ", items.OfType<MenuItem>().Select(candidate => candidate.Header))}");
            items = item!.ItemsSource?.Cast<object>().ToList() ?? [];
        }

        return item!;
    }

    public static void Choose(ContextMenu menu, params string[] path)
    {
        var item = ItemOf(menu, path);
        Assert.True(item.IsEnabled, $"{item.Header} is disabled: {ToolTip.GetTip(item)}");
        menu.Close();
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Render();
    }

    // A key pressed in the window, which goes to what has the focus
    public void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var physical = key switch
        {
            Key.Enter => PhysicalKey.Enter,
            Key.Escape => PhysicalKey.Escape,
            Key.Z => PhysicalKey.Z,
            Key.Y => PhysicalKey.Y,
            Key.Space => PhysicalKey.Space,
            Key.Tab => PhysicalKey.Tab,
            Key.F12 => PhysicalKey.F12,
            Key.Delete => PhysicalKey.Delete,
            Key.F2 => PhysicalKey.F2,
            Key.Home => PhysicalKey.Home,
            Key.Back => PhysicalKey.Backspace,
            Key.D => PhysicalKey.D,
            Key.Down => PhysicalKey.ArrowDown,
            Key.Up => PhysicalKey.ArrowUp,
            Key.A => PhysicalKey.A,
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        Window.KeyPress(key, modifiers, physical, null);
        Render();
    }

    // Text typed a character at a time into what has the focus
    public void TypeKeys(string text)
    {
        foreach (var character in text)
        {
            Window.KeyTextInput(character.ToString());
        }

        Render();
    }

    // Pressed on the control, moved in two steps (past Nodify's threshold) and let go of the given way from where it started
    public void Drag(Visual control, Vector by, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Render();
        var start = Middle(control);
        Drag(start, start + by, modifiers);
    }

    public void Drag(Point from, Point to, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.MouseMove(from, modifiers);
        Render();
        Window.MouseDown(from, MouseButton.Left, modifiers);
        Window.MouseMove(from + (to - from) / 4, modifiers);
        Window.MouseMove(to, modifiers);
        Window.MouseUp(to, MouseButton.Left, modifiers);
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
