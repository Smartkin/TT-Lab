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
using TT_Lab.Views.Editors.Behaviour;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Tests.Support;

// Behaviour graphs' editors of a test project shown in a window with their blueprints, and what the blueprint tests drive them with: clicks
// and drags by what the compositor got last (at a character of a card's text too), keys, menus, the canvas's containers and their controls,
// the history's steps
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

    // Where a click puts the caret before a character of a text (one past its last for its end): just right of where the character starts
    public Point CaretPlace(TextBlock text, int index)
    {
        Render();
        var at = text.TextLayout.HitTestTextPosition(index);
        return text.TranslatePoint(new Point(at.X + 1 + text.Padding.Left, at.Center.Y + text.Padding.Top), Window)!.Value;
    }

    // A place of a card that picks it, no part of it: its top padding
    public Point CardPlace(Visual view, object card)
    {
        Render();
        var border = Within<Border>(view, card, border => border.Name == "Card");
        return border.TranslatePoint(new Point(border.Bounds.Width / 2, 4), Window)!.Value;
    }

    // A place of the canvas below the cards, away from the minimap
    public Point CanvasPlace(BehaviourEditorView view)
    {
        Render();
        var canvas = view.Blueprint.Editor;
        return canvas.TranslatePoint(new Point(40, canvas.Bounds.Height - 40), Window)!.Value;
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
    public void Drag(Visual control, Vector by)
    {
        Render();
        var start = Middle(control);
        Drag(start, start + by);
    }

    public void Drag(Point from, Point to)
    {
        Window.MouseMove(from);
        Render();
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
