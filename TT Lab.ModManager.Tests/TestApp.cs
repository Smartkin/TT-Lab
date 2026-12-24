using Avalonia;
using Avalonia.Headless;
using ReactiveUI.Avalonia;
using TT_Lab.ModManager.Tests;
using TT_Lab.Tests.Support;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace TT_Lab.ModManager.Tests;

// The ModManager's own application, headless: its styles, no window of its own (it has no desktop lifetime). Skia draws, so previews decode
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().UseReactiveUI()
            .WithoutLayoutsOfEndedTests();
}
