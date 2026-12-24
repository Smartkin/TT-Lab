using Avalonia;
using ReactiveUI;
using ReactiveUI.Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using TT_Lab.Tests.Support;

[assembly: AvaloniaTestApplication(typeof(TestApplication))]

namespace TT_Lab.Tests.Support;

/// <summary>
/// Headless application that [AvaloniaFact] tests run in, with the themes the editor's controls need
/// </summary>
public class TestApplication : Application
{
    private static Exception? _thrownAfterTest;

    public override void Initialize()
    {
        DataTemplates.Add(new TT_Lab.Util.ViewLocator());
        TT_Lab.Controls.ComboBoxDropDowns.KeepScrollRequestsInside();
        Styles.Add(new FluentTheme());
        Styles.Add(new Dock.Avalonia.Themes.Simple.DockSimpleTheme());
        Styles.Add(new StyleInclude(new Uri("avares://TT Lab.Tests")) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") });
        Styles.Add(new StyleInclude(new Uri("avares://TT Lab.Tests")) { Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml") });
        Styles.Add(TT_Lab.Controls.ToolTips.FitInWindows());
        Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://TT Lab.Tests")) { Source = new Uri("avares://Nodify/Theme.axaml") });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        TT_Lab.Services.Hosting.CoreWiring.Connect();
        // Editors apply their validation on the main thread scheduler, which is the thread pool unless it's set
        var mainThread = new TestMainThreadScheduler();
        RxApp.MainThreadScheduler = mainThread;
        RxSchedulers.MainThreadScheduler = mainThread;
        Splat.Locator.CurrentMutable.RegisterViewsForViewModels(typeof(TT_Lab.App).Assembly);
        Dispatcher.UIThread.UnhandledException += KeepWhatsThrownAfterTheTest;
        base.OnFrameworkInitializationCompleted();
    }

    // The session ends a test by running what's still queued, its result is set by then. A job throwing there (an editor's background work
    // done once its project closed) kept the session from putting its own state back without a word: every later test had the ended one's
    // dispatcher, no window laid out after showing and the next test that awaited hung. The next test with a project fails with it instead
    private static void KeepWhatsThrownAfterTheTest(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Only while the session runs what's left, its loop taken away
        if (!e.Dispatcher.SupportsRunLoops)
        {
            if (!EndedTests.IsLayoutWithoutFonts(e))
            {
                _thrownAfterTest ??= e.Exception;
            }

            e.Handled = true;
        }
    }

    public static void ThrowWhatTheLastTestLeft()
    {
        if (Interlocked.Exchange(ref _thrownAfterTest, null) is { } thrown)
        {
            throw new InvalidOperationException($"Not this test: one before it left a job that threw once it was over: {thrown}");
        }
    }

    // Skia draws so bitmaps hold their pixels and textures encode to PNG. Inter is the font TT Lab brings (Program): without it the tests'
    // text was as wide as the system's font, and what fits here was trimmed on Ubuntu's
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApplication>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().UseReactiveUI();
}
