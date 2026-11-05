using System;
using System.Reactive;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ReactiveUI;
using TT_Lab.Controls;
using TT_Lab.Converter.Services;
using TT_Lab.Converter.ViewModels;
using TT_Lab.Converter.Views;
using TT_Lab.Hosting;

namespace TT_Lab.Converter;

internal sealed class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        TtLabLook.Apply(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        MainThread.Current = ConverterMainThread.Instance;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // What escapes the UI thread's work is logged and the converter carries on, like TT Lab
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                LogUnexpected(args.Exception);
                args.Handled = true;
            };
            RxApp.DefaultExceptionHandler = Observer.Create<Exception>(LogUnexpected);

            var window = new MainWindow();
            var main = new MainViewModel(new AvaloniaDialogs(window), new GameConverterService());
            window.DataContext = main;
            window.Closed += (_, _) =>
            {
                main.Dispose();
                ConverterSettings.Save();
            };
            main.Start();
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    internal static void LogUnexpected(Exception exception)
    {
        Log.WriteLine($"Something went wrong, the converter endures: {exception.GetType().Name}: {exception.Message}", Log.LogType.Error);
        Log.WriteLine(exception.ToString(), Log.LogType.Debug);
    }
}
