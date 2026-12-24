using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Editor;

[Collection(ProjectCollection.Name)]
public sealed class EndedTestsTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly TextBlock _shown = new() { Text = "Shown" };

    // After the jobs a test's end runs: what's queued from here on (by another thread as well) runs once the session disposed its fonts
    public void Dispose()
    {
        _project.Dispose();
        _shown.Text = "Changed";
    }

    // A window still to be laid out then can't measure its text, which isn't the next test's failure: opening its project throws what the
    // test before it left
    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void AWindowLeftToLayOutIsntTheNextTestsFailure(int test)
    {
        new Window { Content = _shown, Width = 300, Height = 100, Title = $"Test {test}" }.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.True(_shown.Bounds.Width > 0);
    }
}
