using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// The blueprint's minimap: every node, frame and note drawn as a rectangle of the canvas scaled into it with the part the canvas shows
/// outlined, one control drawing them all (a control per item, Nodify's minimap, took most of the time opening a large graph). Pressing or
/// dragging in it moves what the canvas shows there, the wheel zooms the canvas. The outline is a child of its own: drawing every item again
/// at each move of the canvas's view was a third of what a pan over the largest graph allocated, collections that paused the pan. The items
/// are drawn again when they change or their mapping does (the view left their area)
/// </summary>
internal sealed class BlueprintMinimap : Control
{
    public static readonly StyledProperty<IList<BlueprintItemViewModel>?> ItemsProperty =
        AvaloniaProperty.Register<BlueprintMinimap, IList<BlueprintItemViewModel>?>(nameof(Items));

    public static readonly StyledProperty<Point> ViewportLocationProperty =
        AvaloniaProperty.Register<BlueprintMinimap, Point>(nameof(ViewportLocation), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<Size> ViewportSizeProperty = AvaloniaProperty.Register<BlueprintMinimap, Size>(nameof(ViewportSize));

    private const double AreaMargin = 32;
    private static readonly IBrush Ground = new ImmutableSolidColorBrush(Color.FromArgb(0xD0, 0x1B, 0x1B, 0x22));
    private static readonly IPen Edge = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0x50, 0x50, 0x5E)), 1);
    private static readonly IPen Shown = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xEC)), 1);
    private static readonly IPen FramePen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(0xA0, 0x6E, 0x9B, 0xD6)), 1);
    private static readonly IBrush NoteFill = new ImmutableSolidColorBrush(Color.FromRgb(0x4A, 0x45, 0x30));

    private readonly List<BlueprintItemViewModel> _followed = [];
    private readonly Outline _outline = new() { IsHitTestVisible = false };
    private INotifyCollectionChanged? _collection;
    private bool _dragging;
    // The area of every item (none until it's asked for again), and the area the items were last drawn mapped from
    private Rect? _itemsArea;
    private Rect? _drawnArea;

    static BlueprintMinimap()
    {
        ClipToBoundsProperty.OverrideDefaultValue<BlueprintMinimap>(true);
    }

    public BlueprintMinimap()
    {
        VisualChildren.Add(_outline);
    }

    public IList<BlueprintItemViewModel>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public Point ViewportLocation
    {
        get => GetValue(ViewportLocationProperty);
        set => SetValue(ViewportLocationProperty, value);
    }

    public Size ViewportSize
    {
        get => GetValue(ViewportSizeProperty);
        set => SetValue(ViewportSizeProperty, value);
    }

    // A zoom of the canvas asked for by the wheel: the factor and the canvas's point it's about
    public event Action<double, Point>? Zoom;

    // How many times the items were drawn, and the outline of what the canvas shows (the tests')
    internal int ItemDraws { get; private set; }

    internal Rect? ShownOutline => _outline.Shown;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsProperty)
        {
            Follow(IsVisible ? Items : null);
        }
        else if (change.Property == IsVisibleProperty)
        {
            Follow(IsVisible ? Items : null);
        }
        else if (change.Property == ViewportLocationProperty || change.Property == ViewportSizeProperty || change.Property == BoundsProperty)
        {
            ShowViewport();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(IsVisible ? Items : null);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.DrawRectangle(Ground, Edge, bounds.Deflate(0.5));
        var mapping = Transform();
        _drawnArea = mapping?.Area;
        ItemDraws++;
        if (mapping is not { } transform)
        {
            return;
        }

        foreach (var item in _followed)
        {
            var rect = transform.Map(item.Bounds);
            switch (item)
            {
                case GroupFrameViewModel:
                    context.DrawRectangle(null, FramePen, rect);
                    break;
                case CanvasNoteViewModel:
                    context.DrawRectangle(NoteFill, null, rect);
                    break;
                case BlueprintNodeViewModel node:
                    context.DrawRectangle(node.HeaderBrush, null, rect);
                    break;
            }
        }
    }

    // What the canvas shows outlined, the items drawn again when their mapping changes
    private void ShowViewport()
    {
        var transform = Transform();
        if (transform?.Area != _drawnArea)
        {
            InvalidateVisual();
        }

        _outline.Show(transform?.Map(new Rect(ViewportLocation, ViewportSize)));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        e.Pointer.Capture(this);
        MoveTo(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging)
        {
            MoveTo(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragging)
        {
            _dragging = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Zoom?.Invoke(Math.Pow(2, e.Delta.Y / 3), new Point(ViewportLocation.X + ViewportSize.Width / 2, ViewportLocation.Y + ViewportSize.Height / 2));
        e.Handled = true;
    }

    // What the canvas shows centred on the canvas's point under the pointer
    private void MoveTo(Point point)
    {
        if (Transform() is not { } transform)
        {
            return;
        }

        var on = transform.Unmap(point);
        SetCurrentValue(ViewportLocationProperty, new Point(on.X - ViewportSize.Width / 2, on.Y - ViewportSize.Height / 2));
    }

    // The canvas's area of every item and what it shows, scaled into the minimap keeping its proportions; none while it has no size
    private Mapping? Transform()
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return null;
        }

        if (_itemsArea == null && _followed.Count > 0)
        {
            var items = _followed[0].Bounds;
            foreach (var item in _followed)
            {
                items = items.Union(item.Bounds);
            }

            _itemsArea = items;
        }

        var area = new Rect(ViewportLocation, ViewportSize);
        if (_itemsArea is { } itemsArea)
        {
            area = area.Union(itemsArea);
        }

        area = area.Inflate(AreaMargin);
        var scale = Math.Min(size.Width / area.Width, size.Height / area.Height);
        var offset = new Point((size.Width - area.Width * scale) / 2 - area.X * scale, (size.Height - area.Height * scale) / 2 - area.Y * scale);
        return new Mapping(area, scale, offset);
    }

    // Every item of the canvas's list followed while the minimap shows, a change of where one is or how big drawing it again
    private void Follow(IList<BlueprintItemViewModel>? items)
    {
        if (_collection != null)
        {
            _collection.CollectionChanged -= OnItemsChanged;
            _collection = null;
        }

        foreach (var item in _followed)
        {
            item.PropertyChanged -= OnItemChanged;
        }

        _followed.Clear();
        _itemsArea = null;
        if (items == null || VisualRoot == null)
        {
            InvalidateVisual();
            ShowViewport();
            return;
        }

        _collection = items as INotifyCollectionChanged;
        if (_collection != null)
        {
            _collection.CollectionChanged += OnItemsChanged;
        }

        foreach (var item in items)
        {
            item.PropertyChanged += OnItemChanged;
            _followed.Add(item);
        }

        InvalidateVisual();
        ShowViewport();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Follow(Items);

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BlueprintItemViewModel.Location) or nameof(BlueprintItemViewModel.Size))
        {
            _itemsArea = null;
            InvalidateVisual();
            ShowViewport();
        }
    }

    // The outline of what the canvas shows
    private sealed class Outline : Control
    {
        internal Rect? Shown { get; private set; }

        public void Show(Rect? shown)
        {
            if (shown == Shown)
            {
                return;
            }

            Shown = shown;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            if (Shown is { } shown)
            {
                context.DrawRectangle(null, BlueprintMinimap.Shown, shown);
            }
        }
    }

    private readonly record struct Mapping(Rect Area, double Scale, Point Offset)
    {
        public Rect Map(Rect rect) => new(rect.X * Scale + Offset.X, rect.Y * Scale + Offset.Y, Math.Max(1, rect.Width * Scale), Math.Max(1, rect.Height * Scale));

        public Point Unmap(Point point) => new((point.X - Offset.X) / Scale, (point.Y - Offset.Y) / Scale);
    }
}
