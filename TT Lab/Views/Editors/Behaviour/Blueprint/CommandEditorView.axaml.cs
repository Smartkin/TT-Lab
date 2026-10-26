using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class CommandEditorView : UserControl
{
    private bool _dragging;

    public CommandEditorView()
    {
        InitializeComponent();
        RemoveButton.Click += (_, _) => Command?.Remove();
        // The handle moves the command among the body's, the lines showing where it goes
        Handle.PointerPressed += OnHandlePressed;
        Handle.PointerMoved += OnHandleMoved;
        Handle.PointerReleased += OnHandleReleased;
        Handle.PointerCaptureLost += (_, _) => EndDrag();
    }

    private CommandEditorViewModel? Command => DataContext as CommandEditorViewModel;

    private void OnHandlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (Command is not { IsNew: false, IsReadOnly: false } || !e.GetCurrentPoint(Handle).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        e.Pointer.Capture(Handle);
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

        if (Command is { } command && to != command.Index && others.Count > 0)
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
        var command = Command;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
        if (command != null && to != command.Index)
        {
            command.List.Move(command.Index, to);
        }
    }

    private void EndDrag()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        foreach (var other in Siblings())
        {
            other.DropBefore.IsVisible = false;
            other.DropAfter.IsVisible = false;
        }
    }

    // The list's other commands, and where the dragged one goes among all of them: past every other one whose middle is above the pointer
    private (List<CommandEditorView> Others, int To) Target(PointerEventArgs e)
    {
        var others = Siblings().Where(view => view != this).ToList();
        var panel = this.GetVisualParent<Visual>() ?? this;
        var y = e.GetPosition(panel).Y;
        var to = others.Count(other => other.TranslatePoint(new Point(0, other.Bounds.Height / 2), panel) is { } middle && y > middle.Y);
        return (others, to);
    }

    private IEnumerable<CommandEditorView> Siblings() =>
        this.FindAncestorOfType<ItemsControl>()?.GetVisualDescendants().OfType<CommandEditorView>() ?? [];
}
