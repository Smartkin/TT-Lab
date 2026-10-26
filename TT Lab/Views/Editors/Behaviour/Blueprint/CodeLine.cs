using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// A line of a card's code, a run per token in its colour: the cheap way a card shows its heads and commands, editors are made only when
/// something is edited
/// </summary>
internal class CodeLine : TextBlock
{
    public static readonly StyledProperty<ColoredCode?> CodeProperty = AvaloniaProperty.Register<CodeLine, ColoredCode?>(nameof(Code));

    // Dark Plus, the code editor's theme
    private static readonly IImmutableSolidColorBrush[] Brushes =
    [
        new ImmutableSolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD4)),
        new ImmutableSolidColorBrush(Color.FromRgb(0x56, 0x9C, 0xD6)),
        new ImmutableSolidColorBrush(Color.FromRgb(0xDC, 0xDC, 0xAA)),
        new ImmutableSolidColorBrush(Color.FromRgb(0xB5, 0xCE, 0xA8)),
        new ImmutableSolidColorBrush(Color.FromRgb(0xCE, 0x91, 0x78)),
        new ImmutableSolidColorBrush(Color.FromRgb(0x4F, 0xC1, 0xFF)),
        new ImmutableSolidColorBrush(Color.FromRgb(0x9C, 0xDC, 0xFE)),
        new ImmutableSolidColorBrush(Color.FromRgb(0xF4, 0x47, 0x47)),
    ];

    static CodeLine()
    {
        CodeProperty.Changed.AddClassHandler<CodeLine>((line, _) => line.ShowCode());
    }

    public CodeLine()
    {
        TextTrimming = TextTrimming.CharacterEllipsis;
        TextWrapping = TextWrapping.NoWrap;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public ColoredCode? Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    public static IBrush BrushOf(CodeColor color) => Brushes[(int)color];

    /// <summary>
    /// The place of what the line shows under a point of it (the character the point is over), none off its text
    /// </summary>
    internal int? IndexAt(Point point)
    {
        if (Code == null)
        {
            return null;
        }

        var hit = TextLayout.HitTestPoint(new Point(point.X - Padding.Left, point.Y - Padding.Top));
        return hit.IsInside ? hit.CharacterHit.FirstCharacterIndex : null;
    }

    // A line whose references the pointer finds (a command's, a body's head) hears where the pointer is on it, which its tooltip follows
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (DataContext is IReferenceLine line)
        {
            line.PointAt(IndexAt(e.GetPosition(this)));
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (DataContext is IReferenceLine line)
        {
            line.PointAt(null);
        }
    }

    private void ShowCode()
    {
        var inlines = Inlines ??= new InlineCollection();
        inlines.Clear();
        if (Code is not { } code)
        {
            return;
        }

        foreach (var run in code.Runs)
        {
            inlines.Add(new Run(run.Text) { Foreground = Brushes[(int)run.Color] });
        }
    }
}
