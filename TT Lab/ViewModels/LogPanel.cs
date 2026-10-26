using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Avalonia.Threading;
using AvaloniaEdit.Document;

namespace TT_Lab.ViewModels;

// A located line's text in the Log panel (Log.SourceLocation): a link to its file at its line. The panel's document moves it with the text
// and the trimming of old lines leaves it empty, then it goes
internal sealed class SourceLinkSegment : TextSegment
{
    public required Log.SourceLocation Location { get; init; }
}

// What the log writes reaches the Log panel through here, the session log has every line
internal static class LogPanel
{
    private const int MaxLines = 500;
    // Lines wait for the panel and go in together, below input and rendering: a dispatcher job and an edit of the panel's text per
    // line ran ahead of both, a few thousand lines a second froze the UI for tens of seconds
    private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(100);
    private static readonly Queue<(string Line, Log.SourceLocation? Location)> PendingLines = new();
    private static readonly object PendingLock = new();
    private static readonly Stopwatch SinceFlush = Stopwatch.StartNew();
    private static LogViewModel? panel;
    private static bool isFlushScheduled;

    static LogPanel()
    {
        Log.EntryWritten += OnEntryWritten;
        Log.Cleared += OnCleared;
    }

    // A flush posted to a dispatcher that went away never runs (the tests' sessions make the dispatcher again between tests, a project
    // opened in the background logs past its test's end): a panel attached schedules one again with the next line
    public static void Attach(LogViewModel? log)
    {
        lock (PendingLock)
        {
            panel = log;
            isFlushScheduled = false;
        }
    }

    private static void OnEntryWritten(string line, Log.LogType type, Log.SourceLocation? location)
    {
        if (type is Log.LogType.Debug or Log.LogType.Trace || panel == null)
        {
            return;
        }

        lock (PendingLock)
        {
            PendingLines.Enqueue((line, location));
            // The panel shows the last lines, the session log has them all
            if (PendingLines.Count > MaxLines)
            {
                PendingLines.Dequeue();
            }

            if (isFlushScheduled)
            {
                return;
            }

            isFlushScheduled = true;
        }

        Dispatcher.UIThread.Post(ScheduleFlush, DispatcherPriority.Background);
    }

    private static void OnCleared()
    {
        lock (PendingLock)
        {
            PendingLines.Clear();
        }

        // The panel that had the lines, another one attached meanwhile only gets what's written after
        var shown = panel;
        if (shown != null)
        {
            Dispatcher.UIThread.Post(shown.Clear);
        }
    }

    private static void ScheduleFlush()
    {
        var wait = FlushInterval - SinceFlush.Elapsed;
        if (wait > TimeSpan.Zero)
        {
            DispatcherTimer.RunOnce(FlushPendingLines, wait, DispatcherPriority.Background);
            return;
        }

        FlushPendingLines();
    }

    private static void FlushPendingLines()
    {
        (string Line, Log.SourceLocation? Location)[] lines;
        lock (PendingLock)
        {
            lines = PendingLines.ToArray();
            PendingLines.Clear();
            isFlushScheduled = false;
        }

        SinceFlush.Restart();
        var shown = panel;
        if (shown == null || lines.Length == 0)
        {
            return;
        }

        // One edit for all of them, the panel highlights and scrolls after every edit
        var document = shown.Text;
        var trimmed = false;
        document.BeginUpdate();
        try
        {
            var offset = document.TextLength;
            document.Insert(offset, string.Join(Environment.NewLine, lines.Select(entry => entry.Line)) + Environment.NewLine);
            // A located line's text is its link, after the type and time
            foreach (var (line, location) in lines)
            {
                if (location is { } at)
                {
                    var start = Log.TextStart(line);
                    shown.Links.Add(new SourceLinkSegment { StartOffset = offset + start, Length = line.Length - start, Location = at });
                }

                offset += line.Length + Environment.NewLine.Length;
            }

            if (document.LineCount > MaxLines)
            {
                document.Remove(0, document.GetLineByNumber(document.LineCount - MaxLines + 1).Offset);
                trimmed = true;
            }
        }
        finally
        {
            document.EndUpdate();
        }

        if (trimmed)
        {
            foreach (var gone in shown.Links.Where(link => link.Length == 0).ToList())
            {
                shown.Links.Remove(gone);
            }

            shown.CaretOffset = document.TextLength;
        }
    }
}
