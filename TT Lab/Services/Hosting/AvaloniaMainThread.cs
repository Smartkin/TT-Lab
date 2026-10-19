using System;
using Avalonia;
using Avalonia.Threading;
using TT_Lab.Hosting;

namespace TT_Lab.Services.Hosting;

// Avalonia's UI thread. Invoke only hands work over while an application runs (tests that never start Avalonia run it where it's asked),
// posts always go to the dispatcher
internal sealed class AvaloniaMainThread : IMainThread
{
    public static AvaloniaMainThread Instance { get; } = new();

    private AvaloniaMainThread()
    {
    }

    public bool IsAvailable => Application.Current != null;

    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Invoke(Action action)
    {
        if (IsAvailable && !Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Invoke(action);
            return;
        }

        action();
    }

    public T Invoke<T>(Func<T> function) => IsAvailable && !Dispatcher.UIThread.CheckAccess() ? Dispatcher.UIThread.Invoke(function) : function();

    public void Post(Action action, bool background = false)
    {
        if (background)
        {
            Dispatcher.UIThread.Post(action, DispatcherPriority.Background);
            return;
        }

        Dispatcher.UIThread.Post(action);
    }
}
