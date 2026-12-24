using Avalonia;
using Avalonia.Threading;

namespace TT_Lab.Tests.Support;

/// <summary>
/// Avalonia's session ends a test by disposing its fonts and running what's still queued after that, so a layout pass the test left (a window
/// changed at its end, a timer come due) throws at the first text it measures. Nothing's wrong with the test, but unhandled it keeps the
/// session from putting its own state back, and every later test has the ended one's dispatcher
/// </summary>
internal static class EndedTests
{
    public static bool IsLayoutWithoutFonts(DispatcherUnhandledExceptionEventArgs e)
    {
        // The session takes the dispatcher's loop away while it runs what's left
        return !e.Dispatcher.SupportsRunLoops && e.Exception is KeyNotFoundException && e.Exception.Message.Contains("fonts:SystemFonts", StringComparison.Ordinal);
    }

    public static AppBuilder WithoutLayoutsOfEndedTests(this AppBuilder builder)
    {
        return builder.AfterSetup(_ => Dispatcher.UIThread.UnhandledException += (_, e) => e.Handled |= IsLayoutWithoutFonts(e));
    }
}
