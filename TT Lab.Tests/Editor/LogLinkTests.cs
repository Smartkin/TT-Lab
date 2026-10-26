using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.Views;

namespace TT_Lab.Tests.Editor;

// The Log's located lines (a compile error) are links: their text a segment of the panel's document that moves with it and goes when the
// trimming takes its line, drawn underlined, and a click opens the code editor at their file, line and column
[Collection(ProjectCollection.Name)]
public sealed class LogLinkTests : IDisposable
{
    private readonly LogViewModel _panel = new(new TestProject.NullEventAggregator(), new ProjectManager());
    private readonly Action<Log.SourceLocation> _open = LogViewModel.OpenLocation;
    private readonly List<Log.SourceLocation> _opened = [];

    public LogLinkTests()
    {
        LogViewModel.OpenLocation = location => _opened.Add(location);
    }

    public void Dispose()
    {
        LogViewModel.OpenLocation = _open;
        LogPanel.Attach(null);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task LocatedLinesAreLinksThatStayOnTheirTextWhileTheLogIsTrimmed()
    {
        LogPanel.Attach(_panel);
        var first = new Log.SourceLocation("/p/engine/src/a.cpp", 3, 4);
        var second = new Log.SourceLocation("/p/engine/src/b.cpp", 12, 0);
        Log.WriteLine("engine/src/a.cpp:3:4: error: first", Log.LogType.Error, first);
        Log.WriteLine("a plain line");
        await WaitUntil(() => _panel.Text.Text.Contains("a plain line"));

        var link = Assert.Single(_panel.Links);
        Assert.Equal(first, link.Location);
        Assert.Equal("engine/src/a.cpp:3:4: error: first", _panel.Text.GetText(link));

        // Past 500 lines the oldest go, their links with them; the others stay on their text
        for (var i = 0; i < 300; i++)
        {
            Log.WriteLine($"line {i}");
        }

        Log.WriteLine("engine/src/b.cpp:12: warning: second", Log.LogType.Warning, second);
        for (var i = 300; i < 600; i++)
        {
            Log.WriteLine($"line {i}");
        }

        await WaitUntil(() => _panel.Text.Text.Contains("line 599"));

        link = Assert.Single(_panel.Links);
        Assert.Equal(second, link.Location);
        Assert.Equal("engine/src/b.cpp:12: warning: second", _panel.Text.GetText(link));
        Assert.EndsWith($"line 599{Environment.NewLine}", _panel.Text.Text);

        _panel.Clear();
        Assert.Empty(_panel.Links);
    }

    [AvaloniaFact]
    public async Task ClickingALinkOpensItsFileAtItsLine()
    {
        var view = new LogView { ViewModel = _panel };
        var window = new Window { Width = 900, Height = 300, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var location = new Log.SourceLocation("/p/engine/src/game/a.cpp", 9, 3);
        Log.WriteLine("engine/src/game/a.cpp:9:3: error: 'g' was not declared in this scope", Log.LogType.Error, location);
        await WaitUntil(() => _panel.Links.Count == 1);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();

        var editor = window.GetVisualDescendants().OfType<TextEditor>().Single();
        var textView = editor.TextArea.TextView;
        textView.EnsureVisualLines();
        var link = _panel.Links.Single();
        var position = textView.GetVisualPosition(new TextViewPosition(_panel.Text.GetLocation(link.StartOffset + 5)), VisualYPosition.LineMiddle) - textView.ScrollOffset;
        var point = textView.TranslatePoint(position, window)!.Value;
        Assert.Contains(textView.ElementGenerators, generator => generator.GetType().Name == "SourceLinkGenerator");

        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);

        Assert.Equal([location], _opened);
        // A plain line isn't a link
        Log.WriteLine("not a link");
        await WaitUntil(() => _panel.Text.Text.Contains("not a link"));
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        textView.EnsureVisualLines();
        var plain = _panel.Text.Text.IndexOf("not a link", StringComparison.Ordinal);
        position = textView.GetVisualPosition(new TextViewPosition(_panel.Text.GetLocation(plain + 2)), VisualYPosition.LineMiddle) - textView.ScrollOffset;
        point = textView.TranslatePoint(position, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Assert.Single(_opened);
        window.Close();
    }
}
