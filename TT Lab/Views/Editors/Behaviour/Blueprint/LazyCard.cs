using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nodify;
using TT_Lab.Blueprints;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// A state's card on the canvas, its view (<see cref="StateCardView"/>) made once the card comes into what the canvas shows, the others a few
/// at a time while the UI thread is idle (<see cref="BlueprintView"/>'s): Nodify's canvas measures every item, and making every card of a
/// large graph at once took most of the time opening its blueprint. Until then it's as big as the metrics make the card, and it puts the
/// card's anchors where its connectors will, so the wires to and from it are where they'll be
/// </summary>
public sealed class LazyCard : Decorator
{
    // From the card's top left corner: Nodify's container has a border of 1 around the card, a connector's thumb is 14 across, the input sits
    // 8 into the header and a row's pin 6 into its row, which is 6 into the card (StateCardView's Input, BodyRowView's Pin)
    private const double Border = 1;
    private const double ThumbRadius = 7;
    private const double InputMargin = 8;
    private const double RowMargin = 6;
    private const double PinMargin = 6;

    private readonly List<BodyRowViewModel> _rows = [];
    private StateCardViewModel? _followed;
    private BlueprintView? _canvas;
    // The card's view is made, its connectors are yet to work its anchors out
    private bool _anchorsDue;

    internal StateCardViewModel? Card => DataContext as StateCardViewModel;

    internal bool IsMade => Child != null;

    /// <summary>
    /// Where the card's connectors put its anchors, the card laid out as the metrics lay it out: its input in the middle of its header's
    /// left, each row's pin in the middle of the right of the row's head
    /// </summary>
    internal static (Point Input, IReadOnlyList<Point> Pins) AnchorsOf(StateCardViewModel card)
    {
        var corner = card.Location + new Vector(Border, Border);
        var input = corner + new Vector(InputMargin + ThumbRadius, BlueprintMetrics.CardPadding + BlueprintMetrics.HeaderHeight / 2.0);
        var top = BlueprintMetrics.CardPadding + BlueprintMetrics.HeaderHeight + (card.HasChips ? BlueprintMetrics.ChipLineHeight : 0)
                  + (card.Packet != null ? BlueprintMetrics.PacketLineHeight : 0) + card.DescriptionHeight + (card.EndsBehaviour ? BlueprintMetrics.EndsLineHeight : 0);
        var pins = new List<Point>(card.Rows.Count);
        foreach (var row in card.Rows)
        {
            pins.Add(corner + new Vector(BlueprintMetrics.CardWidth - RowMargin - PinMargin - ThumbRadius,
                top + BlueprintMetrics.RowPadding / 2.0 + BlueprintMetrics.RowHeadHeight / 2.0));
            top += RowHeight(row) + BlueprintMetrics.RowSpacing;
        }

        return (input, pins);
    }

    // The metrics' height of the row's body: its head, values, the commands shown and "+N more"
    private static int RowHeight(BodyRowViewModel row)
    {
        var lines = row.Commands.Count + (row.More != null ? 1 : 0);
        return BlueprintMetrics.RowHeadHeight + BlueprintMetrics.RowChipsHeight + lines * BlueprintMetrics.CommandLineHeight + BlueprintMetrics.RowPadding;
    }

    /// <summary>
    /// Makes the card's view, its connectors taking its anchors over
    /// </summary>
    internal void Make()
    {
        if (Child != null)
        {
            return;
        }

        Follow(null);
        _canvas?.Forget(this);
        _anchorsDue = true;
        Child = new StateCardView();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Child != null)
        {
            return;
        }

        Follow(VisualRoot != null ? Card : null);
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
        Follow(Card);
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
        return Child == null ? Card?.Size ?? default : base.MeasureOverride(availableSize);
    }

    // A connector works its anchor out when it gets its size, while what's between it and the container isn't arranged yet: Nodify puts that
    // right once the container's size changes, which a card made where its container was laid out already never changes. So they work them
    // out again once the card is arranged
    protected override Size ArrangeOverride(Size finalSize)
    {
        var arranged = base.ArrangeOverride(finalSize);
        if (_anchorsDue && Child is { } view)
        {
            _anchorsDue = false;
            foreach (var connector in view.GetVisualDescendants().OfType<Connector>())
            {
                connector.UpdateAnchor();
            }
        }

        return arranged;
    }

    // What its card shows and where, which the anchors follow until the card's view is made, and what's edited of the card, which is edited
    // on its view
    private void Follow(StateCardViewModel? card)
    {
        if (_followed != null)
        {
            _followed.PropertyChanged -= OnCardChanged;
            _followed.Rows.CollectionChanged -= OnRowsChanged;
        }

        _followed = card;
        FollowRows();
        if (card == null)
        {
            return;
        }

        card.PropertyChanged += OnCardChanged;
        card.Rows.CollectionChanged += OnRowsChanged;
        if (IsEdited(card))
        {
            Make();
            return;
        }

        PlaceAnchors();
    }

    private void FollowRows()
    {
        foreach (var row in _rows)
        {
            row.PropertyChanged -= OnRowChanged;
            row.Commands.CollectionChanged -= OnCommandsChanged;
        }

        _rows.Clear();
        if (_followed == null)
        {
            return;
        }

        foreach (var row in _followed.Rows)
        {
            row.PropertyChanged += OnRowChanged;
            row.Commands.CollectionChanged += OnCommandsChanged;
            _rows.Add(row);
        }
    }

    private static bool IsEdited(StateCardViewModel card)
    {
        if (card.IsRenaming || card.IsPickingChild || card.IsPickingCondition || card.IsPacketExpanded)
        {
            return true;
        }

        foreach (var row in card.Rows)
        {
            if (row.Editor != null)
            {
                return true;
            }
        }

        return false;
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_followed is not { } card)
        {
            return;
        }

        if (IsEdited(card))
        {
            Make();
            return;
        }

        if (e.PropertyName == nameof(StateCardViewModel.Size))
        {
            InvalidateMeasure();
        }

        PlaceAnchors();
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        FollowRows();
        PlaceAnchors();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BodyRowViewModel.Editor) && sender is BodyRowViewModel { Editor: not null })
        {
            Make();
            return;
        }

        if (e.PropertyName == nameof(BodyRowViewModel.More))
        {
            PlaceAnchors();
        }
    }

    private void OnCommandsChanged(object? sender, NotifyCollectionChangedEventArgs e) => PlaceAnchors();

    private void PlaceAnchors()
    {
        if (_followed is not { } card)
        {
            return;
        }

        var (input, pins) = AnchorsOf(card);
        card.InputAnchor = input;
        for (var i = 0; i < pins.Count; i++)
        {
            card.Rows[i].OutputAnchor = pins[i];
        }
    }
}
