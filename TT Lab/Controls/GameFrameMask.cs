using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace TT_Lab.Controls;

/// <summary>
/// What's outside the game's frame dimmed over the viewport while it looks through a cutscene's camera, the frame outlined: the frame is
/// given as fractions of the control's size, none shows nothing
/// </summary>
internal sealed class GameFrameMask : Control
{
    public static readonly StyledProperty<Rect?> FrameProperty = AvaloniaProperty.Register<GameFrameMask, Rect?>(nameof(Frame));

    private static readonly IBrush Dim = new ImmutableSolidColorBrush(Color.FromArgb(0xB0, 0x00, 0x00, 0x00));
    private static readonly IPen Outline = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xB0, 0x30)), 1.0);

    static GameFrameMask()
    {
        AffectsRender<GameFrameMask>(FrameProperty);
    }

    public Rect? Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Frame is not { } fractions)
        {
            return;
        }

        var size = Bounds.Size;
        var frame = new Rect(fractions.X * size.Width, fractions.Y * size.Height, fractions.Width * size.Width, fractions.Height * size.Height);
        context.FillRectangle(Dim, new Rect(0, 0, size.Width, frame.Top));
        context.FillRectangle(Dim, new Rect(0, frame.Bottom, size.Width, size.Height - frame.Bottom));
        context.FillRectangle(Dim, new Rect(0, frame.Top, frame.Left, frame.Height));
        context.FillRectangle(Dim, new Rect(frame.Right, frame.Top, size.Width - frame.Right, frame.Height));
        context.DrawRectangle(null, Outline, frame);
    }
}
