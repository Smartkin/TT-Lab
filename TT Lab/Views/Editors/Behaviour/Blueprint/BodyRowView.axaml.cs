using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

public partial class BodyRowView : UserControl
{
    private bool _dragging;

    public BodyRowView()
    {
        InitializeComponent();
        // The handle moves the body among its state's bodies, the card isn't dragged
        Handle.PointerPressed += OnHandlePressed;
        Handle.PointerMoved += OnHandleMoved;
        Handle.PointerReleased += OnHandleReleased;
        Handle.PointerCaptureLost += (_, _) => EndDrag();
    }

    private BodyRowViewModel? Model => DataContext as BodyRowViewModel;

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
