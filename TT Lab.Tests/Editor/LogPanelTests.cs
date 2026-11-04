using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Labs.Gif;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.Project;
using TT_Lab.Project.Messages;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.Views;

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

    // A GifImage asks the compositor for the next frame for as long as it's in the visual tree, hidden or not, and every frame went over
    // every control TT Lab had: the panel's easter egg kept the render thread busy all the time, a big blueprint's canvas at every frame
    [AvaloniaFact]
    public async Task TheEasterEggIsOnlyMadeWhileItShows()
    {
        var silly = Preferences.GetPreference<bool>(UiPreferences.SillinessEnabled);
        Preferences.SetPreference(UiPreferences.SillinessEnabled, true);
        var projects = new ProjectManager();
        var panel = new LogViewModel(new TestProject.NullEventAggregator(), projects);
        var window = new Window { Width = 600, Height = 300, Content = new LogView { DataContext = panel } };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.GetVisualDescendants().OfType<GifImage>());

            projects.IsCreatingProject = true;
            await panel.HandleAsync(new ProjectManagerMessage(nameof(ProjectManager.IsCreatingProject)), CancellationToken.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(window.GetVisualDescendants().OfType<GifImage>());

            projects.IsCreatingProject = false;
            await panel.HandleAsync(new ProjectManagerMessage(nameof(ProjectManager.IsCreatingProject)), CancellationToken.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.GetVisualDescendants().OfType<GifImage>());
        }
        finally
        {
            window.Close();
            Preferences.SetPreference(UiPreferences.SillinessEnabled, silly);
        }
    }
}
