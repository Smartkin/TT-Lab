using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using TT_Lab.Blueprints;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// A node on the canvas, its view (<see cref="BlueprintNodeView"/>) made once the node comes into what the canvas shows, the others a few at
/// a time while the UI thread is idle (<see cref="BlueprintView"/>'s): Nodify's canvas measures every item, and making every node of a large
/// graph at once took most of the time opening its blueprint. A made view far from what the canvas shows is taken out of the visual tree
/// and put back before the canvas comes near it (<see cref="Hide"/>, <see cref="Show"/>), staying the node's logical child, so its styles,
/// bindings and what's typed stay: Avalonia's compositor goes over every visual of the window each frame, hidden ones too, and a large graph's
/// made views took the render thread's whole time while the canvas panned. While its view isn't made or is out, it's as big as the metrics
/// make the node, it puts the node's pins' anchors where its connectors will (<see cref="BlueprintMetrics.PinOffset"/>), so the wires to and
/// from it are where they'll be, and it's drawn as a box of its body and header. A node being renamed is made and put in at once
/// </summary>
internal sealed class LazyNode : Control
{
    // From the node's top left corner: Nodify's container has a border of 1 around the node, a connector is 14 across 1 into the node's
    // left (an input) or right (an output)
    private const double Border = 1;
    private const double PinInset = 8;
    private const double Corner = 4;

    private BlueprintNodeViewModel? _followed;
    private BlueprintView? _canvas;
    private BlueprintNodeView? _view;
    // Its data context, which the canvas asks every node for at every move of its view (a property lookup each)
    private BlueprintNodeViewModel? _node;

    internal BlueprintNodeViewModel? Node => _node;

    internal bool IsMade => _view != null;

    // Its view is made and in the canvas
    internal bool IsShown { get; private set; }

    internal BlueprintNodeView? View => _view;

    /// <summary>
    /// Where the node's connectors put its pins' anchors, the node laid out as the metrics lay it out: an input's in the middle of its row's
    /// left, an output's of its right, a pin folded away none
    /// </summary>
    internal static void PlaceAnchors(BlueprintNodeViewModel node)
    {
        var corner = node.Location + new Vector(Border, Border);
        foreach (var pin in node.Pins)
        {
            if (BlueprintMetrics.PinOffset(node.Node, pin.Key) is not { } offset)
            {
                continue;
            }

            var x = pin.IsInput ? PinInset : node.Node.Width - PinInset;
            pin.PlaceAnchor(corner + new Vector(x, offset));
        }
    }

    /// <summary>
    /// Makes the node's view and puts it in the canvas, its connectors taking its anchors over
    /// </summary>
    internal void Make()
    {
        if (_view == null)
        {
            _canvas?.Made(this);
            _view = new BlueprintNodeView();
            LogicalChildren.Add(_view);
        }

        Show();
    }

    /// <summary>
    /// Puts the made view back in the canvas, its connectors taking its anchors over once it's arranged
    /// </summary>
    internal void Show()
    {
        if (_view == null || IsShown)
        {
            return;
        }

        Follow(null);
        IsShown = true;
        VisualChildren.Add(_view);
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>
    /// Takes the made view out of the canvas, keeping it as it is: the node is drawn as a box and its anchors are the metrics' until it's put
    /// back
    /// </summary>
    internal void Hide()
    {
        if (_view == null || !IsShown)
        {
            return;
        }

        IsShown = false;
        VisualChildren.Remove(_view);
        Follow(Node);
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        _node = DataContext as BlueprintNodeViewModel;
        base.OnDataContextChanged(e);
        if (IsShown)
        {
            return;
        }

        Follow(VisualRoot != null ? Node : null);
        InvalidateMeasure();
        InvalidateVisual();
        _canvas?.Track(this);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _canvas = this.FindAncestorOfType<BlueprintView>();
        if (!IsShown)
        {
            Follow(Node);
        }

        _canvas?.Track(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        _canvas?.Forget(this);
        _canvas = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (IsShown)
        {
            _view!.Measure(availableSize);
            return _view.DesiredSize;
        }

        return Node?.Size ?? default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (IsShown)
        {
            _view!.Arrange(new Rect(finalSize));
        }

        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (IsShown || Node is not { } node)
        {
            return;
        }

        var body = new Rect(Bounds.Size);
        context.DrawRectangle(BlueprintLook.NodeBodyBrush, null, body, Corner, Corner);
        context.DrawRectangle(node.HeaderBrush, null, body.WithHeight(Math.Min(body.Height, BlueprintMetrics.NodePadding + BlueprintMetrics.NodeHeaderHeight)),
            Corner, Corner);
    }

    // Where its node is and what it shows, which the anchors follow while its view isn't in the canvas (its connectors' then are the
    // container's corner: they have no place in it), and its renaming, which is typed on its view
    private void Follow(BlueprintNodeViewModel? node)
    {
        if (_followed != null)
        {
            _followed.PropertyChanged -= OnNodeChanged;
            _followed.Shown -= OnShown;
            _followed.AnchorsByMetrics = false;
        }

        _followed = node;
        if (node == null)
        {
            return;
        }

        node.PropertyChanged += OnNodeChanged;
        node.Shown += OnShown;
        if (node.IsRenaming)
        {
            Make();
            return;
        }

        node.AnchorsByMetrics = true;
        PlaceAnchors(node);
    }

    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_followed is not { } node)
        {
            return;
        }

        if (node.IsRenaming)
        {
            Make();
            return;
        }

        if (e.PropertyName == nameof(BlueprintNodeViewModel.Size))
        {
            InvalidateMeasure();
        }

        if (e.PropertyName is nameof(BlueprintNodeViewModel.Size) or nameof(BlueprintNodeViewModel.HeaderBrush))
        {
            InvalidateVisual();
        }

        if (e.PropertyName is nameof(BlueprintNodeViewModel.Location) or nameof(BlueprintNodeViewModel.Size))
        {
            PlaceAnchors(node);
        }
    }

    private void OnShown()
    {
        if (_followed is { } node)
        {
            PlaceAnchors(node);
        }
    }
}
