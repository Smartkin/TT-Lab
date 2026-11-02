using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nodify;
using TT_Lab.Controls;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// A behaviour graph's blueprint on Nodify's canvas: pan and zoom, pick and drag cards, frames and notes, wire a row's pin to a card, a click
/// on a part of a card typing it in its place, and the context menus of what's right clicked
/// </summary>
internal partial class BlueprintView : UserControl
{
    // How long the cards made while the UI thread is idle take at a time, the frame after it measuring them
    private static readonly TimeSpan IdleMaking = TimeSpan.FromMilliseconds(4);
    // How far the pointer goes between press and release on a part for a click typing it, past which it dragged the card
    private const double ClickReach = 4;

    // The cards whose views aren't made yet (LazyCard)
    private readonly List<LazyCard> _unmade = [];
    private BlueprintViewModel? _canvas;
    private bool _makingLater;

    public BlueprintView()
    {
        InitializeComponent();
        Editor.ViewportUpdated += (_, _) => MakeShownCards();
        Minimap.Zoom += OnMinimapZoom;
        PriorityBox.KeyDown += OnPriorityKeyDown;
        PriorityBox.LostFocus += (_, _) => CommitPriority(PriorityBox);
        GraphPriorityBox.KeyDown += OnPriorityKeyDown;
        GraphPriorityBox.LostFocus += (_, _) => CommitPriority(GraphPriorityBox);
        // The canvas's keys (Fit, Home, F2, Delete) reach it once a click anywhere in it gave it the focus. They're no key bindings: Avalonia
        // hands those a key before the focused element, and Delete, F2 and Home typed into a card's name or a packet's value took cards out
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, true);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
        // Delete takes the focused card's container out of the tree, which drops the focus: the next key went nowhere
        FocusKeeper.KeepFocusIn(this);
    }

    private Point? _rightPressedAt;
    // What the last press on a part of a card does once its button's let go of where it was pressed, the card where it was
    private (Point At, StateCardViewModel Card, Point Location, Action Edit)? _click;

    // The context menu open last, which the tests click through
    internal ContextMenu? Menu { get; private set; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_canvas != null)
        {
            _canvas.FitRequested -= OnFitRequested;
            _canvas.BringIntoViewRequested -= OnBringIntoViewRequested;
        }

        _canvas = DataContext as BlueprintViewModel;
        if (_canvas != null)
        {
            _canvas.FitRequested += OnFitRequested;
            _canvas.BringIntoViewRequested += OnBringIntoViewRequested;
        }
    }

    /// <summary>
    /// A card whose view isn't made: made now when the canvas shows it, else once the UI thread is idle
    /// </summary>
    internal void Track(LazyCard card)
    {
        if (card.IsMade)
        {
            return;
        }

        if (!_unmade.Contains(card))
        {
            _unmade.Add(card);
        }

        if (ShownArea() is { } shown && card.Card is { } model && model.Bounds.Intersects(shown))
        {
            card.Make();
            return;
        }

        MakeLater();
    }

    internal void Forget(LazyCard card) => _unmade.Remove(card);

    /// <summary>
    /// A press on a part of a card a click types (or switches): it does once the button's let go of without the card dragged. Nodify's
    /// container takes the press, so the card is picked, and a drag from the part moves it
    /// </summary>
    internal void ArmClick(PointerEventArgs e, StateCardViewModel card, Action edit) => _click = (e.GetPosition(this), card, card.Location, edit);

    // What the canvas shows, in its own coordinates: none until it's laid out
    private Rect? ShownArea()
    {
        var size = Editor.ViewportSize;
        return size.Width > 0 && size.Height > 0 ? new Rect(Editor.ViewportLocation, size) : null;
    }

    // The cards coming into what the canvas shows are made right away: told while the canvas is laid out, they're laid out in the same pass
    private void MakeShownCards()
    {
        if (_unmade.Count == 0 || ShownArea() is not { } shown)
        {
            return;
        }

        foreach (var card in _unmade.ToList())
        {
            if (card.Card is { } model && model.Bounds.Intersects(shown))
            {
                card.Make();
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
        Dispatcher.UIThread.Post(MakeIdleCards, DispatcherPriority.Background);
    }

    // The cards nearest to what the canvas shows first, a few at a time, so the frames in between stay short. One without its card yet is
    // tracked again once it has it
    private void MakeIdleCards()
    {
        _makingLater = false;
        if (VisualRoot == null)
        {
            return;
        }

        _unmade.RemoveAll(card => card.Card == null);
        var middle = ShownArea()?.Center ?? default;
        var watch = Stopwatch.StartNew();
        while (_unmade.Count > 0)
        {
            var nearest = _unmade.MinBy(card => DistanceSquared(card.Card!.Bounds.Center, middle))!;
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

    private void OnBringIntoViewRequested(Rect area) => Editor.BringIntoView(area);

    private void OnMinimapZoom(object sender, ZoomEventArgs e) => Editor.ZoomAtPosition(e.Zoom, e.Location);

    // A press outside what's being typed ends the typing (its box loses the focus) and gives the canvas the focus
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _click = null;
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            _rightPressedAt = e.GetPosition(this);
        }

        if (IsTyping(e.Source))
        {
            return;
        }

        if (!IsKeyboardFocusWithin || IsTyping(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement()))
        {
            Focus();
        }
    }

    // The menu of what's under the pointer once the right button is let go of without panning the canvas, as Nodify has context menus open.
    // Nodify's item containers take the pointer when it's pressed and handle its release, so Avalonia raises no ContextRequested for what's
    // in a card, a frame or a note
    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left && _click is { } click)
        {
            _click = null;
            var went = e.GetPosition(this) - click.At;
            if (went.X * went.X + went.Y * went.Y <= ClickReach * ClickReach && click.Card.Location == click.Location)
            {
                click.Edit();
            }

            return;
        }

        if (e.InitialPressMouseButton != MouseButton.Right || _rightPressedAt is not { } pressed || _canvas == null)
        {
            return;
        }

        _rightPressedAt = null;
        var place = e.GetPosition(this);
        var moved = place - pressed;
        var threshold = NodifyEditor.HandleRightClickAfterPanningThreshold;
        // A text box's or a choice's own menu is theirs
        if (moved.X * moved.X + moved.Y * moved.Y > threshold * threshold || this.InputHitTest(place) is not Visual hit
            || (hit != Editor && !Editor.IsVisualAncestorOf(hit)) || IsTyping(hit))
        {
            return;
        }

        OpenMenu(TargetOf(hit), Editor.GetLocationInsideEditor(e.GetPosition(Editor), Editor), hit as Control ?? Editor);
        e.Handled = true;
    }

    // What a menu is of: the row, command line, card, wire, frame or note the element is part of, none for the canvas
    private object? TargetOf(Visual element)
    {
        for (var visual = element; visual != null && visual != Editor; visual = visual.GetVisualParent())
        {
            if (visual is StyledElement { DataContext: BodyRowViewModel or CommandLineViewModel or BlueprintItemViewModel or ConnectionViewModel } styled)
            {
                return styled.DataContext;
            }
        }

        return null;
    }

    private void OpenMenu(object? target, Point at, Control anchor)
    {
        var menu = new ContextMenu { ItemsSource = MenuItems(_canvas!.MenuFor(target, at)) };
        Menu = menu;
        menu.Open(anchor);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_canvas == null || e.Handled || IsTyping(e.Source))
        {
            return;
        }

        // The menu key: the menu of the row picked or the one item picked, else the canvas's at the view's middle
        if (TopLevel.GetTopLevel(this)?.PlatformSettings?.HotkeyConfiguration.OpenContextMenu.Exists(gesture => gesture.Matches(e)) == true)
        {
            var picked = _canvas.Items.Where(item => item.IsSelected).ToList();
            var target = (object?)_canvas.PickedRow ?? (picked.Count == 1 ? picked[0] : null);
            var middle = Editor.ViewportLocation + new Point(Editor.ViewportSize.Width / 2, Editor.ViewportSize.Height / 2);
            var item = target is BodyRowViewModel row ? row.Card : target;
            OpenMenu(target, middle, item != null && Editor.ContainerFromItem(item) is Control container ? container : Editor);
            e.Handled = true;
            return;
        }

        // Enter types the row picked's condition in its place, or its commands
        if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.None } && _canvas.PickedRow is { } pickedRow)
        {
            pickedRow.EditFirstPart();
            e.Handled = true;
            return;
        }

        var command = (e.Key, e.KeyModifiers) switch
        {
            (Key.D0 or Key.NumPad0, KeyModifiers.Control) => _canvas.FitCommand,
            (Key.Home, KeyModifiers.None) => _canvas.HomeCommand,
            (Key.F2, KeyModifiers.None) => _canvas.RenameCommand,
            (Key.Delete, KeyModifiers.None) => _canvas.DeleteCommand,
            _ => null
        };
        if (command == null)
        {
            return;
        }

        command.Execute().Subscribe();
        e.Handled = true;
    }

    // In a text box or a choice of the canvas (a card's name, a part typed in its place, a packet's values, the priorities), which takes the
    // keys
    private bool IsTyping(object? element)
    {
        for (var visual = element as Visual; visual != null && visual != this; visual = visual.GetVisualParent())
        {
            if (visual is TextBox or ComboBox or AutoCompleteBox or InlineScriptEditor)
            {
                return true;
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

    private void OnPriorityKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            CommitPriority(box);
            e.Handled = true;
        }
    }

    // The field shows the script's priority after it: what's refused goes back, the binding doesn't give the same value again
    private void CommitPriority(TextBox box)
    {
        if (_canvas == null)
        {
            return;
        }

        if (box == PriorityBox)
        {
            _canvas.SetPriority(box.Text);
            box.SetCurrentValue(TextBox.TextProperty, _canvas.Priority);
        }
        else
        {
            _canvas.SetGraphPriority(box.Text);
            box.SetCurrentValue(TextBox.TextProperty, _canvas.GraphPriority);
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
            if (entry.Gesture != null)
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
                ToolTip.SetTip(item, entry.ToolTip);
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
}
