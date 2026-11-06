using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Project;

namespace TT_Lab.Util;

/// <summary>
/// Paths with their symbolic links followed, for telling whether two paths are the same place
/// </summary>
internal static class RealPaths
{
    // Links leading to each other never end, realpath gives up after as many on Linux
    private const int MostLinks = 40;

    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    /// <summary>
    /// The path with every link along it followed, a link's target's folders included, and what comes after the last folder that's there kept as
    /// it is: a file reached through a link to its folder is that file, whether it's there yet or not
    /// </summary>
    public static string Of(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var current = root;
        var parts = new Stack<string>(PartsOf(full, root).Reverse());
        var links = 0;
        while (parts.TryPop(out var part))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }

            var next = Path.Combine(current, part);
            if (TargetOf(next) is not { } target || ++links > MostLinks)
            {
                current = next;
                continue;
            }

            var targetRoot = Path.GetPathRoot(target) ?? string.Empty;
            foreach (var targetPart in PartsOf(target, targetRoot).Reverse())
            {
                parts.Push(targetPart);
            }

            if (targetRoot.Length > 0)
            {
                current = Path.GetPathRoot(Path.GetFullPath(target, current)) ?? current;
            }
        }

        return current;
    }

    /// <summary>
    /// Whether both paths lead to one place, as far as they can be told apart
    /// </summary>
    public static bool IsSameFile(string path, string other)
    {
        try
        {
            return AssetFileStamps.PathComparer.Equals(Of(path), Of(other));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static IEnumerable<string> PartsOf(string path, string root) => path[root.Length..].Split(Separators, StringSplitOptions.RemoveEmptyEntries);

    private static string? TargetOf(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
