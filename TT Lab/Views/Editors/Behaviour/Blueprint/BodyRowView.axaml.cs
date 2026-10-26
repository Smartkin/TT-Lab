using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class BodyRowView : UserControl
{
    private bool _dragging;
    private BodyRowViewModel? _row;

    public BodyRowView()
    {
        InitializeComponent();
        // The handle moves the body among its state's bodies, the card isn't dragged
        Handle.PointerPressed += OnHandlePressed;
        Handle.PointerMoved += OnHandleMoved;
        Handle.PointerReleased += OnHandleReleased;
        Handle.PointerCaptureLost += (_, _) => EndDrag();
        // A double click edits what's clicked: the head and values in the condition's editor, the commands in their list. Nodify's container
        // takes the pointer as it's pressed, so the gestures raise DoubleTapped on it and not on what's clicked: the press's click count tells
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, true);
    }

    // The flyout of the row's editor while it's open
    internal Flyout? EditorFlyout { get; private set; }

    private BodyRowViewModel? Model => DataContext as BodyRowViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_row != null)
        {
            _row.PropertyChanged -= OnRowChanged;
        }

        _row = Model;
        if (_row != null)
        {
            _row.PropertyChanged += OnRowChanged;
        }

        ShowEditor();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BodyRowViewModel.Editor))
        {
            ShowEditor();
        }
    }

    // What's under the pointer goes by where it is, not by the press's source: the row's own border takes presses of parts whose picture
    // is being drawn anew (the row picked by the first click)
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.ClickCount != 2 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Model is not { } row)
        {
            return;
        }

        bool In(Visual part) => part.IsEffectivelyVisible && new Rect(part.Bounds.Size).Contains(e.GetPosition(part));
        var line = Commands.GetVisualDescendants().OfType<CodeLine>().FirstOrDefault(In)?.DataContext as CommandLineViewModel;
        Action? edit = In(HeadText) ? () => row.EditCondition()
            : In(WindowChip) ? () => row.EditCondition(BodyValue.Window)
            : In(WeightChip) ? () => row.EditCondition(BodyValue.Weight)
            : In(Values) ? () => row.EditCondition()
            : line != null ? () => row.EditCommands(row.Commands.IndexOf(line) is >= 0 and var at ? at : null)
            : In(MoreText) ? () => row.EditCommands()
            : null;
        // Once the press is done with, the flyout taking the focus after it
        if (edit != null)
        {
            Dispatcher.UIThread.Post(edit);
        }
    }

    // A row moved to another place of its card (its body moved, an undo putting it back) gets a view there: the editor open on it shows
    // again at that view, the one it had went with the old view
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ShowEditor();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        HideEditor();
        base.OnDetachedFromVisualTree(e);
    }

    // The flyout of the row's editor opened and closed with it; closed by a click elsewhere, the editor commits what's typed and reads. The
    // view hiding it (showing another row's or none, leaving the tree) leaves the editor open on its row
    private void ShowEditor()
    {
        var editor = Model?.Editor;
        if (EditorFlyout is { } open && (editor == null || ((Control)open.Content!).DataContext != editor))
        {
            HideEditor();
        }

        if (editor == null || EditorFlyout != null || VisualRoot == null)
        {
            return;
        }

        Control content = editor is CommandListViewModel list ? new CommandListView { DataContext = list } : new ConditionEditorView { DataContext = editor };
        var flyout = new Flyout { Content = content, Placement = PlacementMode.Bottom };
        flyout.Closed += (_, _) =>
        {
            if (EditorFlyout != flyout)
            {
                return;
            }

            EditorFlyout = null;
            // A popup closes itself as its target leaves the tree: that's the view going away, not the editor
            if (VisualRoot != null && Model == editor.Row && editor.Row.Editor == editor)
            {
                editor.Row.CloseEditor(true);
            }
        };
        EditorFlyout = flyout;
        flyout.ShowAt(editor is CommandListViewModel && Commands.IsVisible && editor.Row.Commands.Count > 0 ? Commands : Head);
    }

    private void HideEditor()
    {
        if (EditorFlyout is { } open)
        {
            EditorFlyout = null;
            open.Hide();
        }
    }

    private void OnHandlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (Model is not { Card.IsEditable: true } || !e.GetCurrentPoint(Handle).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        e.Pointer.Capture(Handle);
        Row.Classes.Add("dragged");
        e.Handled = true;
    }

    private void OnHandleMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var (others, to) = Target(e);
        foreach (var other in others)
        {
            other.DropBefore.IsVisible = false;
            other.DropAfter.IsVisible = false;
        }

        if (Model is { } row && to != row.Index && others.Count > 0)
        {
            if (to < others.Count)
            {
                others[to].DropBefore.IsVisible = true;
            }
            else
            {
                others[^1].DropAfter.IsVisible = true;
            }
        }

        e.Handled = true;
    }

    private void OnHandleReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var (_, to) = Target(e);
        var row = Model;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
        if (row != null && to != row.Index)
        {
            row.Card.MoveBody(row.Index, to);
        }
    }

    private void EndDrag()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        Row.Classes.Remove("dragged");
        foreach (var other in Siblings())
        {
            other.DropBefore.IsVisible = false;
            other.DropAfter.IsVisible = false;
        }
    }

    // The card's other rows, and where the dragged one goes among all of them: past every other row whose middle is above the pointer
    private (List<BodyRowView> Others, int To) Target(PointerEventArgs e)
    {
        var others = Siblings().Where(view => view != this).ToList();
        var panel = this.GetVisualParent<Visual>() ?? this;
        var y = e.GetPosition(panel).Y;
        var to = others.Count(other => other.TranslatePoint(new Point(0, other.Bounds.Height / 2), panel) is { } middle && y > middle.Y);
        return (others, to);
    }

    private IEnumerable<BodyRowView> Siblings() =>
        this.FindAncestorOfType<ItemsControl>()?.GetVisualDescendants().OfType<BodyRowView>() ?? [];
}
