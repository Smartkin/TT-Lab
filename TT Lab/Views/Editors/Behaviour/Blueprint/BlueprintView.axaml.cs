using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nodify;
using Nodify.Compatibility;
using TT_Lab.Blueprints;
using TT_Lab.Controls;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// A behaviour graph's blueprint of nodes on Nodify's canvas over its grid: pan and zoom, pick and drag nodes, frames and notes (snapped to
/// the grid unless Ctrl is held or snapping is off), wire pins by dragging, a value typed into a pin, the searchable lists and the context
/// menus of what's right clicked
/// </summary>
internal partial class BlueprintView : UserControl
{
    // How long the nodes made while the UI thread is idle take at a time, the frame after it measuring them
    private static readonly TimeSpan IdleMaking = TimeSpan.FromMilliseconds(4);
    // Zoomed out further, a node's text is too small to read: the nodes coming into view are left to the idle making, drawn as boxes until
    // then (made at once, every node of a large graph framed whole took seconds)
    private const double LeastMakingZoom = 0.3;
    private const double HomeMargin = 32;
    // How far a wire's curve can leave the box of its ends: sideways by up to half their distance across, at least 100 (Nodify's
    // Connection.GetBezierControlPoints), with its arrow and stroke a little more every way
    private const double WireReach = 100;
    private const double WireMargin = 32;
    private static readonly PropertyInfo? CaptureWithin = typeof(NodifyEditor).GetProperty(nameof(NodifyEditor.IsMouseCaptureWithin));

    // The nodes whose views aren't made yet (LazyNode)
    private readonly List<LazyNode> _unmade = [];
    // The canvas's wires Nodify draws: the ones whose curves can reach what it shows or a quarter of the view past it, the others once the
    // view comes near them. Nodify makes a control of every wire it's given, which took most of a large graph's opening
    private readonly ObservableCollection<BlueprintWireViewModel> _shownWires = [];
    private readonly HashSet<BlueprintWireViewModel> _shown = [];
    private BlueprintViewModel? _canvas;
    private bool _makingLater;
    // The canvas opened on its home (the behaviour's node and the state it starts in) once it got its size
    private bool _homeShown;
    // The right or middle button held down on the canvas: a pan once it moves past Nodify's threshold, else a click
    private PanGesture? _pan;

    static BlueprintView()
    {
        // Ctrl and a drag picks a wired pin's wires up: Nodify starts and ends a wire on the left button without keys alone
        EditorGestures.Mappings.Connector.Connect.Value = new AnyGesture(new MouseGesture(MouseAction.LeftClick),
            new MouseGesture(MouseAction.LeftClick, KeyModifiers.Control));
    }

