using System;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nodify;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class BlueprintNodeView : UserControl
{
    private BlueprintNodeViewModel? _node;
    // The node's model was shown anew: its connectors work their anchors out once it's arranged
    private bool _anchorsDue = true;
    // A body's head dragged by its handle, and the place it would go
    private BlueprintSectionViewModel? _dragged;
    private int _dropAt = -1;

    public BlueprintNodeView()
    {
        InitializeComponent();
        AddHandler(Button.ClickEvent, OnButtonClick);
        // Before Nodify's container takes the press for picking and dragging the node, which it still gets but on a handle
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Tunnel);
        RenameBox.AddHandler(KeyDownEvent, OnRenameKeyDown, RoutingStrategies.Tunnel);
        // Clicking away renames like Enter does, a name it can't have is left
        RenameBox.LostFocus += (_, _) =>
        {
            if (_node is { IsRenaming: true } node && !node.CommitRenaming())
            {
                node.CancelRenaming();
            }
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(VisualRoot != null ? DataContext as BlueprintNodeViewModel : null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as BlueprintNodeViewModel);
    }

    // The canvas's node view models outlive a view taken out of the window: it stops hearing them
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Follow(BlueprintNodeViewModel? node)
    {
        if (_node == node)
        {
            return;
        }

        if (_node != null)
        {
            _node.PropertyChanged -= OnNodeChanged;
            _node.Shown -= OnShown;
        }

        _node = node;
        if (node != null)
        {
            node.PropertyChanged += OnNodeChanged;
            node.Shown += OnShown;
            OnShown();
        }
    }

    // A node the edit making it starts renaming (a state added) is laid out once it's renaming already
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_node is { IsRenaming: true })
        {
            FocusRenameBox();
        }
    }

    // A connector works its anchor out when it gets its size, while what's between it and the container isn't arranged yet: Nodify puts that
    // right once the container's size changes, which a node made where its container was laid out already, or whose rows moved without its
    // size changing, never does. So they work them out again once the node is arranged
    protected override Size ArrangeOverride(Size finalSize)
    {
        var arranged = base.ArrangeOverride(finalSize);
        if (_anchorsDue)
        {
            _anchorsDue = false;
            foreach (var connector in this.GetVisualDescendants().OfType<Connector>())
            {
                connector.UpdateAnchor();
            }
        }

        return arranged;
    }

    private void OnShown()
    {
        _anchorsDue = true;
        InvalidateArrange();
    }

    private void FocusRenameBox()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_node is not { IsRenaming: true })
            {
                return;
            }

            RenameBox.Focus();
            RenameBox.SelectAll();
        });
    }

    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BlueprintNodeViewModel.IsRenaming) && _node is { IsRenaming: true })
        {
            FocusRenameBox();
        }
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                _node?.CommitRenaming();
                e.Handled = true;
                break;
            case Key.Escape:
                _node?.CancelRenaming();
                this.FindAncestorOfType<BlueprintView>()?.Focus();
                e.Handled = true;
                break;
        }
    }

    private void OnButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_node is not { } node)
        {
            return;
        }

        switch ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true))
        {
            case { DataContext: BlueprintMoreRowViewModel }:
                node.Canvas.SetUnfolded(node, true);
                break;
            case { DataContext: BlueprintAddBodyRowViewModel }:
                node.Canvas.AddBody(node);
                break;
            case { Name: nameof(Fold) }:
                node.Canvas.SetUnfolded(node, false);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // A double click on the title types the name over; a press on a body's handle drags the body among the state's
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_node is not { } node || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2 && e.Source is Visual title && (title == Title || title.FindAncestorOfType<TextBlock>(includeSelf: true) == Title) && node.CanRename)
        {
            node.StartRenaming();
            e.Handled = true;
            return;
        }

        if (e.Source is TextBlock { Classes: var classes, DataContext: BlueprintSectionViewModel section } handle && classes.Contains("sectionHandle") && node.IsEditable)
        {
            _dragged = section;
            _dropAt = -1;
            e.Pointer.Capture(handle);
            e.Handled = true;
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_dragged == null || _node == null)
        {
            return;
        }

        // The place among the bodies by the pointer against each head's middle
        var y = e.GetPosition(Rows).Y;
        var heads = Rows.GetVisualDescendants().OfType<Border>().Where(border => border.Classes.Contains("section") && border.DataContext is BlueprintSectionViewModel)
            .ToList();
        var to = 0;
        foreach (var head in heads)
        {
            var middle = head.TranslatePoint(new Point(0, head.Bounds.Height / 2), Rows)?.Y ?? 0;
            if (y > middle && head.DataContext != _dragged)
            {
                to++;
            }
        }

        _dropAt = Math.Clamp(to, 0, Math.Max(0, heads.Count - 1));
        foreach (var head in heads)
        {
            head.Classes.Set("dropTarget", head.DataContext is BlueprintSectionViewModel { Index: var index } && index == _dropAt && index != _dragged.Index);
        }

        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragged is not { } section || _node is not { } node)
        {
            return;
        }

        var to = _dropAt;
        EndDrag();
        e.Handled = true;
        if (to >= 0 && to != section.Index)
        {
            node.Canvas.MoveBody(section, to);
        }
    }

    private void EndDrag()
    {
        if (_dragged == null)
        {
            return;
        }

        _dragged = null;
        _dropAt = -1;
        foreach (var head in Rows.GetVisualDescendants().OfType<Border>().Where(border => border.Classes.Contains("section")))
        {
            head.Classes.Set("dropTarget", false);
        }
    }
}
