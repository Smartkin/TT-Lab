using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// A line of a card's code, a run per token in its colour: the cheap way a card shows its heads and commands, a part being typed in its place
/// only when it's clicked. A pointer over a part a click types in (or switches) outlines it, with an I-beam (a hand)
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

    private static readonly ImmutablePen PartOutline = new(new ImmutableSolidColorBrush(Color.FromArgb(0xA0, 0xB4, 0xB4, 0xCC)), 1);
    // Made once a pointer is over a part: the platform makes cursors
    private static Cursor? _typing;
    private static Cursor? _switching;

    // The part of the line under the pointer a click types in or switches, where it's shown
    private (int Start, int End, bool IsSwitch)? _part;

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

    // Where what the line shows starts in the line its DataContext describes: a slice of a body's head shown around a part typed in its place
    public int ShownOffset { get; set; }

    // The part under the pointer a click types in or switches, outlined
    internal (int Start, int End, bool IsSwitch)? HoveredPart => _part;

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

    /// <summary>
    /// The place between characters of what the line shows nearest a point over its text, where a click there puts the caret; none off its text
    /// </summary>
    internal int? CaretAt(Point point)
    {
        if (Code == null)
        {
            return null;
        }

        var hit = TextLayout.HitTestPoint(new Point(point.X - Padding.Left, point.Y - Padding.Top));
        return hit.IsInside ? hit.CharacterHit.FirstCharacterIndex + hit.CharacterHit.TrailingLength : null;
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        base.RenderTextLayout(context, origin);
        // The part under the pointer as far as this line shows it (a slice of a head shows some of it)
        var start = _part is { } part ? Math.Max(part.Start - ShownOffset, 0) : 0;
        var end = _part is { } shown ? Math.Min(shown.End - ShownOffset, Code?.Text.Length ?? 0) : 0;
        if (end <= start)
        {
            return;
        }

        var rects = TextLayout.HitTestTextRange(start, end - start).ToList();
        if (rects.Count > 0)
        {
            context.DrawRectangle(null, PartOutline, rects.Aggregate((all, rect) => all.Union(rect)).Translate(origin).Inflate(new Thickness(2, 0)), 2, 2);
        }
    }

    // A line whose references the pointer finds (a command's, a body's head) hears where the pointer is on it, which its tooltip follows;
    // one a click types in outlines the part under it
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var index = IndexAt(e.GetPosition(this));
        if (DataContext is IReferenceLine line)
        {
            line.PointAt(index + ShownOffset);
        }

        ShowPart(index is { } at && DataContext is IEditableLine editable ? editable.EditablePartAt(at + ShownOffset) : null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (DataContext is IReferenceLine line)
        {
            line.PointAt(null);
        }

        ShowPart(null);
    }

    private void ShowPart((int Start, int End, bool IsSwitch)? part)
    {
        if (part == _part)
        {
            return;
        }

        _part = part;
        if (part is { } shown)
        {
            Cursor = shown.IsSwitch ? _switching ??= new Cursor(StandardCursorType.Hand) : _typing ??= new Cursor(StandardCursorType.Ibeam);
        }
        else
        {
            ClearValue(CursorProperty);
        }

        InvalidateVisual();
    }

    private void ShowCode()
    {
        ShowPart(null);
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
