using System.Collections.Concurrent;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;

namespace TT_Lab.Tests;

// The log is the core's, what shows its lines (TT Lab's Log panel) listens to it
[Collection(ProjectCollection.Name)]
public sealed class LogTests
{
    // Every line of every type is told on the thread that wrote it, the log panel leaves out Debug and Trace itself
    [Fact]
    public void LinesAreToldOnTheThreadWritingThem()
    {
        var marker = Guid.NewGuid().ToString("N");
        var told = new ConcurrentQueue<(string Line, Log.LogType Type, int Thread)>();
        Action<string, Log.LogType> listener = (line, type) => told.Enqueue((line, type, Environment.CurrentManagedThreadId));
        Log.LineWritten += listener;
        try
        {
            Log.WriteLine($"{marker} trace", Log.LogType.Trace);
            Log.WriteLine($"{marker} warning", Log.LogType.Warning);
        }
        finally
        {
            Log.LineWritten -= listener;
        }

        var ours = told.Where(entry => entry.Line.Contains(marker)).ToList();
        Assert.Equal([Log.LogType.Trace, Log.LogType.Warning], ours.Select(entry => entry.Type));
        Assert.All(ours, entry => Assert.Equal(Environment.CurrentManagedThreadId, entry.Thread));
        Assert.StartsWith("[Warning]", ours[1].Line);
        Assert.EndsWith($": {marker} warning", ours[1].Line);
    }

    // Projects are made and opened without a log panel too, clearing the log threw then
    [Fact]
    public void ClearingWithoutAPanelOnlyTellsItsListeners()
    {
        LogPanel.Attach(null);
        var cleared = 0;
        Action listener = () => cleared++;
        Log.Cleared += listener;
        try
        {
            Log.Clear();
        }
        finally
        {
            Log.Cleared -= listener;
        }

        Assert.Equal(1, cleared);
    }

    // Every program using the core keeps its session logs in the same folder, each one only lets go of the old logs of its own prefix
    [Fact]
    public void OldSessionLogsOfOtherPrefixesStay()
    {
        var folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var sessions = Enumerable.Range(1, 7).Select(day => $"session_2026-10-{day:00}_12-00-00_100.log").ToList();
            var others = Enumerable.Range(1, 7).Select(day => $"modmanager_2026-10-{day:00}_12-00-00_200.log").ToList();
            foreach (var name in sessions.Concat(others))
            {
                File.WriteAllText(Path.Combine(folder, name), name);
            }

            Log.DeleteOldSessionLogs(folder, "session");

            // The newest of the prefix stay, with room for the session being started
            Assert.Equal(others.Concat(sessions.TakeLast(4)), Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
