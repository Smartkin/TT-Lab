using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.ViewModels.Editors.Cutscenes;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;

namespace TT_Lab.Controls;

/// <summary>
/// A cutscene's timeline: a ruler with the playhead, the parts' 150-frame boundaries and the cutscene's end; a lane per actor's position,
/// turn, visibility and clips, the camera's shots from cut to cut and their keys, the music's waveform; and under them the selected lane's
/// curves. Clicking the ruler or a lane moves the playhead, keys drag sideways and their curves' keys up and down, clips move, trim at
/// their start and loop past their end, cuts move. Ctrl and the wheel zooms, Shift and the wheel scrolls along, the wheel scrolls the lanes.
/// What a drag changes goes through the editor (<see cref="CutsceneEditorViewModel"/>), a drag one step of its history
/// </summary>
internal sealed class CutsceneTimeline : Control
{
    public static readonly StyledProperty<CutsceneEditorViewModel?> EditorProperty = AvaloniaProperty.Register<CutsceneTimeline, CutsceneEditorViewModel?>(nameof(Editor));
    public static readonly StyledProperty<IReadOnlyList<TimelineLane>?> LanesProperty = AvaloniaProperty.Register<CutsceneTimeline, IReadOnlyList<TimelineLane>?>(nameof(Lanes));
    public static readonly StyledProperty<double> FrameProperty = AvaloniaProperty.Register<CutsceneTimeline, double>(nameof(Frame));
    public static readonly StyledProperty<int> LengthProperty = AvaloniaProperty.Register<CutsceneTimeline, int>(nameof(Length));
    public static readonly StyledProperty<double> PixelsPerFrameProperty = AvaloniaProperty.Register<CutsceneTimeline, double>(nameof(PixelsPerFrame), 4);
    public static readonly StyledProperty<double> FirstFrameProperty = AvaloniaProperty.Register<CutsceneTimeline, double>(nameof(FirstFrame));
    public static readonly StyledProperty<TimelineSelection?> SelectionProperty = AvaloniaProperty.Register<CutsceneTimeline, TimelineSelection?>(nameof(Selection));
    public static readonly StyledProperty<TimelineWaveform?> WaveformProperty = AvaloniaProperty.Register<CutsceneTimeline, TimelineWaveform?>(nameof(Waveform));

    internal const double Gutter = 170.0;
    // Room before frame 0, so its keys show whole
    private const double FramesMargin = 8.0;
    private const double RulerHeight = 26.0;
    private const double LaneHeight = 22.0;
    private const double CurveHeight = 150.0;
    private const double Inset = 4.0;
    private const double KeyHit = 6.0;
    private const double EdgeHit = 5.0;

