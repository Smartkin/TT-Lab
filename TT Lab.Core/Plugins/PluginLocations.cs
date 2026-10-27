using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Project;

namespace TT_Lab.Plugins;

// Where plugin code may load from: the user's plugins folder (installed plugins, the parts mods carry once they're consented to) and the
// development folders TT_LAB_PLUGIN_DEV names, never a project's folder or a folder in one: a project and a mod name plugins, they never
// bring code that runs. Folders are compared once their links are followed, a link in the plugins folder leading into a project included
internal static class PluginLocations
{
    public const string DevelopmentVariable = "TT_LAB_PLUGIN_DEV";

    private static readonly string[] ProjectFilePatterns = ["*.tson", "*.xson"];
    private const int MostLinks = 40;

    // The relative development folders told, once each
    private static readonly ConcurrentDictionary<string, byte> ToldRelative = new(StringComparer.Ordinal);

    // The development folders, the system's path separator between them
    public static IReadOnlyList<string> DevelopmentFolders() => DevelopmentFolders(Environment.GetEnvironmentVariable(DevelopmentVariable));

    // The folders by their full paths: TT Lab changes its current directory, a relative one is left out with a warning naming it
    internal static IReadOnlyList<string> DevelopmentFolders(string? value)
    {
        var folders = new List<string>();
        foreach (var folder in (value ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Path.IsPathFullyQualified(folder))
            {
                folders.Add(folder);
            }
            else if (ToldRelative.TryAdd(folder, 0))
            {
                Log.WriteLine($"{DevelopmentVariable} names {folder}, which isn't a full path: its plugins aren't loaded, name the folder by its full path " +
                              "(TT Lab changes its current folder)", Log.LogType.Warning);
            }
        }

        return folders;
    }

    // Why the plugin's folder can't load code, none when it can: it has to be in one of the allowed folders, out of the open project's
    // folder and of every folder whose files or ancestors' files are a project's
    public static string? WhyNot(string folder, IReadOnlyList<string> allowed)
    {
        string resolved;
        try
        {
            resolved = Resolve(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return $"its folder {folder} couldn't be followed: {exception.Message}";
        }

        if (ProjectContext.Current is { } project && SafeResolve(project.ProjectPath) is { } projectPath && IsWithin(resolved, projectPath))
        {
            return $"its folder {resolved} is in the open project's folder, plugins never load from a project";
        }

        for (var directory = new DirectoryInfo(resolved); directory != null; directory = directory.Parent)
        {
            if (HoldsProject(directory))
            {
                return $"its folder {resolved} is in a project's folder ({directory.FullName}), plugins never load from a project";
            }
        }

        return allowed.Select(SafeResolve).OfType<string>().Any(root => IsWithin(resolved, root))
            ? null
            : $"its folder {resolved} isn't in the plugins folder or a development folder ({DevelopmentVariable})";
    }

    private static bool HoldsProject(DirectoryInfo directory)
    {
        try
        {
            return directory.Exists && ProjectFilePatterns.Any(pattern => directory.EnumerateFiles(pattern).Any());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? SafeResolve(string folder)
    {
        try
        {
            return Resolve(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // The folder's full path with every link on the way followed
    internal static string Resolve(string folder)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        for (var links = 0; links < MostLinks; links++)
        {
            var linked = FirstLink(path);
            if (linked == null)
            {
                return path;
            }

            var (link, after) = linked.Value;
            var target = link.LinkTarget!;
            var resolved = Path.IsPathRooted(target) ? target : Path.Combine(Path.GetDirectoryName(link.FullName)!, target);
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(after.Length == 0 ? resolved : Path.Combine(resolved, after)));
        }

        throw new IOException($"{folder} leads through more than {MostLinks} links");
    }

    // The first folder on the way to the path that's a link, and what's after it
    private static (FileSystemInfo Link, string After)? FirstLink(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var parts = path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            var info = new DirectoryInfo(current);
            if (info.LinkTarget != null)
            {
                return (info, string.Join(Path.DirectorySeparatorChar, parts.Skip(i + 1)));
            }
        }

        return null;
    }

    // GetRelativePath compares the way the system does, without case on Windows
    private static bool IsWithin(string path, string folder)
    {
        var relative = Path.GetRelativePath(folder, path);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }
}
