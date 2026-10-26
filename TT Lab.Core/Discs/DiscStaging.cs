using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using TT_Lab.Libraries;

namespace TT_Lab.Discs;

/// <summary>
/// The folder a disc image is made of: the disc's files linked into it (copied where the file system can't link them), and the files put
/// in place of some of them or written there. A write into a linked file would go into the disc's, so nothing is written through a link:
/// what takes a staged file's place is a file of its own made next to it, the staged one is taken away and the new one moved in. Paths are
/// matched without case, the consoles' file systems don't tell names apart
/// </summary>
internal static class DiscStaging
{
    /// <summary>
    /// What a <see cref="Sync(string, string, IReadOnlyCollection{string}, CancellationToken)"/> did: the files it linked, copied where
    /// linking failed and removed, and the ones that were up to date
    /// </summary>
    internal sealed record SyncResult(int Linked, int Copied, int Removed, int Unchanged);

    /// <summary>
    /// Makes the staging folder the source's: every file linked, copied where linking fails and the size or write time differ, and what the
    /// source no longer has removed
    /// </summary>
    public static SyncResult Sync(string sourceFolder, string stagingFolder, CancellationToken ct = default) => Sync(sourceFolder, stagingFolder, [], ct);

    /// <summary>
    /// Makes the staging folder the source's but for the paths given ('/' or '\' between their folders, any case): what's about to be put
    /// in their place, which keeps what the staging folder has there meanwhile, whatever the source has
    /// </summary>
    public static SyncResult Sync(string sourceFolder, string stagingFolder, IReadOnlyCollection<string> replaced, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var source = FullPath(sourceFolder);
        var staging = FullPath(stagingFolder);
        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException($"{source} isn't there to be staged");
        }

        // Removing what the source doesn't have would take the disc's own files away
        if (Overlap(source, staging))
        {
            throw new ArgumentException($"The staging folder {staging} can't be the disc's folder {source}, in it or around it");
        }

        // Every path is worked out before anything changes: a staged name of another case is kept, a second one in another case goes
        var names = new Names();
        var leftAlone = replaced.Select(KeyOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Select(file => (Source: file, Relative: Path.GetRelativePath(source, file)))
            .Where(file => !leftAlone.Contains(KeyOf(file.Relative)))
            .Select(file => (file.Source, Staged: names.Resolve(staging, file.Relative)))
            .ToList();
        var folders = Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories)
            .Select(folder => names.Resolve(staging, Path.GetRelativePath(source, folder)))
            .ToHashSet(StringComparer.Ordinal);
        var wanted = files.Select(file => file.Staged).Concat(replaced.Select(path => names.Resolve(staging, path))).ToHashSet(StringComparer.Ordinal);

        var removed = 0;
        if (Directory.Exists(staging))
        {
            foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Where(file => !wanted.Contains(file)).ToList())
            {
                ct.ThrowIfCancellationRequested();
                Remove(file);
                removed++;
            }

            // The deepest first, a folder holding only empty folders is empty once they're gone
            foreach (var folder in Directory.EnumerateDirectories(staging, "*", SearchOption.AllDirectories).OrderByDescending(folder => folder.Length).ToList())
            {
                if (!folders.Contains(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    Directory.Delete(folder);
                }
            }
        }

        Directory.CreateDirectory(staging);
        foreach (var folder in folders)
        {
            Directory.CreateDirectory(folder);
        }

        var (linked, copied, unchanged) = (0, 0, 0);
        foreach (var (file, staged) in files)
        {
            ct.ThrowIfCancellationRequested();
            switch (Stage(file, staged))
            {
                case Outcome.Linked:
                    linked++;
                    break;
                case Outcome.Copied:
                    copied++;
                    break;
                default:
                    unchanged++;
                    break;
            }
        }

