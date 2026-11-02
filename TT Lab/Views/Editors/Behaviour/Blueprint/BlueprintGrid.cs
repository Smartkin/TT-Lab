using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TT_Lab.Blueprints;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// The blueprint's grid under the canvas: lines every <see cref="BlueprintMetrics.GridSize"/> units, darker every 128 (every 1024 zoomed out
/// too far for those), following the canvas's panning and zooming. Only the lines in view are drawn, two geometries a frame, and lines
/// closer on screen than a few pixels are left out, so it costs the same at any zoom
/// </summary>
internal sealed class BlueprintGrid : Control
{
    public static readonly StyledProperty<Point> ViewportLocationProperty = AvaloniaProperty.Register<BlueprintGrid, Point>(nameof(ViewportLocation));

    public static readonly StyledProperty<double> ViewportZoomProperty = AvaloniaProperty.Register<BlueprintGrid, double>(nameof(ViewportZoom), 1);

    // Lines every 128 units, of eight cells
    public const int MajorEvery = 8;
    // Lines closer than this on screen aren't drawn
    private const double LeastSpacing = 6;

    private static readonly IPen MinorPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)), 1);
    private static readonly IPen MajorPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), 1);

    static BlueprintGrid()
    {
        AffectsRender<BlueprintGrid>(ViewportLocationProperty, ViewportZoomProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<BlueprintGrid>(false);
    }

    // The canvas's point at the grid's top left corner
    public Point ViewportLocation
    {
        get => GetValue(ViewportLocationProperty);
        set => SetValue(ViewportLocationProperty, value);
    }

    public double ViewportZoom
    {
        get => GetValue(ViewportZoomProperty);
        set => SetValue(ViewportZoomProperty, value);
    }

    // How many lines the last frame drew, the minor ones and the major ones
    internal (int Minor, int Major) Drawn { get; private set; }

    public override void Render(DrawingContext context)
    {
        var zoom = ViewportZoom;
        var size = Bounds.Size;
        if (zoom <= 0 || size.Width <= 0 || size.Height <= 0)
        {
            Drawn = default;
            return;
        }

        var minor = DrawLines(context, BlueprintMetrics.GridSize, MinorPen, MajorEvery, zoom, size);
        var major = DrawLines(context, BlueprintMetrics.GridSize * MajorEvery, MajorPen, 0, zoom, size);
        // Zoomed out too far for those, a line every eight of them
        if (major == 0)
        {
            major = DrawLines(context, BlueprintMetrics.GridSize * MajorEvery * MajorEvery, MajorPen, 0, zoom, size);
        }
        Drawn = (minor, major);
    }

    // The lines every step units in view as one geometry, but every skip-th one (the major lines'), none when they'd be too close on screen
    private int DrawLines(DrawingContext context, int step, IPen pen, int skip, double zoom, Size size)
    {
        if (step * zoom < LeastSpacing)
        {
            return 0;
        }

        var origin = ViewportLocation;
        var count = 0;
        var geometry = new StreamGeometry();
        using (var lines = geometry.Open())
        {
            // Half a pixel in, so a line a pixel wide covers whole pixels
            var first = (long)Math.Floor(origin.X / step);
            var last = (long)Math.Ceiling((origin.X + size.Width / zoom) / step);
            for (var i = first; i <= last; i++)
            {
                if (skip > 0 && i % skip == 0)
                {
                    continue;
                }

                var x = Math.Round((i * step - origin.X) * zoom) + 0.5;
                lines.BeginFigure(new Point(x, 0), false);
                lines.LineTo(new Point(x, size.Height));
                lines.EndFigure(false);
                count++;
            }

            first = (long)Math.Floor(origin.Y / step);
            last = (long)Math.Ceiling((origin.Y + size.Height / zoom) / step);
            for (var i = first; i <= last; i++)
            {
                if (skip > 0 && i % skip == 0)
                {
                    continue;
                }

                var y = Math.Round((i * step - origin.Y) * zoom) + 0.5;
                lines.BeginFigure(new Point(0, y), false);
                lines.LineTo(new Point(size.Width, y));
                lines.EndFigure(false);
                count++;
            }
        }

        context.DrawGeometry(null, pen, geometry);
        return count;
    }
}
