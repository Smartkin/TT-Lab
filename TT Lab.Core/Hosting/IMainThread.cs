using System;

namespace TT_Lab.Hosting;

// The thread the hosting program's UI runs on, where the core hands what has to run there (the project tree's sync, the assets made for
// Blender's models). Without one (a program with no UI, the core's tests) everything runs where it's asked
internal interface IMainThread
{
    // Whether there's a main thread to hand work to
    bool IsAvailable { get; }

    bool CheckAccess();

    // Runs it on the main thread and waits for it, right away when that's the thread asking or there's none
    void Invoke(Action action);

    T Invoke<T>(Func<T> function);

    // Runs it on the main thread later, background work after input and rendering
    void Post(Action action, bool background = false);
}

internal sealed class InlineMainThread : IMainThread
{
    public static InlineMainThread Instance { get; } = new();

    private InlineMainThread()
    {
    }

    public bool IsAvailable => false;

    public bool CheckAccess() => true;

    public void Invoke(Action action) => action();

    public T Invoke<T>(Func<T> function) => function();

    public void Post(Action action, bool background = false) => action();
}

// The host sets its own as it starts (TT Lab's CoreWiring)
internal static class MainThread
{
    public static IMainThread Current { get; set; } = InlineMainThread.Instance;
}
