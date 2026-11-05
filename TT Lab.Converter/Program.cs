using System;
using Avalonia;
using ReactiveUI.Avalonia;

namespace TT_Lab.Converter;

internal static class Program
{
    // The converter's sessions in TT Lab's logs folder (UserFolders.Logs), next to TT Lab's session_*.log
    internal const string LogPrefix = "converter";

    // Started plainly it's the window, with arguments it runs in the terminal so a launcher or a script can call it
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            ParentConsole.Attach();
            return CommandLine.Run(args, Console.Out, Console.Error);
        }

        StartLog();
        ConverterSettings.Load();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        // Once the windows are gone, before the process ends (Shared/DBusShutdown, TT Lab's too)
        TT_Lab.Util.DBusShutdown.Disconnect();
        return 0;
    }

    // converter_*.log, the last 5 of them kept, the other programs' sessions left alone
    internal static void StartLog() => Log.StartSession(LogPrefix);

    // Also the visual designer's
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().UseReactiveUI().LogToTrace();
}