    private static readonly IBrush Background = new ImmutableSolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x22));
    private static readonly IBrush LaneBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x26, 0x26, 0x2B));
    private static readonly IBrush HeaderBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x2E, 0x2E, 0x36));
    private static readonly IBrush SelectedLaneBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x33, 0x3A, 0x48));
    private static readonly IBrush GutterBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x22, 0x22, 0x27));
    private static readonly IPen GridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0x38, 0x38, 0x3E)), 1.0);
    private static readonly IPen PartPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0x70, 0x60, 0xA0)), 1.0, new ImmutableDashStyle([4, 3], 0));
    private static readonly IPen EndPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0xD0, 0x50, 0x50)), 2.0);
    private static readonly IPen PlayheadPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x30)), 1.5);
    private static readonly IBrush LabelBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x90, 0x90, 0x98));
    private static readonly IBrush NameBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD6));
    private static readonly IBrush NoteBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x8A, 0xB8, 0xE0));
    private static readonly IBrush KeyBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xD0));
    private static readonly IBrush SelectedKeyBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x30));
    private static readonly IBrush ClipBrush = new ImmutableSolidColorBrush(Color.FromArgb(0xC0, 0x3E, 0x6E, 0xA8));
    private static readonly IBrush MissingClipBrush = new ImmutableSolidColorBrush(Color.FromArgb(0xC0, 0xA8, 0x3E, 0x3E));
    private static readonly IPen ClipPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0x8A, 0xB8, 0xE0)), 1.0);
    private static readonly IPen SelectedPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x30)), 2.0);
    private static readonly IPen LoopPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)), 1.0, new ImmutableDashStyle([2, 2], 0));
    private static readonly IBrush[] ShotBrushes =
    [
        new ImmutableSolidColorBrush(Color.FromArgb(0xB0, 0x5A, 0x4A, 0x8A)),
        new ImmutableSolidColorBrush(Color.FromArgb(0xB0, 0x4A, 0x6A, 0x5A))
    ];
    private static readonly IBrush WaveBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x5A, 0xB0, 0x8A));

    private enum DragKind
    {
        None,
        Scrub,
        Key,
        CurveKey,
        ClipMove,
        ClipStart,
        ClipEnd,
        Cut,
        Length,
    }

    private DragKind _drag;
    private int _dragLane;
    private int _dragFrame;
    private int _dragShot;
    private int _dragIndex;
    private double _pressX;
    private int _pressFrame;
    private (int Start, int Length, int Trim) _clipAtPress;
    private (double Min, double Max)? _curveRange;
    private double _laneOffset;
    // The waveform's peaks a hundredth of a second each, made again for another waveform
    private (TimelineWaveform Waveform, float[] Min, float[] Max)? _peaks;
    private const int PeaksPerSecond = 100;

    static CutsceneTimeline()
    {
        AffectsRender<CutsceneTimeline>(LanesProperty, FrameProperty, LengthProperty, PixelsPerFrameProperty, FirstFrameProperty, SelectionProperty, WaveformProperty);
        FocusableProperty.OverrideDefaultValue<CutsceneTimeline>(true);
        ClipToBoundsProperty.OverrideDefaultValue<CutsceneTimeline>(true);
    }

    public CutsceneEditorViewModel? Editor
    {
        get => GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    public IReadOnlyList<TimelineLane>? Lanes
    {
        get => GetValue(LanesProperty);
        set => SetValue(LanesProperty, value);
    }

    public double Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    public int Length
    {
        get => GetValue(LengthProperty);
        set => SetValue(LengthProperty, value);
    }

    public double PixelsPerFrame
    {
        get => GetValue(PixelsPerFrameProperty);
        set => SetValue(PixelsPerFrameProperty, value);
    }

    public double FirstFrame
    {
        get => GetValue(FirstFrameProperty);
        set => SetValue(FirstFrameProperty, value);
    }

    public TimelineSelection? Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    public TimelineWaveform? Waveform
    {
        get => GetValue(WaveformProperty);
        set => SetValue(WaveformProperty, value);
    }

    private IReadOnlyList<TimelineLane> LaneList => Lanes ?? [];

    private int Frames => Editor?.Data.Frames ?? Math.Max(Length, 1);

    private TimelineLane? SelectedLane => Selection is { } selection && selection.Lane >= 0 && selection.Lane < LaneList.Count ? LaneList[selection.Lane] : null;

    private bool HasCurves => SelectedLane is { Curves.Count: > 0 };

    private double LanesBottom => Math.Max(RulerHeight, Bounds.Height - (HasCurves ? CurveHeight : 0) - Inset);

    private Rect CurveRect => new(Gutter, LanesBottom + Inset, Math.Max(Bounds.Width - Gutter - Inset, 1), Math.Max(CurveHeight - 2 * Inset, 1));

    public double FrameX(double frame) => Gutter + FramesMargin + (frame - FirstFrame) * PixelsPerFrame;

    public double FrameAt(double x) => FirstFrame + (x - Gutter - FramesMargin) / Math.Max(PixelsPerFrame, 1e-6);

    private double LaneTop(int lane) => RulerHeight + lane * LaneHeight - _laneOffset;

    private int LaneAt(double y)
    {
        if (y < RulerHeight || y >= LanesBottom)
        {
            return -1;
        }

        var lane = (int)Math.Floor((y - RulerHeight + _laneOffset) / LaneHeight);
        return lane >= 0 && lane < LaneList.Count ? lane : -1;
    }

    private double LastVisibleFrame => FrameAt(Bounds.Width);

    // ---- Drawing ----

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Background, bounds);
        using (context.PushClip(new Rect(0, RulerHeight, bounds.Width, Math.Max(LanesBottom - RulerHeight, 0))))
        {
            DrawLanes(context);
        }

        DrawRuler(context);
        if (HasCurves)
        {
            DrawCurves(context);
        }

        var playhead = FrameX(Frame);
        if (playhead >= Gutter)
        {
            context.DrawLine(PlayheadPen, new Point(playhead, 0), new Point(playhead, bounds.Height));
        }
    }

    private void DrawRuler(DrawingContext context)
    {
        context.FillRectangle(GutterBrush, new Rect(0, 0, Bounds.Width, RulerHeight));
        var step = RulerStep();
        var first = Math.Max(0, (int)Math.Floor(FirstFrame / step) * step);
        for (var frame = first; frame <= LastVisibleFrame; frame += step)
        {
            var x = FrameX(frame);
            if (x < Gutter)
            {
                continue;
            }

            var major = frame % (step * 5) == 0;
            context.DrawLine(GridPen, new Point(x, major ? RulerHeight - 12 : RulerHeight - 6), new Point(x, RulerHeight));
            if (major)
            {
                var seconds = frame / (double)CutsceneData.FramesPerSecond;
                DrawText(context, $"{frame} · {seconds.ToString("0.#", CultureInfo.CurrentCulture)}s", new Point(x + 2, 1), LabelBrush);
            }
        }

        DrawText(context, "Frame · seconds", new Point(Inset, 4), LabelBrush);
        // The parts' boundaries, where the game reads the next part's file
        for (var part = 1; part * TwinCutscene.PartLength < Frames; part++)
        {
            var x = FrameX(part * TwinCutscene.PartLength);
            if (x < Gutter || x > Bounds.Width)
            {
                continue;
            }

            context.DrawLine(PartPen, new Point(x, RulerHeight - 14), new Point(x, LanesBottom));
            DrawText(context, $"Part {part + 1}", new Point(x + 2, RulerHeight - 13), NoteBrush);
        }

        var end = FrameX(Frames);
        if (end >= Gutter)
        {
            context.DrawLine(EndPen, new Point(end, 0), new Point(end, LanesBottom));
            DrawText(context, "End", new Point(end + 3, RulerHeight - 13), new ImmutableSolidColorBrush(Color.FromRgb(0xD0, 0x50, 0x50)));
        }
    }

    // A tick every so many frames that labels fit
    private int RulerStep()
    {
        int[] steps = [1, 2, 5, 10, 25, 50, 125, 250, 500, 1250, 2500];
        foreach (var step in steps)
        {
            if (step * PixelsPerFrame * 5 >= 70)
            {
                return step;
            }
        }

        return 5000;
    }

    private void DrawLanes(DrawingContext context)
    {
        var lanes = LaneList;
        for (var index = 0; index < lanes.Count; index++)
        {
            var top = LaneTop(index);
            if (top + LaneHeight < RulerHeight || top > LanesBottom)
            {
                continue;
            }

            var lane = lanes[index];
            var selected = Selection?.Lane == index;
            var row = new Rect(0, top, Bounds.Width, LaneHeight - 1);
            context.FillRectangle(selected ? SelectedLaneBrush : lane.Kind is TimelineLaneKind.Actor or TimelineLaneKind.Shots or TimelineLaneKind.Music ? HeaderBrush : LaneBrush, row);
            var indent = lane.Kind is TimelineLaneKind.Actor or TimelineLaneKind.Shots or TimelineLaneKind.Music ? Inset : Inset + 12;
            var name = Text(lane.Name, NameBrush, lane.Kind == TimelineLaneKind.Actor ? FontWeight.SemiBold : FontWeight.Normal);
            context.DrawText(name, new Point(indent, top + 4));
            if (lane.Note != null)
            {
                DrawText(context, lane.Note, new Point(Math.Min(indent + name.Width + 6, Gutter - 60), top + 4), NoteBrush);
            }

            using (context.PushClip(new Rect(Gutter, top, Math.Max(Bounds.Width - Gutter, 0), LaneHeight)))
            {
                switch (lane.Kind)
                {
                    case TimelineLaneKind.Clips:
                        DrawClips(context, lane, index, top);
                        break;
                    case TimelineLaneKind.Shots:
                        DrawShots(context, lane, top);
                        break;
                    case TimelineLaneKind.Music:
                        DrawWaveform(context, top);
                        break;
                    default:
                        DrawKeys(context, lane, index, top);
                        break;
                }
            }
        }

        context.DrawLine(GridPen, new Point(Gutter, RulerHeight), new Point(Gutter, LanesBottom));
    }

    private void DrawKeys(DrawingContext context, TimelineLane lane, int index, double top)
    {
        var middle = top + LaneHeight / 2;
        foreach (var key in lane.Keys)
        {
            var x = FrameX(key.Frame);
            if (x < Gutter - KeyHit || x > Bounds.Width + KeyHit)
            {
                continue;
            }

            var selected = Selection is { KeyFrame: { } frame } selection && selection.Lane == index && frame == key.Frame && selection.KeyShot == key.Shot;
            DrawKey(context, selected ? SelectedKeyBrush : KeyBrush, new Point(x, middle), 5, key.Interpolation);
        }
    }

    // Constant keys are squares, linear ones diamonds, smooth ones circles
    private static void DrawKey(DrawingContext context, IBrush brush, Point center, double size, CutsceneInterpolation interpolation)
    {
        switch (interpolation)
        {
            case CutsceneInterpolation.Constant:
                context.FillRectangle(brush, new Rect(center.X - size * 0.8, center.Y - size * 0.8, size * 1.6, size * 1.6));
                break;
            case CutsceneInterpolation.Smooth:
                context.DrawEllipse(brush, null, center, size * 0.9, size * 0.9);
                break;
            default:
                var geometry = new StreamGeometry();
                using (var geometryContext = geometry.Open())
                {
                    geometryContext.BeginFigure(new Point(center.X, center.Y - size), true);
                    geometryContext.LineTo(new Point(center.X + size, center.Y));
                    geometryContext.LineTo(new Point(center.X, center.Y + size));
                    geometryContext.LineTo(new Point(center.X - size, center.Y));
                    geometryContext.EndFigure(true);
                }

                context.DrawGeometry(brush, null, geometry);
                break;
        }
    }

    private void DrawClips(DrawingContext context, TimelineLane lane, int index, double top)
    {
        foreach (var clip in lane.Clips)
        {
            var left = FrameX(clip.Start);
            var right = FrameX(clip.Start + clip.Length);
            var rect = new Rect(left, top + 2, Math.Max(right - left, 2), LaneHeight - 5);
            var selected = Selection is { Clip: { } selectedClip } selection && selection.Lane == index && selectedClip == clip.Index;
            context.DrawRectangle(clip.IsMissing ? MissingClipBrush : ClipBrush, selected ? SelectedPen : ClipPen, rect, 3, 3);
            // Where it plays its trimmed animation again
            for (var cycle = clip.Start + clip.Cycle; clip.Cycle > 0 && cycle < clip.Start + clip.Length; cycle += clip.Cycle)
            {
                var x = FrameX(cycle);
                context.DrawLine(LoopPen, new Point(x, top + 3), new Point(x, top + LaneHeight - 4));
            }

            using (context.PushClip(rect))
            {
                DrawText(context, clip.Name, new Point(left + 4, top + 4), NameBrush);
            }
        }

        // Where clips overlap they crossfade
        var clips = lane.Clips.OrderBy(clip => clip.Start).ToList();
        for (var i = 1; i < clips.Count; i++)
        {
            var end = clips.Take(i).Max(clip => clip.Start + clip.Length);
            if (end <= clips[i].Start)
            {
                continue;
            }

            var from = FrameX(clips[i].Start);
            var to = FrameX(Math.Min(end, clips[i].Start + clips[i].Length));
            context.DrawLine(SelectedPen, new Point(from, top + LaneHeight - 4), new Point(to, top + 3));
            context.DrawLine(SelectedPen, new Point(from, top + 3), new Point(to, top + LaneHeight - 4));
        }
    }

    private void DrawShots(DrawingContext context, TimelineLane lane, double top)
    {
        for (var i = 0; i < lane.Shots.Count; i++)
        {
            var shot = lane.Shots[i];
            var left = FrameX(shot.Start);
            var right = FrameX(shot.End);
            var rect = new Rect(left, top + 2, Math.Max(right - left, 2), LaneHeight - 5);
            var selected = Selection?.Shot == shot.Index;
            context.DrawRectangle(ShotBrushes[i % ShotBrushes.Length], selected ? SelectedPen : null, rect, 2, 2);
            using (context.PushClip(rect))
            {
                DrawText(context, shot.Name, new Point(left + 4, top + 4), NameBrush);
            }

            if (i > 0)
            {
                context.DrawLine(EndPen, new Point(left, top + 1), new Point(left, top + LaneHeight - 2));
            }
        }
    }

    private void DrawWaveform(DrawingContext context, double top)
    {
        if (Waveform is not { Samples.Length: > 0 } waveform)
        {
            return;
        }

        var (minimums, maximums) = PeaksOf(waveform);
        var middle = top + LaneHeight / 2;
        var half = LaneHeight / 2 - 2;
        var from = Math.Max(Gutter, FrameX(0));
        var to = Math.Min(Bounds.Width, FrameX(waveform.Samples.Length / (double)waveform.SampleRate * CutsceneData.FramesPerSecond));
        for (var x = from; x < to; x += 1)
        {
            var start = (int)(FrameAt(x) / CutsceneData.FramesPerSecond * PeaksPerSecond);
            var end = Math.Max(start + 1, (int)(FrameAt(x + 1) / CutsceneData.FramesPerSecond * PeaksPerSecond));
            float min = 0, max = 0;
            for (var peak = Math.Max(start, 0); peak < Math.Min(end, minimums.Length); peak++)
            {
                min = Math.Min(min, minimums[peak]);
                max = Math.Max(max, maximums[peak]);
            }

            context.FillRectangle(WaveBrush, new Rect(x, middle - max * half, 1, Math.Max(1, (max - min) * half)));
        }
    }

    private (float[] Min, float[] Max) PeaksOf(TimelineWaveform waveform)
    {
        if (_peaks is { } peaks && ReferenceEquals(peaks.Waveform, waveform))
        {
            return (peaks.Min, peaks.Max);
        }

        var bucket = Math.Max(1, waveform.SampleRate / PeaksPerSecond);
        var (minimums, maximums) = SoundWaveform.Peaks(waveform.Samples, bucket);
        _peaks = (waveform, minimums, maximums);
        return (minimums, maximums);
    }

    private (double Min, double Max) CurveRange()
    {
        if (_curveRange is { } kept)
        {
            return kept;
        }

        var lane = SelectedLane;
        if (lane == null || lane.Curves.Count == 0)
        {
            return (0, 1);
        }

        var first = Math.Max(0, (int)Math.Floor(FirstFrame));
        var last = Math.Min(Frames, (int)Math.Ceiling(LastVisibleFrame));
        var values = new List<float>();
        foreach (var curve in lane.Curves)
        {
            for (var frame = Math.Max(first, curve.From); frame <= Math.Min(last, curve.To); frame += Math.Max(1, (last - first) / 200))
            {
                values.Add(curve.ValueAt(frame));
            }

            values.AddRange(curve.Keys.Select(key => key.Value));
        }

        if (values.Count == 0)
        {
            return (0, 1);
        }

        var min = values.Min();
        var max = values.Max();
        if (max - min < 1e-3)
        {
            min -= 1;
            max += 1;
        }

        var padding = (max - min) * 0.1;
        return (min - padding, max + padding);
    }

    private double ValueY(double value)
    {
        var (min, max) = CurveRange();
        var rect = CurveRect;
        return rect.Bottom - (value - min) / (max - min) * rect.Height;
    }

    private double ValueAt(double y)
    {
        var (min, max) = CurveRange();
        var rect = CurveRect;
        return min + (rect.Bottom - y) / rect.Height * (max - min);
    }

    private void DrawCurves(DrawingContext context)
    {
        var lane = SelectedLane!;
        var rect = CurveRect;
        context.FillRectangle(GutterBrush, new Rect(0, rect.Top - Inset, Bounds.Width, CurveHeight));
        context.DrawRectangle(null, GridPen, rect);
        var (min, max) = CurveRange();
        DrawText(context, Format(max), new Point(Inset, rect.Top), LabelBrush);
        DrawText(context, Format(min), new Point(Inset, rect.Bottom - 14), LabelBrush);
        DrawText(context, $"{lane.Name}: drag a key up and down", new Point(Inset, rect.Top + rect.Height / 2 - 7), NameBrush);
        if (min < 0 && max > 0)
        {
            context.DrawLine(GridPen, new Point(rect.Left, ValueY(0)), new Point(rect.Right, ValueY(0)));
        }

        using (context.PushClip(rect))
        {
            for (var index = 0; index < lane.Curves.Count; index++)
            {
                var curve = lane.Curves[index];
                var pen = new ImmutablePen(new ImmutableSolidColorBrush(curve.Color), 1.5);
                var from = Math.Max(Math.Max(FirstFrame, 0), curve.From);
                var to = Math.Min(Math.Min(LastVisibleFrame, Frames), curve.To);
                if (to <= from)
                {
                    continue;
                }

                var geometry = new StreamGeometry();
                using (var geometryContext = geometry.Open())
                {
                    var step = Math.Max(1.0, 1.0 / Math.Max(PixelsPerFrame, 1e-3) * 2);
                    geometryContext.BeginFigure(new Point(FrameX(from), ValueY(curve.ValueAt(from))), false);
                    for (var frame = from + step; frame <= to; frame += step)
                    {
                        geometryContext.LineTo(new Point(FrameX(frame), ValueY(curve.ValueAt(Math.Floor(frame)))));
                    }

                    geometryContext.EndFigure(false);
                }

                context.DrawGeometry(null, pen, geometry);
                foreach (var (frame, value) in curve.Keys.Where(key => key.Frame >= curve.From && key.Frame < curve.To))
                {
                    var selected = Selection is { KeyFrame: { } selectedFrame } selection && selectedFrame == frame && selection.KeyShot == curve.Shot;
                    context.DrawEllipse(selected ? SelectedKeyBrush : new ImmutableSolidColorBrush(curve.Color), null, new Point(FrameX(frame), ValueY(value)), 4.5, 4.5);
                }

                DrawText(context, curve.Name, new Point(rect.Left + 4 + index * 70, rect.Top + 2), new ImmutableSolidColorBrush(curve.Color));
            }
        }
    }

    private static string Format(double value) => value.ToString("0.###", CultureInfo.CurrentCulture);

    private static FormattedText Text(string text, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), 11.0, brush);

    private static void DrawText(DrawingContext context, string text, Point at, IBrush brush) => context.DrawText(Text(text, brush), at);

    // ---- Picking and dragging ----

    private (TimelineKey Key, int Lane)? KeyAt(Point position)
    {
        var lane = LaneAt(position.Y);
        if (lane < 0 || !LaneList[lane].HasKeys || position.X < Gutter)
        {
            return null;
        }

        var hits = LaneList[lane].Keys.Where(key => Math.Abs(FrameX(key.Frame) - position.X) <= KeyHit).ToList();
        return hits.Count == 0 ? null : (hits.OrderBy(key => Math.Abs(FrameX(key.Frame) - position.X)).First(), lane);
    }

    // The selected lane's curve key under the point: its curve, frame and shot
    private (int Curve, int Frame, int Shot)? CurveKeyAt(Point position)
    {
        var lane = SelectedLane;
        if (lane == null || !CurveRect.Inflate(KeyHit).Contains(position))
        {
            return null;
        }

        for (var index = 0; index < lane.Curves.Count; index++)
        {
            var curve = lane.Curves[index];
            foreach (var (frame, value) in curve.Keys.Where(key => key.Frame >= curve.From && key.Frame < curve.To))
            {
                if (Point.Distance(new Point(FrameX(frame), ValueY(value)), position) <= KeyHit)
                {
                    return (index, frame, curve.Shot);
                }
            }
        }

        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var editor = Editor;
        var point = e.GetCurrentPoint(this);
        if (editor == null || !point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        var position = e.GetPosition(this);
        _pressX = position.X;
        _pressFrame = (int)Math.Round(FrameAt(position.X));
        e.Handled = true;
        if (position.Y < RulerHeight)
        {
            if (Math.Abs(position.X - FrameX(Frames)) <= EdgeHit)
            {
                StartDrag(e, DragKind.Length, "Changed the cutscene's length");
                return;
            }

            _drag = DragKind.Scrub;
            e.Pointer.Capture(this);
            editor.Scrub(FrameAt(position.X));
            return;
        }

        if (HasCurves && position.Y >= LanesBottom)
        {
            if (CurveKeyAt(position) is { } curveKey)
            {
                _dragLane = Selection!.Lane;
                _dragIndex = curveKey.Curve;
                _dragFrame = curveKey.Frame;
                _dragShot = curveKey.Shot;
                _curveRange = CurveRange();
                editor.Selection = new TimelineSelection(_dragLane, curveKey.Frame, curveKey.Shot);
                StartDrag(e, DragKind.CurveKey, "Changed a key's value");
                return;
            }

            _drag = DragKind.Scrub;
            e.Pointer.Capture(this);
            editor.Scrub(FrameAt(position.X));
            return;
        }

        var laneIndex = LaneAt(position.Y);
        if (laneIndex < 0)
        {
            return;
        }

        var lane = LaneList[laneIndex];
        if (position.X < Gutter)
        {
            editor.Selection = new TimelineSelection(laneIndex);
            return;
        }

        if (e.ClickCount == 2 && lane.HasKeys)
        {
            editor.AddKey(laneIndex, _pressFrame);
            return;
        }

        if (KeyAt(position) is { } hit)
        {
            _dragLane = hit.Lane;
            _dragFrame = hit.Key.Frame;
            _dragShot = hit.Key.Shot;
            editor.Selection = new TimelineSelection(hit.Lane, hit.Key.Frame, hit.Key.Shot);
            StartDrag(e, DragKind.Key, $"Moved a {lane.Name} key");
            return;
        }

        if (lane.Kind == TimelineLaneKind.Clips)
        {
            foreach (var clip in lane.Clips.Reverse())
            {
                var left = FrameX(clip.Start);
                var right = FrameX(clip.Start + clip.Length);
                if (position.X < left - EdgeHit || position.X > right + EdgeHit)
                {
                    continue;
                }

                _dragLane = laneIndex;
                _dragIndex = clip.Index;
                _clipAtPress = (clip.Start, clip.Length, editor.Data.Actors[lane.Actor].Clips[clip.Index].TrimStart);
                editor.Selection = new TimelineSelection(laneIndex, Clip: clip.Index);
                if (Math.Abs(position.X - right) <= EdgeHit)
                {
                    StartDrag(e, DragKind.ClipEnd, $"Changed {clip.Name}'s length");
                }
                else if (Math.Abs(position.X - left) <= EdgeHit)
                {
                    StartDrag(e, DragKind.ClipStart, $"Trimmed {clip.Name}");
                }
                else
                {
                    StartDrag(e, DragKind.ClipMove, $"Moved {clip.Name}");
                }

                return;
            }
        }

        if (lane.Kind == TimelineLaneKind.Shots)
        {
            for (var i = lane.Shots.Count - 1; i >= 0; i--)
            {
                var shot = lane.Shots[i];
                if (position.X < FrameX(shot.Start) - EdgeHit || position.X > FrameX(shot.End))
                {
                    continue;
                }

                editor.Selection = new TimelineSelection(laneIndex, Shot: shot.Index);
                if (i > 0 && Math.Abs(position.X - FrameX(shot.Start)) <= EdgeHit)
                {
                    _dragIndex = shot.Index;
                    StartDrag(e, DragKind.Cut, $"Moved the cut to {shot.Name}");
                    return;
                }

                editor.Scrub(FrameAt(position.X));
                return;
            }
        }

        editor.Selection = new TimelineSelection(laneIndex);
        _drag = DragKind.Scrub;
        e.Pointer.Capture(this);
        editor.Scrub(FrameAt(position.X));
    }

    private void StartDrag(PointerPressedEventArgs e, DragKind kind, string description)
    {
        _drag = kind;
        Editor!.BeginDrag(description);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var editor = Editor;
        if (editor == null || _drag == DragKind.None)
        {
            UpdateCursor(e.GetPosition(this));
            return;
        }

        var position = e.GetPosition(this);
        var frame = (int)Math.Round(FrameAt(position.X));
        var moved = frame - _pressFrame;
        switch (_drag)
        {
            case DragKind.Scrub:
                editor.Scrub(FrameAt(position.X));
                break;
            case DragKind.Key:
                _dragFrame = editor.MoveKeys(_dragLane, _dragFrame, _dragShot, frame);
                break;
            case DragKind.CurveKey:
                var (min, max) = CurveRange();
                editor.SetKeyValue(_dragLane, _dragIndex, _dragFrame, _dragShot, (float)Math.Clamp(ValueAt(position.Y), min, max));
                break;
            case DragKind.ClipMove:
                editor.MoveClip(LaneList[_dragLane].Actor, _dragIndex, _clipAtPress.Start + moved);
                break;
            case DragKind.ClipStart:
                editor.TrimClipStart(LaneList[_dragLane].Actor, _dragIndex, _clipAtPress.Start + moved, _clipAtPress.Start, _clipAtPress.Length, _clipAtPress.Trim);
                break;
            case DragKind.ClipEnd:
                editor.SetClipLength(LaneList[_dragLane].Actor, _dragIndex, _clipAtPress.Length + moved);
                break;
            case DragKind.Cut:
                editor.MoveCut(_dragIndex, frame);
                break;
            case DragKind.Length:
                editor.SetLength(frame);
                break;
        }
    }

    private void UpdateCursor(Point position)
    {
        var edge = false;
        if (position.Y < RulerHeight)
        {
            edge = Math.Abs(position.X - FrameX(Frames)) <= EdgeHit;
        }
        else if (LaneAt(position.Y) is var index and >= 0 && LaneList[index] is var lane)
        {
            edge = lane.Kind == TimelineLaneKind.Clips && lane.Clips.Any(clip => Math.Abs(position.X - FrameX(clip.Start)) <= EdgeHit || Math.Abs(position.X - FrameX(clip.Start + clip.Length)) <= EdgeHit)
                   || lane.Kind == TimelineLaneKind.Shots && lane.Shots.Skip(1).Any(shot => Math.Abs(position.X - FrameX(shot.Start)) <= EdgeHit);
        }

        Cursor = edge ? new Cursor(StandardCursorType.SizeWestEast) : Cursor.Default;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        EndDrag();
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    private void EndDrag()
    {
        var drag = _drag;
        _drag = DragKind.None;
        _curveRange = null;
        if (drag is not (DragKind.None or DragKind.Scrub))
        {
            Editor?.EndDrag();
        }

        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var editor = Editor;
        if (editor == null)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            editor.Zoom(Math.Pow(1.2, e.Delta.Y), Math.Max(FrameAt(position.X), 0));
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || position.Y < RulerHeight || LaneList.Count * LaneHeight <= LanesBottom - RulerHeight)
        {
            var delta = e.Delta.X != 0 ? e.Delta.X : e.Delta.Y;
            editor.FirstFrame = Math.Max(0, FirstFrame - delta * 60 / Math.Max(PixelsPerFrame, 1e-3));
        }
        else
        {
            var most = Math.Max(0, LaneList.Count * LaneHeight - (LanesBottom - RulerHeight));
            _laneOffset = Math.Clamp(_laneOffset - e.Delta.Y * LaneHeight * 2, 0, most);
            InvalidateVisual();
        }

        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var editor = Editor;
        if (editor == null)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                editor.TogglePlay();
                break;
            case Key.Delete:
                editor.DeleteSelection();
                break;
            case Key.K:
                editor.AddKey();
                break;
            case Key.Left:
                editor.StepFrame(-1);
                break;
            case Key.Right:
                editor.StepFrame(1);
                break;
            case Key.Home:
                editor.Scrub(0);
                break;
            case Key.End:
                editor.Scrub(editor.Data.Frames - 1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
