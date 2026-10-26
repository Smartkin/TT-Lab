using System;
using System.Linq;
using Avalonia;
using ReactiveUI.Avalonia;

namespace TT_Lab.ModManager;

internal static class Program
{
    // The ModManager's sessions in TT Lab's logs folder (UserFolders.Logs), next to TT Lab's session_*.log
    internal const string LogPrefix = "modmanager";

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains(SelfTest.Switch))
        {
            return SelfTest.Run(Console.Out, SelfTest.PluginsOf(args));
        }

        StartLog();
        ModManagerSettings.Load();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        // Once the windows are gone, before the process ends (Shared/DBusShutdown, TT Lab's too)
        TT_Lab.Util.DBusShutdown.Disconnect();
        return 0;
    }

    // modmanager_*.log, the last 5 of them kept, TT Lab's own sessions left alone
    internal static void StartLog() => Log.StartSession(LogPrefix);

    // Also the visual designer's
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().UseReactiveUI().LogToTrace();
}
