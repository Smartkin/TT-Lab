using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace TT_Lab.Util;

// Finding the programs TT Lab starts (PCSX2, Blender, the code editor): on the PATH, as a Flatpak, and how a Flatpak gets started with the
// folders it may read
internal static class ProgramSearch
{
    // The first of the names in a folder of the PATH (the environment's unless given), none when no folder has one. Names are tried as they
    // are, Windows' with their extension
    public static string? FindOnPath(string name, string? pathVariable = null) => FindOnPath([name], pathVariable);

    public static string? FindOnPath(IReadOnlyList<string> names, string? pathVariable = null)
    {
        var folders = (pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var folder in folders)
        {
            foreach (var name in names)
            {
                string candidate;
                try
                {
                    candidate = Path.Combine(folder.Trim('"'), name);
                }
                catch (ArgumentException)
                {
                    // A PATH entry of characters no path has
                    continue;
                }

                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    // Whether the Flatpak of the ID is installed for the user (in the home given, the user's otherwise) or the system; the callers ask only on
    // Linux
    public static bool IsFlatpakInstalled(string appId, string? home = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Directory.Exists(Path.Combine(home, ".local/share/flatpak/app", appId)) || Directory.Exists(Path.Combine("/var/lib/flatpak/app", appId));
    }

    // flatpak run with the folders given (--filesystem=<folder>, ":ro" after one read only) and the ID, the program's own arguments added
    // after it
    public static ProcessStartInfo FlatpakStartInfo(string appId, IEnumerable<string> filesystems)
    {
        var info = new ProcessStartInfo("flatpak") { UseShellExecute = false };
        info.ArgumentList.Add("run");
        foreach (var filesystem in filesystems.Distinct(StringComparer.Ordinal))
        {
            info.ArgumentList.Add($"--filesystem={filesystem}");
        }

        info.ArgumentList.Add(appId);
        return info;
    }
}
