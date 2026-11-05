using System;

namespace TT_Lab.Util;

// The folders of what's the user's rather than a project's, shared by TT Lab, the ModManager and the converter: logs, the tools and plugins
// installed, the ModManager's caches and settings, the converter's settings. On Windows they're under %LOCALAPPDATA%\TT Lab, on Linux under the XDG base directories, and
// TT_LAB_TOOLS and TT_LAB_PLUGINS move the tools and the plugins elsewhere. The environment is read on every access, so tests and real
// checks can point them at folders of their own
internal static class UserFolders
{
    public static string Data => Current.Data;

    public static string Logs => Current.Logs;

    public static string Tools => Current.Tools;

    public static string Plugins => Current.Plugins;

    public static string ModManagerData => Current.ModManagerData;

    public static string ModManagerSettingsFile => Current.ModManagerSettingsFile;

    public static string ConverterSettingsFile => Current.ConverterSettingsFile;

    private static Folders Current => For(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows(),
        () => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        () => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal sealed record Folders(string Data, string Logs, string Tools, string Plugins, string ModManagerData, string ModManagerSettingsFile, string ConverterSettingsFile);

    // The folders of an environment, a Windows one or a Linux one whatever system asks (the home and local application data folders only asked
    // for when the variables don't say). Like the XDG specification says of its variables, an empty or relative value is ignored: TT Lab
    // changes its current directory, a relative folder would move with it
    internal static Folders For(Func<string, string?> variable, bool windows, Func<string> home, Func<string> localAppData)
    {
        string data;
        string logs;
        string modManagerData;
        string modManagerSettingsFile;
        string converterSettingsFile;
        if (windows)
        {
            data = Join(true, Absolute(variable("LOCALAPPDATA"), true) ?? localAppData(), "TT Lab");
            logs = Join(true, data, "Logs");
            modManagerData = Join(true, data, "ModManager");
            modManagerSettingsFile = Join(true, modManagerData, "settings.json");
            converterSettingsFile = Join(true, data, "Converter", "settings.json");
        }
        else
        {
            data = Join(false, XdgFolder(variable, "XDG_DATA_HOME", home, ".local", "share"), "tt-lab");
            logs = Join(false, XdgFolder(variable, "XDG_STATE_HOME", home, ".local", "state"), "tt-lab", "logs");
            modManagerData = Join(false, data, "modmanager");
            modManagerSettingsFile = Join(false, XdgFolder(variable, "XDG_CONFIG_HOME", home, ".config"), "tt-lab", "modmanager.json");
            converterSettingsFile = Join(false, XdgFolder(variable, "XDG_CONFIG_HOME", home, ".config"), "tt-lab", "converter.json");
        }

        var tools = Absolute(variable("TT_LAB_TOOLS"), windows) ?? Join(windows, data, "tools");
        var plugins = Absolute(variable("TT_LAB_PLUGINS"), windows) ?? Join(windows, data, "plugins");
        return new Folders(data, logs, tools, plugins, modManagerData, modManagerSettingsFile, converterSettingsFile);
    }

    private static string XdgFolder(Func<string, string?> variable, string name, Func<string> home, params string[] underHome)
    {
        return Absolute(variable(name), false) ?? Join(false, home(), underHome);
    }

    // The value without the separators at its end (a root keeps its own), or null when it isn't an absolute path of that system
    private static string? Absolute(string? value, bool windows)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        int rootLength;
        if (!windows)
        {
            rootLength = value[0] == '/' ? 1 : 0;
        }
        else if (value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && IsSeparator(value[2], true))
        {
            rootLength = 3;
        }
        else
        {
            rootLength = value.Length >= 2 && IsSeparator(value[0], true) && IsSeparator(value[1], true) ? 2 : 0;
        }

        if (rootLength == 0)
        {
            return null;
        }

        var end = value.Length;
        while (end > rootLength && IsSeparator(value[end - 1], windows))
        {
            end--;
        }

        return value[..end];
    }

    private static bool IsSeparator(char character, bool windows)
    {
        return character == '/' || windows && character == '\\';
    }

    // Joined with the system's separator, the folder's own separators at its end left out
    private static string Join(bool windows, string folder, params string[] names)
    {
        var separator = windows ? '\\' : '/';
        var end = folder.Length;
        while (end > 1 && IsSeparator(folder[end - 1], windows))
        {
            end--;
        }

        var joined = folder[..end];
        foreach (var name in names)
        {
            joined = joined.Length == 0 || IsSeparator(joined[^1], windows) ? joined + name : joined + separator + name;
        }

        return joined;
    }
}
