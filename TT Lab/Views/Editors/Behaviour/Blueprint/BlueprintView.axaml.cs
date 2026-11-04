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
    // How long the canvas is left alone before the views the idle making made are collected (Settle), and how many make it worth it
    private static readonly TimeSpan SettleAfterInput = TimeSpan.FromSeconds(1);
    private const int SettleViews = 32;
    // Zoomed out further, a node's text is too small to read: the nodes coming into view are left to the idle making, drawn as boxes until
    // then (made at once, every node of a large graph framed whole took seconds)
    private const double LeastMakingZoom = 0.3;
    // A mouse switch that bounces lets go of its button for a moment while it's held: the X server hands TT Lab a release and a press of the
    // button a few to tens of milliseconds apart, past what libinput's debouncing (12 and 25 ms) takes out. A press of the button a gesture
    // was let go of that comes within this long of the release, by the events' own times, is the same gesture going on: a pan carries on,
    // a right click's menu waits for it. A bounce let go of a right press before it moved opened the menu as the button was pressed, and one
    // in a pan stopped it until the pointer went past the threshold again
    internal static readonly TimeSpan DefaultBounceWindow = TimeSpan.FromMilliseconds(60);
    // A press of the button coming back after the window but this soon is logged too, to tell how long a switch's bounces are
    private const ulong LateBounceMs = 250;
    // How far around what the canvas shows a made node's view is put back in it (a quarter of the view each way) and how far out it's taken
    // out of it (half of the view): between them a view stays as it is, so a pan going back and forth doesn't take it out and put it back
    private const double ShowAround = 0.25;
    private const double HideAround = 0.5;
    private const double HomeMargin = 32;
    // How far a wire's curve can leave the box of its ends: sideways by up to half their distance across, at least 100 (Nodify's
    // Connection.GetBezierControlPoints), with its arrow and stroke a little more every way
    private const double WireReach = 100;
    private const double WireMargin = 32;
    private static readonly PropertyInfo? CaptureWithin = typeof(NodifyEditor).GetProperty(nameof(NodifyEditor.IsMouseCaptureWithin));

    // Every node on the canvas, its view made or not, and the ones whose views aren't made yet (LazyNode)
    private readonly HashSet<LazyNode> _nodes = [];
    private readonly List<LazyNode> _unmade = [];
    // The canvas's wires Nodify draws: the ones whose curves can reach what it shows or a quarter of the view past it, the others once the
    // view comes near them. Nodify makes a control of every wire it's given, which took most of a large graph's opening
    private readonly ObservableCollection<BlueprintWireViewModel> _shownWires = [];
    private readonly HashSet<BlueprintWireViewModel> _shown = [];
    private BlueprintViewModel? _canvas;
    private bool _makingLater;
    // The canvas opened on its home (the behaviour's node and the state it starts in) once it got its size
    private bool _homeShown;
    // The right or middle button held down on the canvas: a pan once it moves past Nodify's threshold, else a click. Let go of, it waits for
    // its button to come back (a bouncing switch) until the bounce window passes (EndGesture)
    private PanGesture? _pan;
    private DispatcherTimer? _letGo;
    // The button a gesture was let go of last and when, by the X server's clock (LateBounceMs)
    private (MouseButton Button, ulong At)? _lastLetGo;
    // The pointer pressed or moved over the canvas last, and what the menu open last was opened on: a view holding either stays in the canvas
    private IPointer? _pointer;
    private Control? _menuAnchor;
    // Nodify's hosts of the canvas's nodes and wires, which a pan takes out of hit testing (HoldHitTests)
    private Control? _nodesHost;
    private Control? _wiresHost;
    private bool _hitTestsHeld;
    // A frame asked for to move the view by the pan's moves since it last moved (ApplyPan)
    private bool _panFrameAsked;
    // The views the idle making made since they were last collected, when the canvas last had pointer input (Settle)
    private int _madeSinceSettled;
    private long _lastInput;
    private DispatcherTimer? _settle;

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
            ShowNearNodes();
            ShowWires();
        };
        // Wires' ends move with their nodes, which a layout pass places (a node moved, made or shown anew), and a node moved or made far from
        // what the canvas shows has its view taken out of it
        Editor.LayoutUpdated += (_, _) =>
        {
            ShowNearNodes();
            ShowWires();
        };
        // The wires go under the nodes: drawn over them (where Nodify's template puts them, its theme's style meaning to put them under
        // doesn't reach the part, nor does a style of ours) they crossed headers and pins and took the presses meant for the pins under them
        Editor.TemplateApplied += (_, e) =>
        {
            _nodesHost = e.NameScope.Find<Control>("PART_ItemsPresenter");
            _wiresHost = e.NameScope.Find<Control>("PART_ConnectionsHost");
            if (_wiresHost != null)
            {
                _wiresHost.ZIndex = -1;
            }
        };
        Minimap.Zoom += (zoom, at) => Editor.ZoomAtPosition(zoom, at);
        // The canvas's keys (Fit, Home, F2, Delete, Ctrl+D) reach it once a click anywhere in it gave it the focus. They're no key bindings:
        // Avalonia hands those a key before the focused element, and Delete, F2 and Home typed into a name or a value took nodes out
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, true);
        // A gesture's release lets the pointer go itself, a gesture let go of waits for its button (EndGesture)
        Editor.PointerCaptureLost += (_, _) =>
        {
            if (_pan is { IsLetGo: false } held)
            {
                held.GiveUp();
            }

            HoldHitTests(false);
        };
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

    // How long a gesture let go of waits for its button to come back (the tests' is none, but where they test it)
    internal TimeSpan BounceWindow { get; set; } = DefaultBounceWindow;

    // How many times the views the idle making made were collected (Settle; the tests')
    internal int Settles { get; private set; }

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
    /// A node of the canvas: its view made now when the canvas shows it, else once the UI thread is idle; a made one's view in the canvas while
    /// it's near what the canvas shows (<see cref="ShowNearNodes"/>)
    /// </summary>
    internal void Track(LazyNode node)
    {
        _nodes.Add(node);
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

    internal void Made(LazyNode node) => _unmade.Remove(node);

    internal void Forget(LazyNode node)
    {
        _nodes.Remove(node);
        _unmade.Remove(node);
    }

    // The made views near what the canvas shows in it, the ones far from it out of it (LazyNode): Avalonia's compositor goes over every
    // visual of the window each frame, hidden ones too, and with every view a pan around a large graph made in the canvas, each frame of a pan
    // took the render thread longer than a frame, so the pan stopped and caught up. Zoomed out past where a node's text can be read, the views
    // coming near are put back while the UI thread is idle, nearest first, like the nodes not made yet: Fit brings every view near at once.
    // A view that's held (IsHeld) stays in
    private void ShowNearNodes()
    {
        if (_nodes.Count == 0 || ShownArea() is not { } shown)
        {
            return;
        }

        var near = Around(shown, ShowAround);
        var far = Around(shown, HideAround);
        var waiting = false;
        foreach (var node in _nodes)
        {
            if (!node.IsMade || node.Node is not { } model)
            {
                continue;
            }

            var bounds = model.Bounds;
            if (!node.IsShown && bounds.Intersects(near))
            {
                if (Editor.ViewportZoom >= LeastMakingZoom)
                {
                    node.Show();
                }
                else
                {
                    waiting = true;
                }
            }
            else if (node.IsShown && !bounds.Intersects(far) && !IsHeld(node))
            {
                node.Hide();
            }
        }

        if (waiting)
        {
            MakeLater();
        }
    }

    // A node whose view stays in the canvas wherever it is: the focus is in it (a value typed, a choice open), it's being renamed, something
    // in it holds the pointer (a wire or a body dragged out of it), its pin's list or its menu is open
    private bool IsHeld(LazyNode node)
    {
        if (node.View is not { } view)
        {
            return false;
        }

        return view.IsKeyboardFocusWithin || node.Node is { IsRenaming: true } || IsWithin(_pointer?.Captured, view) ||
               (_canvas?.Choices?.Pin is { } pin && pin.Node == node.Node) || (Menu is { IsOpen: true } && IsWithin(_menuAnchor, view));
    }

    // The made views out of the canvas that are near what it shows, waiting for the idle making to put them back
    private IEnumerable<LazyNode> WaitingNodes()
    {
        if (ShownArea() is not { } shown)
        {
            return [];
        }

        var near = Around(shown, ShowAround);
        return _nodes.Where(node => node is { IsMade: true, IsShown: false, Node: { } model } && model.Bounds.Intersects(near));
    }

    private static Rect Around(Rect shown, double share) => shown.Inflate(new Thickness(shown.Width * share, shown.Height * share));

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
        if (_makingLater || (_unmade.Count == 0 && !WaitingNodes().Any()))
        {
            return;
        }

        _makingLater = true;
        Dispatcher.UIThread.Post(MakeIdleNodes, DispatcherPriority.Background);
    }

    // The views waiting to be put back in the canvas, then the nodes not made, nearest to what the canvas shows first, a few at a time, so
    // the frames in between stay short. One without its node yet is tracked again once it has it. A node made far from what the canvas shows
    // has its view taken out of it once it's laid out (ShowNearNodes): made, templated and measured, it's put back quickly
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
        foreach (var waiting in WaitingNodes().OrderBy(node => DistanceSquared(node.Node!.Bounds.Center, middle)).ToList())
        {
            waiting.Show();
            if (watch.Elapsed >= IdleMaking)
            {
                MakeLater();
                return;
            }
        }

        while (_unmade.Count > 0)
        {
            var nearest = _unmade.MinBy(node => DistanceSquared(node.Node!.Bounds.Center, middle))!;
            nearest.Make();
            _unmade.Remove(nearest);
            _madeSinceSettled++;
            if (watch.Elapsed >= IdleMaking)
            {
                break;
            }
        }

        if (_unmade.Count == 0 && _madeSinceSettled >= SettleViews)
        {
            SettleWhenIdle();
        }

        MakeLater();
    }

    // The views the idle making made stay in the young generations until collections promote them, which the Server GC TT Lab runs with
    // (TT Lab.csproj, its dynamic adaptation down to a heap or two while little happens) does in one go: the first collection of the young
    // generations after the largest graph's views were made copied 170 MB of them and paused every thread for 0.1 to 0.2 s, input and drawing
    // included, in the middle of a pan. Once every view is made they're collected while nothing happens on the canvas, in a full collection:
    // one of the young generations only left the views made last young, for the next one to copy mid-pan
    private void SettleWhenIdle()
    {
        if (_settle == null)
        {
            _settle = new DispatcherTimer(DispatcherPriority.Background) { Interval = SettleAfterInput };
            _settle.Tick += (_, _) => Settle();
        }

        _settle.Start();
    }

    private void Settle()
    {
        if (VisualRoot == null || _madeSinceSettled == 0)
        {
            _settle?.Stop();
            return;
        }

        // Tried again a second later while the canvas pans, something holds the pointer (a drag) or the pointer moved over it lately
        if (_pan != null || _pointer?.Captured != null || Stopwatch.GetElapsedTime(_lastInput) < SettleAfterInput)
        {
            return;
        }

        _settle?.Stop();
        _madeSinceSettled = 0;
        Settles++;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, false);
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
        _pointer = e.Pointer;
        _lastInput = Stopwatch.GetTimestamp();
        if (_pan is { IsLetGo: true } letGo)
        {
            if (ComesBack(letGo, e, point.Properties))
            {
                return;
            }

            EndGesture();
        }

        LogLateBounce(e, point.Properties);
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
        var button = PanButtonOf(properties);
        if (_canvas == null || button == MouseButton.None || e.Handled || ButtonsHeld(properties) != 1 || e.Source is not Visual source ||
            (source != Editor && !Editor.IsVisualAncestorOf(source)))
        {
            return false;
        }

        _pan = new PanGesture(e.Pointer, button, e.GetPosition(this), e.Timestamp, source,
            focused is TextBox box && IsWithin(source, box) ? box : null);
        e.Pointer.Capture(Editor);
        e.Handled = true;
        return true;
    }

    private static MouseButton PanButtonOf(PointerPointProperties properties) => properties.PointerUpdateKind switch
    {
        PointerUpdateKind.RightButtonPressed => MouseButton.Right,
        PointerUpdateKind.MiddleButtonPressed => MouseButton.Middle,
        _ => MouseButton.None
    };

    // The button of a gesture let go of pressed again within the bounce window: the gesture goes on as if it was never let go of (its switch
    // bounced), the canvas holding the pointer again and taking the press. What the pointer moved meanwhile the next move of a pan catches up
    private bool ComesBack(PanGesture pan, PointerPressedEventArgs e, PointerPointProperties properties)
    {
        if (pan.LetGoBy is not { } release || e.Pointer != pan.Pointer || PanButtonOf(properties) != pan.Button || ButtonsHeld(properties) != 1 ||
            e.Timestamp < release.Timestamp || TimeSpan.FromMilliseconds(e.Timestamp - release.Timestamp) > BounceWindow)
        {
            return false;
        }

        Log.WriteLine($"Blueprint canvas: the {pan.Button} button was let go of {release.Timestamp - pan.PressedTime} ms into its press and pressed " +
                      $"again {e.Timestamp - release.Timestamp} ms later, taken as the same press (its switch bouncing)", Log.LogType.Trace);
        _letGo?.Stop();
        pan.GoOn();
        e.Pointer.Capture(Editor);
        e.Handled = true;
        return true;
    }

    // A press of the button a gesture was let go of coming back after the bounce window, but soon after
    private void LogLateBounce(PointerPressedEventArgs e, PointerPointProperties properties)
    {
        if (_lastLetGo is not { } last)
        {
            return;
        }

        _lastLetGo = null;
        if (PanButtonOf(properties) == last.Button && e.Timestamp >= last.At && e.Timestamp - last.At <= LateBounceMs)
        {
            Log.WriteLine($"Blueprint canvas: the {last.Button} button was pressed again {e.Timestamp - last.At} ms after it was let go of, a press " +
                          $"of its own (the bounce window is {BounceWindow.TotalMilliseconds} ms)", Log.LogType.Trace);
        }
    }

    // A pan's moves are its own while the canvas holds the pointer; once it lost it they go to what they're over, and so do the moves after
    // its button was let go of: should the button come back (ComesBack), the pan's next move catches them up. A mouse reports its moves
    // faster than frames come (up to 1000 a second), and every move of the view has Nodify make its transforms again and the canvas go over
    // its nodes and wires, so the view moves once a frame by the moves since (ApplyPan), and a pan's moves aren't hit-tested (HoldHitTests)
    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        _pointer = e.Pointer;
        _lastInput = Stopwatch.GetTimestamp();
        if (_pan is not { IsGivenUp: false, IsLetGo: false } pan || e.Pointer != pan.Pointer)
        {
            SnapDrags(e.KeyModifiers.HasFlag(KeyModifiers.Control));
            return;
        }

        e.Handled = true;
        if (!pan.MoveTo(e.GetPosition(this)))
        {
            return;
        }

        HoldHitTests(true);
        if (_panFrameAsked)
        {
            return;
        }

        _panFrameAsked = true;
        if (TopLevel.GetTopLevel(this) is { } top)
        {
            top.RequestAnimationFrame(_ => ApplyPan());
        }
        else
        {
            ApplyPan();
        }
    }

    // Before the frame's layout: what's shown anew is laid out and drawn in the same frame
    private void ApplyPan()
    {
        _panFrameAsked = false;
        if (_pan is { } pan)
        {
            MoveView(pan);
        }
    }

    private void MoveView(PanGesture pan)
    {
        if (pan.TakeMoves() is { } moved && moved != default)
        {
            Editor.ViewportLocation -= moved / Editor.ViewportZoom;
        }
    }

    // While the canvas pans it holds the pointer, and its nodes and wires aren't hit-tested: Avalonia hit-tests every pointer event, captured
    // or not, going over every visual of the window but the ones not hit-testable or clipped away, which took a third of a pan's time on a
    // large graph. What's under the pointer is hit-tested again once the pan ends
    private void HoldHitTests(bool panning)
    {
        if (_hitTestsHeld == panning)
        {
            return;
        }

        _hitTestsHeld = panning;
        if (_nodesHost != null)
        {
            _nodesHost.IsHitTestVisible = !panning;
        }

        if (_wiresHost != null)
        {
            _wiresHost.IsHitTestVisible = !panning;
        }
    }

    // The right or middle button let go of: the gesture ends once the bounce window passed without the button coming back (EndGesture)
    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _lastInput = Stopwatch.GetTimestamp();
        if (_pan is not { IsLetGo: false } pan || e.Pointer != pan.Pointer || e.InitialPressMouseButton != pan.Button)
        {
            return;
        }

        e.Handled = true;
        // What it moved since the last frame
        MoveView(pan);
        HoldHitTests(false);
        pan.LetGo(e);
        if (pan.IsGivenUp || BounceWindow <= TimeSpan.Zero)
        {
            EndGesture();
            return;
        }

        if (_letGo == null)
        {
            // Below the input's priority: a press of the button waiting to be handled comes first
            _letGo = new DispatcherTimer(DispatcherPriority.Background);
            _letGo.Tick += (_, _) => EndGesture();
        }

        _letGo.Interval = BounceWindow;
        _letGo.Stop();
        _letGo.Start();
    }

    // The gesture let go of ends: a pan is over, a right click opens the menu of what it was pressed on (the pin, body's head, row, node, wire,
    // frame, note or the canvas, picking a node, frame or note that isn't, as Nodify's containers did), a text box being typed in its own
    private void EndGesture()
    {
        _letGo?.Stop();
        if (_pan is not { LetGoBy: { } release } pan)
        {
            return;
        }

        _pan = null;
        _lastLetGo = (pan.Button, release.Timestamp);
        if (pan.IsPanning || pan.IsGivenUp || pan.Button != MouseButton.Right || _canvas == null || VisualRoot == null)
        {
            return;
        }

        if (pan.TypedIn is { } box)
        {
            if (TopLevel.GetTopLevel(box) != null)
            {
                box.RaiseEvent(new ContextRequestedEventArgs(release));
            }

            return;
        }

        var target = TargetOf(pan.Source);
        _canvas.PickForMenu(target);
        OpenMenu(_canvas.MenuFor(target, Editor.GetLocationInsideEditor(release.GetPosition(Editor), Editor)), pan.Source as Control ?? Editor);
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
        _menuAnchor = anchor;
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
        // Where the view was last moved for and where the pointer is
        private Point _last;
        private Point _at;

        public PanGesture(IPointer pointer, MouseButton button, Point pressedAt, ulong pressedTime, Visual source, TextBox? typedIn)
        {
            Pointer = pointer;
            Button = button;
            PressedTime = pressedTime;
            Source = source;
            TypedIn = typedIn;
            _pressedAt = pressedAt;
            _last = pressedAt;
            _at = pressedAt;
        }

        public IPointer Pointer { get; }

        public MouseButton Button { get; }

        // When the button was pressed, by the X server's clock
        public ulong PressedTime { get; }

        // The release of its button, while the gesture waits for the button to come back (a bouncing switch)
        public PointerReleasedEventArgs? LetGoBy { get; private set; }

        public bool IsLetGo => LetGoBy != null;

        public void LetGo(PointerReleasedEventArgs release) => LetGoBy = release;

        public void GoOn() => LetGoBy = null;

        public Visual Source { get; }

        // The text box being typed in it was pressed in, whose own menu a click opens
        public TextBox? TypedIn { get; }

        public bool IsPanning { get; private set; }

        // The canvas lost the pointer (a dialog opened, the system took it): nothing more comes of it, its button's release taken without a
        // menu should it still come
        public bool IsGivenUp { get; private set; }

        public void GiveUp() => IsGivenUp = true;

        // The pointer moved to the place: whether it pans, which it does once it's moved past Nodify's threshold from the press
        public bool MoveTo(Point at)
        {
            _at = at;
            if (!IsPanning)
            {
                var threshold = NodifyEditor.HandleRightClickAfterPanningThreshold;
                if ((at.X - _pressedAt.X) * (at.X - _pressedAt.X) + (at.Y - _pressedAt.Y) * (at.Y - _pressedAt.Y) <= threshold * threshold)
                {
                    return false;
                }

                IsPanning = true;
            }

            return true;
        }

        // How far the pointer moved the canvas's view since it was asked last: nothing until it pans, then all the way from the press at once
        public Vector? TakeMoves()
        {
            if (!IsPanning)
            {
                return null;
            }

            var moved = new Vector(_at.X - _last.X, _at.Y - _last.Y);
            _last = _at;
            return moved;
        }
    }
}
