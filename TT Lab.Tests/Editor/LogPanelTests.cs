using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;

namespace TT_Lab.Tests.Editor;

// Lines reach the log panel in batches below input and rendering: a dispatcher job and an edit of the panel's text per line ran ahead of
// both, and a few thousand lines a second from a build froze the UI for tens of seconds
[Collection(ProjectCollection.Name)]
public sealed class LogPanelTests : IDisposable
{
    private readonly LogViewModel _panel = new(new TestProject.NullEventAggregator(), new ProjectManager());

    public LogPanelTests()
    {
        LogPanel.Attach(_panel);
    }

    public void Dispose() => LogPanel.Attach(null);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task SpamReachesThePanelInAFewEdits()
    {
        var edits = 0;
        _panel.Text.TextChanged += (_, _) => edits++;

        Parallel.For(0, 4, thread =>
        {
            for (var line = 0; line < 2500; line++)
            {
                Log.WriteLine($"thread {thread} line {line}");
            }
        });
        Log.WriteLine("the last line");
        await WaitUntil(() => _panel.Text.Text.Contains("the last line"));

        Assert.InRange(edits, 1, 10);
        Assert.InRange(_panel.Text.LineCount, 2, 501);
        Assert.EndsWith("the last line" + Environment.NewLine, _panel.Text.Text);
    }

    [AvaloniaFact]
    public async Task ClearingDropsTheLinesNotShownYet()
    {
        Log.WriteLine("before clearing");
        Log.Clear();
        Log.WriteLine("after clearing");
        await WaitUntil(() => _panel.Text.Text.Contains("after clearing"));

        Assert.DoesNotContain("before clearing", _panel.Text.Text);
    }

    // Projects are made and opened without a log panel too, clearing the log threw then. The core's tests have no panel to detach
    [AvaloniaFact]
    public void ClearingWithNoPanelAttachedOnlyTellsTheListeners()
    {
        LogPanel.Attach(null);
        var cleared = 0;
        Action listener = () => cleared++;
        Log.Cleared += listener;
        try
        {
            Log.Clear();
            // What clearing posts to the dispatcher runs within the test
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            Log.Cleared -= listener;
        }

        Assert.Equal(1, cleared);
    }

    // The log tells every line, Debug and Trace ones only go to the session log
    [AvaloniaFact]
    public async Task DebugAndTraceLinesStayOutOfThePanel()
    {
        Log.WriteLine("a debug line", Log.LogType.Debug);
        Log.WriteLine("a trace line", Log.LogType.Trace);
        Log.WriteLine("an info line");
        await WaitUntil(() => _panel.Text.Text.Contains("an info line"));

        Assert.DoesNotContain("a debug line", _panel.Text.Text);
        Assert.DoesNotContain("a trace line", _panel.Text.Text);
    }
}
