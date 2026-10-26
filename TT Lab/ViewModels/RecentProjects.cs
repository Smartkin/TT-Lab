using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TT_Lab.ViewModels;

// The folders of the projects opened last, newest first (the Project menu's Open Recent), kept in the settings and saved as soon as they
// change: the settings are only saved when TT Lab closes otherwise
internal static class RecentProjects
{
    private const int MaxRecentProjects = 10;

    public static event Action? Changed;

    public static IReadOnlyList<string> Paths => Preferences.GetPreference<List<string>>(UiPreferences.RecentProjects);

    public static void Add(string path)
    {
        Set(WithRecentlyOpened(Paths, path));
    }

    public static void Remove(string path)
    {
        Set(Paths.Where(recent => !IsSamePath(recent, path)).ToList());
    }

    private static void Set(List<string> recents)
    {
        if (recents.SequenceEqual(Paths))
        {
            return;
        }

        Preferences.SetPreference(UiPreferences.RecentProjects, recents);
        Preferences.Save();
        Changed?.Invoke();
    }

    internal static List<string> WithRecentlyOpened(IEnumerable<string> recents, string path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        return recents.Where(recent => !IsSamePath(recent, path)).Prepend(path).Take(MaxRecentProjects).ToList();
    }

    private static bool IsSamePath(string first, string second)
    {
        return string.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
