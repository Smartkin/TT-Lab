using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Themes.Simple;
using Avalonia.Threading;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.ModManager.Views;

namespace TT_Lab.ModManager.Tests;

// The ModManager looks like TT Lab: it has TT Lab's look from Shared/Look (the dark variant, Fluent's resources under the Simple theme's
// controls, tooltips fitting their windows), its main window TT Lab's main window's text and its badges the project tree's
[Collection(ModManagerCollection.Name)]
public sealed class LookTests : IDisposable
{
    private readonly TestEnvironment _environment = new();
    private MainViewModel? _main;

    public void Dispose()
    {
        _main?.Dispose();
        _environment.Dispose();
    }

    [AvaloniaFact]
    public void TheModManagerHasTtLabsLook()
    {
        var application = Application.Current!;
        Assert.Equal(ThemeVariant.Dark, application.RequestedThemeVariant);
        var look = Assert.IsAssignableFrom<Styles>(application.Styles[0] is StyleInclude include ? include.Loaded : application.Styles[0]);
        Assert.IsType<FluentTheme>(look[0]);
        Assert.IsType<SimpleTheme>(look[1]);
        Assert.Contains(application.Styles, style => style is Styles styles && styles.OfType<Style>().Any(s => s.Selector?.ToString() == "ToolTip"));

        _main = new MainViewModel(new LibraryTests.Dialogs());
        var window = new MainWindow { DataContext = _main };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Equal(14, window.FindControl<TextBlock>("PlanStatus")!.FontSize);
        window.Close();

        var text = new TextBlock { Text = "Engine" };
        var badge = new Border { Classes = { "Badge" }, Child = text };
        var other = new Window { Content = badge };
        other.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Color.Parse("#5A5A5A"), Assert.IsAssignableFrom<ISolidColorBrush>(badge.Background).Color);
        Assert.Equal(10, text.FontSize);
        other.Close();
    }
}
