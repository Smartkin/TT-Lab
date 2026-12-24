using Avalonia;
using Avalonia.Headless;
using ReactiveUI.Avalonia;
using TT_Lab.Converter.Tests;
using TT_Lab.Tests.Support;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace TT_Lab.Converter.Tests;

// The converter's own application, headless: its styles, no window of its own (it has no desktop lifetime)
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().UseReactiveUI()
            .WithoutLayoutsOfEndedTests();
}
