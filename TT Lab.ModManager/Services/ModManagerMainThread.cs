using System;
using Avalonia;
using Avalonia.Threading;
using TT_Lab.Hosting;

namespace TT_Lab.ModManager.Services;

// Avalonia's UI thread, where the core hands what has to run there. Invoke only hands work over while the application runs, posts always go
// to the dispatcher
internal sealed class ModManagerMainThread : IMainThread
{
    public static ModManagerMainThread Instance { get; } = new();

    private ModManagerMainThread()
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
        Dispatcher.UIThread.Post(action, background ? DispatcherPriority.Background : DispatcherPriority.Default);
    }
}