        return new SyncResult(linked, copied, removed, unchanged);
    }

    /// <summary>
    /// The staged entry of the path ('/' or '\' between its folders) matched without case, folder by folder: where one isn't there, the
    /// rest of the path as given
    /// </summary>
    public static string PathFor(string stagingFolder, string relativePath) => new Names().Resolve(FullPath(stagingFolder), relativePath);

    /// <summary>
    /// Puts the file in the staged entry's place, linked or copied like <see cref="Sync(string, string, CancellationToken)"/> does, whether
    /// it changed anything: the entry that's that file already (or a copy of its size and write time where it can't be linked) stays
    /// </summary>
    public static bool Replace(string stagingFolder, string relativePath, string sourceFile)
    {
        var source = Path.GetFullPath(sourceFile);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"{source} isn't there to be put in place of {relativePath}", source);
        }

        return Stage(source, PathFor(stagingFolder, relativePath)) != Outcome.Unchanged;
    }

    /// <summary>
    /// Writes a file of its own in the staged entry's place: the stream is a file next to it, moved over it once the write returns. A write
    /// that throws leaves the staged entry as it was
    /// </summary>
    public static void Write(string stagingFolder, string relativePath, Action<Stream> write)
    {
        var destination = PathFor(stagingFolder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = TemporaryFor(destination);
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
            }

            MoveIn(temporary, destination);
        }
        catch
        {
            RemoveLeftover(temporary);
            throw;
        }
    }

    private enum Outcome
    {
        Unchanged,
        Linked,
        Copied
    }

    // The staged entry made the source's file: left as it is when it's that file (or, where the system can't tell or can't link it, a copy
    // of its size and time), else a link or a copy made next to it moved over it
    private static Outcome Stage(string source, string staged)
    {
        var existing = new FileInfo(staged);
        var upToDateCopy = false;
        if (existing.Exists)
        {
            var same = HardLinks.AreSameFile(source, staged);
            if (same == true)
            {
                return Outcome.Unchanged;
            }

            var sourceInfo = new FileInfo(HardLinks.FinalTarget(source));
            upToDateCopy = existing.Length == sourceInfo.Length && existing.LastWriteTimeUtc == sourceInfo.LastWriteTimeUtc;
            if (same == null && upToDateCopy)
            {
                return Outcome.Unchanged;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        var temporary = TemporaryFor(staged);
        try
        {
            if (HardLinks.TryLink(source, temporary))
            {
                MoveIn(temporary, staged);
                return Outcome.Linked;
            }

            if (upToDateCopy)
            {
                return Outcome.Unchanged;
            }

            HardLinks.CopyKeepingTime(source, temporary);
            MoveIn(temporary, staged);
            return Outcome.Copied;
        }
        catch
        {
            RemoveLeftover(temporary);
            throw;
        }
    }

    // Next to the file it takes the place of, hidden: one left by a build that stopped is removed by the next sync
    private static string TemporaryFor(string path) => Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

    // The entry there is taken away and the file moved in under its name: moved over it, the entry's other names would keep their file
    // either way, but Windows doesn't move over a read-only file
    private static void MoveIn(string temporary, string destination)
    {
        Remove(destination);
        File.Move(temporary, destination);
    }

    // A linked file of the disc can be read-only (copied off a disc on Windows): its name goes, the attribute stays the disc's file's
    private static void Remove(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
            return;
        }

        HardLinks.Unlink(path);
    }

    // What a write that stopped left next to the staged entry, which the next sync takes away: the error that stopped it is what's told
    private static void RemoveLeftover(string path)
    {
        try
        {
            Remove(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string FullPath(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static bool Overlap(string first, string second)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return Within(first, second, comparison) || Within(second, first, comparison);
    }

    private static bool Within(string inner, string outer, StringComparison comparison)
    {
        return inner.Equals(outer, comparison) || inner.StartsWith(outer + Path.DirectorySeparatorChar, comparison);
    }

    private static string KeyOf(string relativePath) => string.Join('/', SegmentsOf(relativePath));

    private static string[] SegmentsOf(string relativePath)
    {
        var segments = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (Path.IsPathRooted(relativePath) || segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
        {
            throw new ArgumentException($"{relativePath} isn't a path of a file in the disc", nameof(relativePath));
        }

        return segments;
    }

    // The names in each folder, read once: every path worked out asked the file system for every folder on its way
    private sealed class Names
    {
        private readonly Dictionary<string, List<string>?> _folders = new(StringComparer.Ordinal);

        public string Resolve(string root, string relativePath)
        {
            var current = root;
            var found = true;
            foreach (var segment in SegmentsOf(relativePath))
            {
                var name = found ? Find(current, segment) : null;
                found = name != null;
                current = Path.Combine(current, name ?? segment);
            }

            return current;
        }

        private string? Find(string folder, string name)
        {
            if (!_folders.TryGetValue(folder, out var names))
            {
                names = Directory.Exists(folder) ? Directory.EnumerateFileSystemEntries(folder).Select(entry => Path.GetFileName(entry)).ToList() : null;
                _folders[folder] = names;
            }

            return names?.Find(entry => entry == name) ?? names?.Find(entry => entry.Equals(name, StringComparison.OrdinalIgnoreCase));
        }
    }
}
