using System;
using System.Reactive;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ReactiveUI;
using TT_Lab.Controls;
using TT_Lab.Hosting;
using TT_Lab.ModManager.Services;
using TT_Lab.ModManager.ViewModels;
using TT_Lab.ModManager.Views;

namespace TT_Lab.ModManager;

internal sealed class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        TtLabLook.Apply(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        MainThread.Current = ModManagerMainThread.Instance;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // What escapes the UI thread's work is logged and the ModManager carries on, like TT Lab
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                LogUnexpected(args.Exception);
                args.Handled = true;
            };
            RxApp.DefaultExceptionHandler = Observer.Create<Exception>(LogUnexpected);

            var window = new MainWindow();
            var main = new MainViewModel(new AvaloniaDialogs(window));
            window.DataContext = main;
            window.Closed += (_, _) =>
            {
                main.Dispose();
                ModManagerSettings.Save();
            };
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    internal static void LogUnexpected(Exception exception)
    {
        Log.WriteLine($"Something went wrong, the ModManager endures: {exception.GetType().Name}: {exception.Message}", Log.LogType.Error);
        Log.WriteLine(exception.ToString(), Log.LogType.Debug);
    }
}