    public BlueprintView()
    {
        InitializeComponent();
        Editor.Connections = _shownWires;
        Editor.ViewportUpdated += (_, _) =>
        {
            ShowHomeFirst();
            MakeShownNodes();
            ShowWires();
        };
        // Wires' ends move with their nodes, which a layout pass places (a node moved, made or shown anew)
        Editor.LayoutUpdated += (_, _) => ShowWires();
        // The wires go under the nodes: drawn over them (where Nodify's template puts them, its theme's style meaning to put them under
        // doesn't reach the part, nor does a style of ours) they crossed headers and pins and took the presses meant for the pins under them
        Editor.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<Control>("PART_ConnectionsHost") is { } wires)
            {
                wires.ZIndex = -1;
            }
        };
        Minimap.Zoom += (zoom, at) => Editor.ZoomAtPosition(zoom, at);
        // The canvas's keys (Fit, Home, F2, Delete, Ctrl+D) reach it once a click anywhere in it gave it the focus. They're no key bindings:
        // Avalonia hands those a key before the focused element, and Delete, F2 and Home typed into a name or a value took nodes out
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, true);
        Editor.PointerCaptureLost += (_, _) => _pan?.GiveUp();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
        // Ctrl pressed or let go of during a drag switches its snapping, the key or the pointer's next move telling
        AddHandler(KeyDownEvent, (_, e) => SnapForCtrl(e, true), RoutingStrategies.Tunnel, true);
        AddHandler(KeyUpEvent, (_, e) => SnapForCtrl(e, false), RoutingStrategies.Tunnel, true);
        // A wire's drag ended, made or given up on: the pins shown as they are
        Editor.AddHandler(Connector.PendingConnectionCompletedEvent, (_, _) => _canvas?.EndWire(), RoutingStrategies.Bubble, true);
        ChoicesPopup.Opened += (_, _) => Dispatcher.UIThread.Post(ChoicesList.FocusSearch, DispatcherPriority.Loaded);
        ChoicesPopup.Closed += (_, _) => _canvas?.CloseChoices();
        // Delete takes the focused node's container out of the tree, which drops the focus: the next key went nowhere
        FocusKeeper.KeepFocusIn(this);
    }

    // The context menu open last, which the tests click through
    internal ContextMenu? Menu { get; private set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_canvas != null)
        {
            _canvas.FitRequested -= OnFitRequested;
            _canvas.HomeRequested -= OnHomeRequested;
            _canvas.MenuRequested -= OnMenuRequested;
            _canvas.PropertyChanged -= OnCanvasChanged;
            _canvas.Connections.CollectionChanged -= OnWiresChanged;
        }

        _canvas = DataContext as BlueprintViewModel;
        _homeShown = false;
        if (_canvas != null)
        {
            _canvas.FitRequested += OnFitRequested;
            _canvas.HomeRequested += OnHomeRequested;
            _canvas.MenuRequested += OnMenuRequested;
            _canvas.PropertyChanged += OnCanvasChanged;
            _canvas.Connections.CollectionChanged += OnWiresChanged;
        }

        ShowWires();
        ShowChoices();
    }

    private void OnWiresChanged(object? sender, NotifyCollectionChangedEventArgs e) => ShowWires();

    // The wires whose curves can reach what the canvas shows, the ones that can't any more taken out; none until the canvas is laid out
    private void ShowWires()
    {
        if (_canvas == null || ShownArea() is not { } shown)
        {
            _shownWires.Clear();
            _shown.Clear();
            return;
        }

        // Most layout passes change nothing of them: the wires are only gone over then
        var near = shown.Inflate(new Thickness(shown.Width / 4, shown.Height / 4));
        var reaching = 0;
        foreach (var wire in _canvas.Connections)
        {
            var reaches = CanReach(wire, near);
            if (reaches != _shown.Contains(wire))
            {
                reaching = -1;
                break;
            }

            reaching += reaches ? 1 : 0;
        }

        if (reaching == _shown.Count)
        {
            return;
        }

        var wanted = _canvas.Connections.Where(wire => CanReach(wire, near)).ToHashSet();
        for (var i = _shownWires.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(_shownWires[i]))
            {
                _shown.Remove(_shownWires[i]);
                _shownWires.RemoveAt(i);
            }
        }

        foreach (var wire in _canvas.Connections)
        {
            if (wanted.Contains(wire) && _shown.Add(wire))
            {
                _shownWires.Add(wire);
            }
        }
    }

    // Whether the wire's curve can reach the area: the box of its ends, wider by how far the curve can leave them
    internal static bool CanReach(BlueprintWireViewModel wire, Rect area)
    {
        var from = wire.From.Anchor;
        var to = wire.To.Anchor;
        var across = Math.Max(WireReach, Math.Abs(to.X - from.X) / 2) + WireMargin;
        var box = new Rect(Math.Min(from.X, to.X) - across, Math.Min(from.Y, to.Y) - WireMargin, Math.Abs(to.X - from.X) + 2 * across,
            Math.Abs(to.Y - from.Y) + 2 * WireMargin);
        return box.Intersects(area);
    }

    /// <summary>
    /// A node whose view isn't made: made now when the canvas shows it, else once the UI thread is idle
    /// </summary>
    internal void Track(LazyNode node)
    {
        if (node.IsMade)
        {
            return;
        }

        if (!_unmade.Contains(node))
        {
            _unmade.Add(node);
        }

        if (Editor.ViewportZoom >= LeastMakingZoom && ShownArea() is { } shown && node.Node is { } model && model.Bounds.Intersects(shown))
        {
            node.Make();
            return;
        }

        MakeLater();
    }

    internal void Forget(LazyNode node) => _unmade.Remove(node);

    // The first time the canvas has its size it shows its home at its top left, a little in: the nodes the graph places above and left of
    // the behaviour's node otherwise hid what it starts with
    private void ShowHomeFirst()
    {
        if (_homeShown || HomeArea() is not { } home || Editor.ViewportSize.Width <= 0 || Editor.ViewportSize.Height <= 0)
        {
            return;
        }

        _homeShown = true;
        Editor.ViewportLocation = new Point(home.X - HomeMargin, home.Y - HomeMargin);
    }

    // The behaviour's node and the state it starts in where they both fit in the canvas's view, else the behaviour's node
    private Rect? HomeArea()
    {
        if (_canvas?.Home() is not var (behaviour, start))
        {
            return null;
        }

        var both = start is { } state ? behaviour.Union(state) : behaviour;
        var room = Editor.ViewportSize;
        return both.Width + 2 * HomeMargin <= room.Width && both.Height + 2 * HomeMargin <= room.Height ? both : behaviour;
    }

    private void OnHomeRequested()
    {
        if (HomeArea() is { } home)
        {
            Editor.BringIntoView(home.Inflate(HomeMargin));
        }
    }

    // What the canvas shows, in its own coordinates: none until it's laid out
    private Rect? ShownArea()
    {
        var size = Editor.ViewportSize;
        return size.Width > 0 && size.Height > 0 ? new Rect(Editor.ViewportLocation, size) : null;
    }

    // The nodes coming into what the canvas shows are made right away: told while the canvas is laid out, they're laid out in the same pass
    private void MakeShownNodes()
    {
        if (_unmade.Count == 0 || Editor.ViewportZoom < LeastMakingZoom || ShownArea() is not { } shown)
        {
            return;
        }

        foreach (var node in _unmade.ToList())
        {
            if (node.Node is { } model && model.Bounds.Intersects(shown))
            {
                node.Make();
            }
        }
    }

    private void MakeLater()
    {
        if (_makingLater || _unmade.Count == 0)
        {
            return;
        }

        _makingLater = true;
        Dispatcher.UIThread.Post(MakeIdleNodes, DispatcherPriority.Background);
    }

    // The nodes nearest to what the canvas shows first, a few at a time, so the frames in between stay short. One without its node yet is
    // tracked again once it has it
    private void MakeIdleNodes()
    {
        _makingLater = false;
        if (VisualRoot == null)
        {
            return;
        }

        _unmade.RemoveAll(node => node.Node == null);
        var middle = ShownArea()?.Center ?? default;
        var watch = Stopwatch.StartNew();
        while (_unmade.Count > 0)
        {
            var nearest = _unmade.MinBy(node => DistanceSquared(node.Node!.Bounds.Center, middle))!;
            nearest.Make();
            _unmade.Remove(nearest);
            if (watch.Elapsed >= IdleMaking)
            {
                break;
            }
        }

        MakeLater();
    }

    private static double DistanceSquared(Point from, Point to) => (from.X - to.X) * (from.X - to.X) + (from.Y - to.Y) * (from.Y - to.Y);

    private void OnFitRequested() => Editor.FitToScreen();

    private void OnCanvasChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BlueprintViewModel.Choices))
        {
            ShowChoices();
        }
    }

    // The searchable list the canvas opened: under its pin's box, else at its place of the canvas (the view's middle without one)
    private void ShowChoices()
    {
        if (_canvas?.Choices is not { } choices)
        {
            ChoicesPopup.IsOpen = false;
            ChoicesList.DataContext = null;
            return;
        }

        ChoicesList.DataContext = choices;
        if (choices.Pin is { } pin && PinEditorOf(pin) is { } editor)
        {
            ChoicesPopup.PlacementTarget = editor;
            ChoicesPopup.Placement = PlacementMode.BottomEdgeAlignedLeft;
        }
        else
        {
            var zoom = Editor.ViewportZoom;
            var at = choices.Place is { } place
                ? new Point((place.X - Editor.ViewportLocation.X) * zoom, (place.Y - Editor.ViewportLocation.Y) * zoom)
                : new Point(Editor.Bounds.Width / 2, Editor.Bounds.Height / 2);
            ChoicesPopup.PlacementTarget = Editor;
            ChoicesPopup.Placement = PlacementMode.AnchorAndGravity;
            ChoicesPopup.PlacementAnchor = PopupAnchor.TopLeft;
            ChoicesPopup.PlacementGravity = PopupGravity.BottomRight;
            ChoicesPopup.PlacementRect = new Rect(at, new Size(1, 1));
        }

        ChoicesPopup.IsOpen = true;
    }

    // The pin's editor where its node's view is made
    internal PinEditor? PinEditorOf(BlueprintPinViewModel pin)
    {
        return Editor.ContainerFromItem(pin.Node) is Control container
            ? container.GetVisualDescendants().OfType<PinEditor>().FirstOrDefault(editor => editor.Pin == pin)
            : null;
    }

    private void SnapForCtrl(KeyEventArgs e, bool pressed)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            SnapDrags(pressed);
        }
    }

    // Dragged nodes, frames and notes snap to the grid but with Ctrl held or snapping off
    private void SnapDrags(bool ctrl)
    {
        var cell = _canvas is { Snaps: true } && !ctrl ? (uint)BlueprintMetrics.GridSize : 1u;
        if (Editor.GridCellSize != cell)
        {
            Editor.SnapTo(cell);
        }
    }

    // A press outside what's being typed ends the typing (its box loses the focus) and gives the canvas the focus; one starting a drag
    // snaps it to the grid but with Ctrl held. The right or middle button alone is the canvas's wherever on it it's pressed (StartPan)
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        ForgetStaleCapture(point.Properties);
        // A gesture given up waited for its button's release, which may never come: a press starts afresh
        if (_pan is { IsGivenUp: true })
        {
            _pan = null;
        }

        if (_canvas != null)
        {
            _canvas.PressModifiers = e.KeyModifiers;
            SnapDrags(e.KeyModifiers.HasFlag(KeyModifiers.Control));
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        // A box or a choice pressed with the left button takes the focus itself; the canvas's own press (a pan or a right click) leaves it
        // only where it's pressed in what has it
        if (StartPan(e, point.Properties, focused) ? IsWithin(e.Source, focused) : IsTyping(e.Source))
        {
            return;
        }

        if (!IsKeyboardFocusWithin || IsTyping(focused))
        {
            Focus();
        }
    }

    // A press of the right or middle button alone anywhere on the canvas (the empty canvas, a node, a pin, a pin's editor, a wire, a frame, a
    // note) pans it once it moves past Nodify's threshold, else it's a click, the right button's opening a menu (OnPointerReleased): the way
    // Unreal's graphs pan. Taken before what's pressed gets it: Nodify pans only from the empty canvas (its item containers, connectors and
    // wires take their presses, a text box takes the press and opens its own menu as it's let go), so whether a drag panned depended on where
    // it started. The canvas holds the pointer, so the wheel still zooms during a pan and Nodify's own pan never starts
    private bool StartPan(PointerPressedEventArgs e, PointerPointProperties properties, IInputElement? focused)
    {
        var button = properties.PointerUpdateKind switch
        {
            PointerUpdateKind.RightButtonPressed => MouseButton.Right,
            PointerUpdateKind.MiddleButtonPressed => MouseButton.Middle,
            _ => MouseButton.None
        };
        if (_canvas == null || button == MouseButton.None || e.Handled || ButtonsHeld(properties) != 1 || e.Source is not Visual source ||
            (source != Editor && !Editor.IsVisualAncestorOf(source)))
        {
            return false;
        }

        _pan = new PanGesture(e.Pointer, button, e.GetPosition(this), source, focused is TextBox box && IsWithin(source, box) ? box : null);
        e.Pointer.Capture(Editor);
        e.Handled = true;
        return true;
    }

    // A pan's moves are its own while the canvas holds the pointer; once it lost it they go to what they're over
    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        SnapDrags(e.KeyModifiers.HasFlag(KeyModifiers.Control));
        if (_pan is not { IsGivenUp: false } pan || e.Pointer != pan.Pointer)
        {
            return;
        }

        e.Handled = true;
        var at = e.GetPosition(this);
        if (pan.MovesBy(at) is { } moved)
        {
            Editor.ViewportLocation -= moved / Editor.ViewportZoom;
        }
    }

    // The right or middle button let go of: a pan ends, a click of the right opens the menu of what it's on (the pin, body's head, row, node,
    // wire, frame, note or the canvas, picking a node, frame or note that isn't, as Nodify's containers did), a text box being typed in its own
    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pan is not { } pan || e.Pointer != pan.Pointer || e.InitialPressMouseButton != pan.Button)
        {
            return;
        }

        _pan = null;
        e.Handled = true;
        if (pan.IsPanning || pan.IsGivenUp || pan.Button != MouseButton.Right || _canvas == null)
        {
            return;
        }

        if (pan.TypedIn is { } box)
        {
            box.RaiseEvent(new ContextRequestedEventArgs(e));
            return;
        }

        var target = TargetOf(pan.Source);
        _canvas.PickForMenu(target);
        OpenMenu(_canvas.MenuFor(target, Editor.GetLocationInsideEditor(e.GetPosition(Editor), Editor)), pan.Source as Control ?? Editor);
    }

    // Nodify's editor keeps the press's capture to itself while one of its parts holds the pointer (IsMouseCaptureWithin), which only that
    // part sets back as it lets go: a wire or connector an edit took out of the canvas during its press or drag (Alt and a click, a command
    // made loose or moved by its output) never does, and the editor took no press of its own again (no rubber band) until a node's press set
    // it back. A press of the first button held starts a gesture, nothing of Nodify's holds the pointer then. The setter is internal: recheck
    // it after updating Nodify
    private void ForgetStaleCapture(PointerPointProperties properties)
    {
        if (ButtonsHeld(properties) == 1 && Editor.IsMouseCaptureWithin)
        {
            CaptureWithin?.SetValue(Editor, false);
        }
    }

    private static int ButtonsHeld(PointerPointProperties properties)
    {
        return (properties.IsLeftButtonPressed ? 1 : 0) + (properties.IsRightButtonPressed ? 1 : 0) + (properties.IsMiddleButtonPressed ? 1 : 0) +
               (properties.IsXButton1Pressed ? 1 : 0) + (properties.IsXButton2Pressed ? 1 : 0);
    }

    private static bool IsWithin(object? element, IInputElement? container)
    {
        return element is Visual visual && container is Visual outer && (visual == outer || outer.IsVisualAncestorOf(visual));
    }

    // What a menu is of: the pin, body's head, row, node, wire, frame or note the element is part of, none for the canvas
    private object? TargetOf(Visual element)
    {
        for (var visual = element; visual != null && visual != Editor; visual = visual.GetVisualParent())
        {
            if (visual is StyledElement { DataContext: BlueprintPinViewModel or BlueprintRowViewModel or BlueprintItemViewModel or BlueprintWireViewModel } styled)
            {
                return styled.DataContext;
            }
        }

        return null;
    }

    private void OpenMenu(IReadOnlyList<BlueprintMenuItem?> entries, Control anchor)
    {
        var menu = new ContextMenu { ItemsSource = MenuItems(entries) };
        Menu = menu;
        menu.Open(anchor);
    }

    // What a wire let go of over nothing offers, at the pointer
    private void OnMenuRequested(IReadOnlyList<BlueprintMenuItem?> entries) => OpenMenu(entries, Editor);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_canvas == null || e.Handled || IsTyping(e.Source))
        {
            return;
        }

        // The menu key: the menu of the one item picked, else the canvas's at the view's middle
        if (TopLevel.GetTopLevel(this)?.PlatformSettings?.HotkeyConfiguration.OpenContextMenu.Exists(gesture => gesture.Matches(e)) == true)
        {
            var picked = _canvas.Items.Where(item => item.IsSelected).ToList();
            var target = picked.Count == 1 ? picked[0] : null;
            var middle = Editor.ViewportLocation + new Point(Editor.ViewportSize.Width / 2, Editor.ViewportSize.Height / 2);
            OpenMenu(_canvas.MenuFor(target, middle), target != null && Editor.ContainerFromItem(target) is Control container ? container : Editor);
            e.Handled = true;
            return;
        }

        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            e.Handled = _canvas.Escape();
            return;
        }

        var command = (e.Key, e.KeyModifiers) switch
        {
            (Key.D0 or Key.NumPad0, KeyModifiers.Control) => _canvas.FitCommand,
            (Key.Home, KeyModifiers.None) => _canvas.HomeCommand,
            (Key.F2, KeyModifiers.None) => _canvas.RenameCommand,
            (Key.Delete, KeyModifiers.None) => _canvas.DeleteCommand,
            (Key.D, KeyModifiers.Control) => _canvas.DuplicateCommand,
            _ => null
        };
        if (command == null)
        {
            return;
        }

        command.Execute().Subscribe();
        e.Handled = true;
    }

    // In a text box or a choice of the canvas (a node's name, a pin's value, a list's search, a frame's title, a note), which takes the keys
    internal bool IsTyping(object? element)
    {
        for (var visual = element as Visual; visual != null; visual = visual.GetVisualParent())
        {
            if (visual is TextBox or ComboBox or AutoCompleteBox or BlueprintSearchList)
            {
                return true;
            }

            if (visual == this)
            {
                return false;
            }
        }

        return false;
    }

    private void OnCloseNotice(object? sender, RoutedEventArgs e)
    {
        if (_canvas != null)
        {
            _canvas.Notice = null;
        }
    }

    private static List<Control> MenuItems(IReadOnlyList<BlueprintMenuItem?> entries)
    {
        var items = new List<Control>();
        foreach (var entry in entries)
        {
            if (entry == null)
            {
                if (items.Count > 0 && items[^1] is not Separator)
                {
                    items.Add(new Separator());
                }

                continue;
            }

            var item = new MenuItem { Header = entry.Header, IsEnabled = entry.IsEnabled };
            if (entry.Gesture != null && !entry.Gesture.EndsWith("Click", StringComparison.Ordinal))
            {
                item.InputGesture = KeyGesture.Parse(entry.Gesture);
            }

            if (entry.IsChecked is { } isChecked)
            {
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = isChecked;
            }

            if (entry.ToolTip != null)
            {
                ToolTip.SetTip(item, entry.Gesture != null && entry.Gesture.EndsWith("Click", StringComparison.Ordinal) ? $"{entry.ToolTip} ({entry.Gesture})" : entry.ToolTip);
            }

            if (entry.Children != null)
            {
                item.ItemsSource = MenuItems(entry.Children);
            }
            else if (entry.Run is { } run)
            {
                item.Click += (_, _) => run();
            }

            items.Add(item);
        }

        if (items.Count > 0 && items[^1] is Separator)
        {
            items.RemoveAt(items.Count - 1);
        }

        return items;
    }

    // The right or middle button held down on the canvas since it was pressed at a place of the view, on what it was pressed on
    private sealed class PanGesture
    {
        private readonly Point _pressedAt;
        private Point _last;

        public PanGesture(IPointer pointer, MouseButton button, Point pressedAt, Visual source, TextBox? typedIn)
        {
            Pointer = pointer;
            Button = button;
            Source = source;
            TypedIn = typedIn;
            _pressedAt = pressedAt;
            _last = pressedAt;
        }

        public IPointer Pointer { get; }

        public MouseButton Button { get; }

        public Visual Source { get; }

        // The text box being typed in it was pressed in, whose own menu a click opens
        public TextBox? TypedIn { get; }

        public bool IsPanning { get; private set; }

        // The canvas lost the pointer (a dialog opened, the system took it): nothing more comes of it, its button's release taken without a
        // menu should it still come
        public bool IsGivenUp { get; private set; }

        public void GiveUp() => IsGivenUp = true;

        // How far the pointer at the place moves the canvas's view: nothing until it's moved past Nodify's threshold from the press, then all
        // the way at once and every move after it
        public Vector? MovesBy(Point at)
        {
            if (!IsPanning)
            {
                var threshold = NodifyEditor.HandleRightClickAfterPanningThreshold;
                if ((at.X - _pressedAt.X) * (at.X - _pressedAt.X) + (at.Y - _pressedAt.Y) * (at.Y - _pressedAt.Y) <= threshold * threshold)
                {
                    return null;
                }

                IsPanning = true;
            }

            var moved = new Vector(at.X - _last.X, at.Y - _last.Y);
            _last = at;
            return moved;
        }
    }
}
