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
/// graph at once took most of the time opening its blueprint. Until then it's as big as the metrics make the node, and it puts the node's
/// pins' anchors where its connectors will (<see cref="BlueprintMetrics.PinOffset"/>), so the wires to and from it are where they'll be, and
/// it's drawn as a box of its body and header. A node being renamed is made at once
/// </summary>
internal sealed class LazyNode : Decorator
{
    // From the node's top left corner: Nodify's container has a border of 1 around the node, a connector is 14 across 1 into the node's
    // left (an input) or right (an output)
    private const double Border = 1;
    private const double PinInset = 8;
    private const double Corner = 4;

    private BlueprintNodeViewModel? _followed;
    private BlueprintView? _canvas;

    internal BlueprintNodeViewModel? Node => DataContext as BlueprintNodeViewModel;

    internal bool IsMade => Child != null;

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
            pin.Anchor = corner + new Vector(x, offset);
        }
    }

    /// <summary>
    /// Makes the node's view, its connectors taking its anchors over
    /// </summary>
    internal void Make()
    {
        if (Child != null)
        {
            return;
        }

        Follow(null);
        _canvas?.Forget(this);
        Child = new BlueprintNodeView();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Child != null)
        {
            return;
        }

        Follow(VisualRoot != null ? Node : null);
        InvalidateMeasure();
        _canvas?.Track(this);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Child != null)
        {
            return;
        }

        _canvas = this.FindAncestorOfType<BlueprintView>();
        Follow(Node);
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
        return Child == null ? Node?.Size ?? default : base.MeasureOverride(availableSize);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Child != null || Node is not { } node)
        {
            return;
        }

        var body = new Rect(Bounds.Size);
        context.DrawRectangle(BlueprintLook.NodeBodyBrush, null, body, Corner, Corner);
        context.DrawRectangle(node.HeaderBrush, null, body.WithHeight(Math.Min(body.Height, BlueprintMetrics.NodePadding + BlueprintMetrics.NodeHeaderHeight)),
            Corner, Corner);
    }

    // Where its node is and what it shows, which the anchors follow until the node's view is made, and its renaming, which is typed on its view
    private void Follow(BlueprintNodeViewModel? node)
    {
        if (_followed != null)
        {
            _followed.PropertyChanged -= OnNodeChanged;
            _followed.Shown -= OnShown;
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
