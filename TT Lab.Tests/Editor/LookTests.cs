using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Themes.Simple;

namespace TT_Lab.Tests.Editor;

// TT Lab's look is the ModManager's too (Shared/Look, compiled into both): App.axaml includes it before the themes of TT Lab's own controls,
// TtLabLook.Apply sets the dark variant and the tooltips' style, and the shell's text is the shared main window's. The tests' application
// has its own themes, so the app's are loaded here
public sealed class LookTests
{
    [AvaloniaFact]
    public void TheAppHasTheSharedLookFirst()
    {
        // Its XAML is loaded where the XAML compiler rewrote the loader's call
        var app = new App();
        app.Initialize();

        Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);
        var look = Assert.IsAssignableFrom<Styles>(app.Styles[0] is StyleInclude include ? include.Loaded : app.Styles[0]);
        Assert.IsType<FluentTheme>(look[0]);
        Assert.IsType<SimpleTheme>(look[1]);
        Assert.IsType<Dock.Avalonia.Themes.Simple.DockSimpleTheme>(app.Styles[1]);
        Assert.Contains(app.Styles, style => style is Styles styles && styles.OfType<Style>().Any(s => s.Selector?.ToString() == "ToolTip"));

        var mainWindow = Assert.IsAssignableFrom<Styles>(AvaloniaXamlLoader.Load(new Uri("avares://TT Lab/Look/MainWindow.axaml")));
        var text = Assert.IsType<Style>(Assert.Single(mainWindow));
        Assert.Equal("TextBlock", text.Selector!.ToString());
        Assert.Equal(14.0, Assert.IsType<Setter>(Assert.Single(text.Setters)).Value);
    }
}
