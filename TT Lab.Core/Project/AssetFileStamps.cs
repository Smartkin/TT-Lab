using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace TT_Lab.Project;

/// <summary>
/// How every asset's data file was when TT Lab last read or wrote it, its length and the time it was written, or that TT Lab deleted it (the
/// project's override files), so the project's watcher tells what TT Lab saved itself from what another program changed (a text editor
/// saving a script, Blender exporting a model over its file)
/// </summary>
internal static class AssetFileStamps
{
    // File systems keep write times to their clock's tick (Windows' timer, FAT's 2 seconds): another program writing as many bytes right
    // after TT Lab got the same length and time, so a file written this recently is told apart by its content as well
    internal static readonly TimeSpan SameTickWindow = TimeSpan.FromSeconds(2);

    public static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly ConcurrentDictionary<string, Stamp> Stamps = new(PathComparer);

    // A file TT Lab deleted, which is as recorded while it isn't there
    private static readonly Stamp Deleted = new(-1, default, null);

    private readonly record struct Stamp(long Length, DateTime WriteTime, ulong? Content);

    public static string Normalize(string path) => Path.GetFullPath(path);

    /// <summary>
    /// Whether a file written then can still be written again with the same write time: its length and time don't tell it apart yet
    /// </summary>
    public static bool IsRecent(DateTime writeTime) => DateTime.UtcNow - writeTime < SameTickWindow;

    /// <summary>
    /// What tells the file as it is from what it was before or is later, for what's kept of files read: its length and write time, and its
    /// content while it's recent (<see cref="IsRecent"/>). Taken before the file is read
    /// </summary>
    public static string KeyOf(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            return "-";
        }

        var key = $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
        return IsRecent(file.LastWriteTimeUtc) ? $"{key}:{Hash(path):X}" : key;
    }

    public static void Record(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return;
            }

            var writeTime = file.LastWriteTimeUtc;
            Stamps[Normalize(path)] = new Stamp(file.Length, writeTime, IsRecent(writeTime) ? Hash(path) : null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Records a file TT Lab deleted: it's as recorded until something makes it again
    /// </summary>
    public static void RecordDeleted(string path) => Stamps[Normalize(path)] = Deleted;

    /// <summary>
    /// Whether the file is the one TT Lab last read or wrote, or isn't there since TT Lab deleted it: a file it never did is someone else's
    /// </summary>
    public static bool IsAsRecorded(string path)
    {
        try
        {
            if (!Stamps.TryGetValue(Normalize(path), out var stamp))
            {
                return false;
            }

            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return stamp == Deleted;
            }

            if (stamp.Length != file.Length || stamp.WriteTime != file.LastWriteTimeUtc)
            {
                return false;
            }

            return stamp.Content is not { } content || Hash(path) == content;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// One look at many assets' files, each file asked about once: a chunk's file keeps thousands of them, and a file written a moment ago
    /// is hashed whole for each
    /// </summary>
    internal sealed class Pass
    {
        private readonly Dictionary<string, bool> _known = new(PathComparer);

        public bool IsAsRecorded(string path)
        {
            if (!_known.TryGetValue(path, out var known))
            {
                known = AssetFileStamps.IsAsRecorded(path);
                _known[path] = known;
            }

            return known;
        }
    }

    private static ulong Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(stream));
    }

    public static void Forget(string path) => Stamps.TryRemove(Normalize(path), out _);

    public static void Clear() => Stamps.Clear();
}
