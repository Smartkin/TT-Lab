using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;

namespace TT_Lab.Util;

internal enum LinkPolicy
{
    Refuse,
    // Symbolic links stay links on Linux and are copies of what they lead to on Windows (making a link needs a privilege there), a tar's
    // hard links are copies of their file everywhere
    Keep
}

// MaxEntries and MaxTotalBytes count the copies links are where they're copies. MaxRatio is uncompressed over compressed bytes: everything
// written, the copies too, over the archive's size (a zip's whole file, what's been read of a tar.gz so far, whose tar is held to it as well:
// the reader takes an extended header into memory), and each entry's of a zip. Nothing is held to it up to SafeExtraction.RatioFloorBytes: a
// small file of one byte over and over compresses past any ratio, many of them are held to the archive's
internal readonly record struct ExtractionLimits(int MaxEntries, long MaxTotalBytes, int MaxRatio)
{
    public static ExtractionLimits None => new(int.MaxValue, long.MaxValue, int.MaxValue);
}

internal enum ExtractionRefusal
{
    AbsolutePath,
    LeavesFolder,
    InvalidName,
    LinksRefused,
    LinkLeavesFolder,
    BrokenLink,
    ThroughLink,
    SamePath,
    SpecialFile,
    TooManyEntries,
    TooLarge,
    RatioTooHigh,
    NoSingleTopFolder
}

// An IOException like the disk's failures (an archive that doesn't read is the reader's InvalidDataException)
internal sealed class ExtractionRefusedException : IOException
{
    public ExtractionRefusedException(ExtractionRefusal reason, string entry, string message) : base(message)
    {
        Reason = reason;
        Entry = entry;
    }

    public ExtractionRefusal Reason { get; }

    // The entry's name as the archive has it, empty for the archive as a whole
    public string Entry { get; }
}

internal enum ArchiveFormat
{
    Zip,
    TarGz
}

// Archives TT Lab can't trust (mods, plugins, downloaded tools) extracted into a folder they can't leave: no absolute paths, no '..', no links
// leading out of the folder or written through, within limits of entries, bytes and compression. Both separators split a name and a link's
// target whatever the system, so an archive extracts the same way everywhere, and Unix modes are kept as far as the umask lets them.
// Everything goes into <destination>.partial, which becomes the destination once it's all there: a refused, failed or cancelled extraction
// leaves neither, and a destination that's there already is left alone (the caller decides whether to delete it first)
internal static class SafeExtraction
{
    internal const long RatioFloorBytes = 1 << 20;

    public static void ExtractZip(Stream zip, string destination, ExtractionLimits limits, LinkPolicy links = LinkPolicy.Refuse, bool stripSingleTopFolder = false,
        CancellationToken cancellationToken = default)
    {
        Extract(ArchiveFormat.Zip, zip, destination, limits, links, stripSingleTopFolder, OperatingSystem.IsWindows(), cancellationToken);
    }

    public static void ExtractTarGz(Stream tarGz, string destination, ExtractionLimits limits, LinkPolicy links = LinkPolicy.Refuse, bool stripSingleTopFolder = false,
        CancellationToken cancellationToken = default)
    {
        Extract(ArchiveFormat.TarGz, tarGz, destination, limits, links, stripSingleTopFolder, OperatingSystem.IsWindows(), cancellationToken);
    }

    // copyLinks makes symbolic links the copies Windows gets on any system (the tests' way to Windows' behaviour)
    internal static void Extract(ArchiveFormat format, Stream archive, string destination, ExtractionLimits limits, LinkPolicy links, bool stripSingleTopFolder,
        bool copyLinks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (limits.MaxEntries < 0 || limits.MaxTotalBytes < 0 || limits.MaxRatio < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), limits, "Limits can't be negative and the ratio is at least 1");
        }

        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Path.GetDirectoryName(target) == null)
        {
            throw new ArgumentException($"{destination} is a root, an archive is extracted into a folder of its own", nameof(destination));
        }

        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException($"{target} is there already");
        }

        var partial = target + ".partial";
        // Left by an extraction that never finished
        if (!DeleteTree(partial))
        {
            throw new IOException($"{partial}, left by an earlier extraction, couldn't be deleted");
        }

        Directory.CreateDirectory(partial);
        try
        {
            var extraction = new Extraction(partial, limits, links, stripSingleTopFolder, copyLinks, cancellationToken);
            if (format == ArchiveFormat.TarGz)
            {
                extraction.ReadTarGz(archive);
            }
            else if (archive.CanSeek)
            {
                extraction.ReadZip(archive);
            }
            else
            {
                // ZipArchive reads a stream it can't seek in into memory, and a mod can be gigabytes
                using var file = new FileStream(partial + ".zip", FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
                archive.CopyTo(file);
                file.Position = 0;
                extraction.ReadZip(file);
            }

            extraction.Finish();
            MoveIntoPlace(partial, target);
        }
        catch
        {
            DeleteTree(partial);
            throw;
        }
    }

    private static void MoveIntoPlace(string partial, string destination)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(partial, destination);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && OperatingSystem.IsWindows() && attempt < 20 &&
                                              !Directory.Exists(destination) && !File.Exists(destination))
            {
                // A virus scanner can hold a file it was handed open for a moment, the folder moves once it lets go
                Thread.Sleep(100);
            }
        }
    }

    // Whether nothing is left there. A link is deleted, not what it leads to, and folders the archive made without the user's permissions
    // get them back to be emptied
    private static bool DeleteTree(string path)
    {
        try
        {
            if (new FileInfo(path).LinkTarget != null)
            {
                if (OperatingSystem.IsWindows() && Directory.Exists(path))
                {
                    Directory.Delete(path);
                }
                else
                {
                    File.Delete(path);
                }

                return true;
            }

            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }

            if (!Directory.Exists(path))
            {
                return true;
            }

            if (!OperatingSystem.IsWindows())
            {
                MakeReachable(new DirectoryInfo(path));
            }

            Directory.Delete(path, true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{path} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
            return false;
        }
    }

    [UnsupportedOSPlatform("windows")]
    private static void MakeReachable(DirectoryInfo directory)
    {
        const UnixFileMode user = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if ((directory.UnixFileMode & user) != user)
        {
            directory.UnixFileMode |= user;
        }

        foreach (var subdirectory in directory.EnumerateDirectories())
        {
            if (subdirectory.LinkTarget == null)
            {
                MakeReachable(subdirectory);
            }
        }
    }

    private static bool IsAbsolute(string path)
    {
        return path.StartsWith('/') || path.StartsWith('\\') || path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' || Path.IsPathRooted(path);
    }

    private static ExtractionRefusedException Refused(ExtractionRefusal reason, string entry, string why)
    {
        return new ExtractionRefusedException(reason, entry, entry.Length == 0 ? $"The archive is refused: {why}" : $"The archive is refused at {entry}: {why}");
    }

    private sealed class Extraction
    {
        // What Linux follows of a path's links
        private const int MostLinkHops = 40;
        private const int MostLinkTargetBytes = 4096;
        private const UnixFileMode PermissionBits = (UnixFileMode)0x1FF;

        private static readonly char[] InvalidNameCharacters = Path.GetInvalidFileNameChars();

        private readonly string _root;
        private readonly string _rootPrefix;
        private readonly ExtractionLimits _limits;
        private readonly LinkPolicy _linkPolicy;
        private readonly bool _strip;
        private readonly bool _copyLinks;
        private readonly CancellationToken _cancellationToken;
        private readonly StringComparison _pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        // Every path an entry makes or goes through by the parts below the root joined with '/', in the system's case rules
        private readonly Dictionary<string, Kind> _paths;
        private readonly Dictionary<string, PendingLink> _symbolicLinks;
        // Where each link leads, worked out once (following a link again for every link leading through it could take forever), and how many
        // links deep that is; no hops while it's being worked out
        private readonly Dictionary<string, (string Place, int Hops)> _places;
        private readonly Dictionary<string, UnixFileMode> _directoryModes = new(StringComparer.Ordinal);
        private readonly byte[] _buffer = new byte[1 << 16];
        private string? _topFolder;
        private int _entries;
        private long _bytes;
        // What everything written is held to the ratio against: a zip's whole file (the central directory's compressed sizes add up to more
        // where entries share their bytes), what's been read of a tar.gz so far
        private long _archiveBytes;

        public Extraction(string root, ExtractionLimits limits, LinkPolicy linkPolicy, bool strip, bool copyLinks, CancellationToken cancellationToken)
        {
            _root = root;
            _rootPrefix = root + Path.DirectorySeparatorChar;
            _limits = limits;
            _linkPolicy = linkPolicy;
            _strip = strip;
            _copyLinks = copyLinks;
            _cancellationToken = cancellationToken;
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            _paths = new Dictionary<string, Kind>(comparer);
            _symbolicLinks = new Dictionary<string, PendingLink>(comparer);
            _places = new Dictionary<string, (string Place, int Hops)>(comparer);
        }

        private enum Kind
        {
            Directory,
            File,
            Link
        }

        private enum ZipKind
        {
            File,
            Directory,
            Link,
            Special
        }

        public void ReadZip(Stream zip)
        {
            _archiveBytes = zip.Length;
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
            var entries = archive.Entries;
            if (entries.Count > _limits.MaxEntries)
            {
                throw Refused(ExtractionRefusal.TooManyEntries, "", $"it has {entries.Count} entries, more than {_limits.MaxEntries}");
            }

            // What the central directory says is checked before anything is written, what's read is counted again as it's written: the sizes
            // can lie
            long declared = 0;
            foreach (var entry in entries)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var kind = KindOf(entry);
                if (kind == ZipKind.Special)
                {
                    throw Refused(ExtractionRefusal.SpecialFile, entry.FullName, "it's a device, a pipe or a socket");
                }

                if (kind == ZipKind.Link && _linkPolicy == LinkPolicy.Refuse)
                {
                    throw Refused(ExtractionRefusal.LinksRefused, entry.FullName, "it's a link");
                }

                PartsOf(entry.FullName, kind == ZipKind.Directory);
                if (entry.Length > _limits.MaxTotalBytes - declared)
                {
                    throw Refused(ExtractionRefusal.TooLarge, entry.FullName, $"the archive holds more than {_limits.MaxTotalBytes} bytes");
                }

                declared += entry.Length;
                if (TooCompressed(entry.Length, entry.CompressedLength))
                {
                    throw Refused(ExtractionRefusal.RatioTooHigh, entry.FullName, $"it inflates more than {_limits.MaxRatio} times");
                }

                if (TooCompressed(declared, _archiveBytes))
                {
                    throw Refused(ExtractionRefusal.RatioTooHigh, entry.FullName, $"the archive inflates more than {_limits.MaxRatio} times its size");
                }
            }

            _entries = entries.Count;

            foreach (var entry in entries)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var permissions = entry.ExternalAttributes >> 16 & (int)PermissionBits;
                UnixFileMode? mode = permissions == 0 ? null : (UnixFileMode)permissions;
                switch (KindOf(entry))
                {
                    case ZipKind.Directory:
                        AddDirectory(entry.FullName, mode);
                        break;
                    case ZipKind.Link:
                        AddLink(entry.FullName, LinkTargetOf(entry));
                        break;
                    default:
                        using (var content = entry.Open())
                        {
                            AddFile(entry.FullName, content, entry.CompressedLength, mode, entry.LastWriteTime);
                        }

                        break;
                }
            }
        }

        public void ReadTarGz(Stream tarGz)
        {
            var compressed = new CountingStream(tarGz, read => _archiveBytes = read);
            using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: true);
            // Checked as the tar is read, its headers too: the reader takes a whole extended header into memory
            using var tar = new CountingStream(gzip, CheckStreamRatio);
            using var reader = new TarReader(tar, leaveOpen: true);
            while (reader.GetNextEntry() is { } entry)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                CountEntry(entry.Name);
                var permissions = entry.Mode & PermissionBits;
                UnixFileMode? mode = permissions == 0 ? null : permissions;
                switch (entry.EntryType)
                {
                    // GitHub's archives start with one, the commit they're of
                    case TarEntryType.GlobalExtendedAttributes:
                        break;
                    case TarEntryType.Directory:
                        AddDirectory(entry.Name, mode);
                        break;
                    case TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile:
                        if (entry.Length > _limits.MaxTotalBytes - _bytes)
                        {
                            throw Refused(ExtractionRefusal.TooLarge, entry.Name, $"the archive holds more than {_limits.MaxTotalBytes} bytes");
                        }

                        AddFile(entry.Name, entry.DataStream ?? Stream.Null, null, mode, entry.ModificationTime);
                        break;
                    case TarEntryType.SymbolicLink:
                        AddLink(entry.Name, entry.LinkName);
                        break;
                    case TarEntryType.HardLink:
                        AddHardLink(entry.Name, entry.LinkName);
                        break;
                    default:
                        throw Refused(ExtractionRefusal.SpecialFile, entry.Name, $"it's an entry of the type {entry.EntryType}");
                }
            }
        }

        // The links are made once every entry is in and all of them are followed to where they lead among the archive's paths: a link can lead
        // through links the archive has after it
        public void Finish()
        {
            foreach (var link in _symbolicLinks.Values)
            {
                PlaceOf(link, 0);
            }

            if (_copyLinks)
            {
                CopyLinks();
            }
            else
            {
                MakeLinks();
            }

            if (OperatingSystem.IsWindows())
            {
                return;
            }

            // The deepest first: a folder without the user's search permission would keep the ones in it out of reach
            foreach (var (path, mode) in _directoryModes.OrderByDescending(folder => folder.Key.Length))
            {
                // Made with the default mode, all the umask lets through, so the archive's mode as far as the umask lets it
                File.SetUnixFileMode(path, mode & File.GetUnixFileMode(path));
            }
        }

        private void AddDirectory(string entry, UnixFileMode? mode)
        {
            var parts = PartsOf(entry, true);
            if (parts == null)
            {
                return;
            }

            Claim(entry, parts, Kind.Directory);
            var path = FullPathOf(entry, parts);
            Directory.CreateDirectory(path);
            if (mode is { } unixMode && !OperatingSystem.IsWindows())
            {
                _directoryModes[path] = unixMode;
            }
        }

        private void AddFile(string entry, Stream content, long? compressedLength, UnixFileMode? mode, DateTimeOffset modified)
        {
            var parts = PartsOf(entry, false) ?? throw Refused(ExtractionRefusal.InvalidName, entry, "it has no name");
            Claim(entry, parts, Kind.File);
            var path = FullPathOf(entry, parts);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (mode is { } unixMode && !OperatingSystem.IsWindows())
            {
                // Taken through the umask, like an archive tool run by the user does
                options.UnixCreateMode = unixMode;
            }

            using (var file = new FileStream(path, options))
            {
                Copy(content, file, entry, compressedLength);
            }

            SetModified(path, modified);
        }

        private void AddLink(string entry, string target)
        {
            if (_linkPolicy == LinkPolicy.Refuse)
            {
                throw Refused(ExtractionRefusal.LinksRefused, entry, $"it's a link to {target}");
            }

            var parts = PartsOf(entry, false) ?? throw Refused(ExtractionRefusal.InvalidName, entry, "it has no name");
            if (target.Length == 0 || target.Contains('\0') || Encoding.UTF8.GetByteCount(target) > MostLinkTargetBytes)
            {
                throw Refused(ExtractionRefusal.BrokenLink, entry, "what it leads to isn't a path");
            }

            Claim(entry, parts, Kind.Link);
            _symbolicLinks[string.Join('/', parts)] = new PendingLink(entry, parts, target);
        }

        private void AddHardLink(string entry, string target)
        {
            if (_linkPolicy == LinkPolicy.Refuse)
            {
                throw Refused(ExtractionRefusal.LinksRefused, entry, $"it's a hard link to {target}");
            }

            var parts = PartsOf(entry, false) ?? throw Refused(ExtractionRefusal.InvalidName, entry, "it has no name");
            var targetParts = Split(entry, target, ExtractionRefusal.LinkLeavesFolder);
            if (_strip)
            {
                if (targetParts.Count < 2 || !string.Equals(targetParts[0], _topFolder, StringComparison.Ordinal))
                {
                    throw Refused(ExtractionRefusal.BrokenLink, entry, $"it's a hard link to {target}, outside the archive's top folder");
                }

                targetParts.RemoveAt(0);
            }

            if (targetParts.Count == 0 || !_paths.TryGetValue(string.Join('/', targetParts), out var kind) || kind != Kind.File)
            {
                throw Refused(ExtractionRefusal.BrokenLink, entry, $"it's a hard link to {target}, which isn't a file the archive has before it");
            }

            Claim(entry, parts, Kind.File);
            var path = FullPathOf(entry, parts);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            CopyFile(entry, FullPathOf(entry, targetParts), path);
        }

        // The parts of an entry's path below the destination, null for the destination itself (the top folder when it's stripped)
        private string[]? PartsOf(string entry, bool isDirectory)
        {
            var parts = Split(entry, entry, ExtractionRefusal.LeavesFolder);
            if (_strip && parts.Count > 0)
            {
                _topFolder ??= parts[0];
                if (!string.Equals(parts[0], _topFolder, StringComparison.Ordinal))
                {
                    throw Refused(ExtractionRefusal.NoSingleTopFolder, entry, $"it isn't in {_topFolder}, the archive should have one folder at its top");
                }

                if (parts.Count == 1 && !isDirectory)
                {
                    throw Refused(ExtractionRefusal.NoSingleTopFolder, entry, "it's at the archive's top, which should have one folder");
                }

                parts.RemoveAt(0);
            }

            return parts.Count == 0 ? null : [.. parts];
        }

        private static List<string> Split(string entry, string path, ExtractionRefusal goesUp)
        {
            if (path.Contains('\0'))
            {
                throw Refused(ExtractionRefusal.InvalidName, entry, "a path in it has a NUL character");
            }

            var what = path == entry ? "its path" : $"what it leads to, {path},";
            if (IsAbsolute(path))
            {
                throw Refused(goesUp == ExtractionRefusal.LeavesFolder ? ExtractionRefusal.AbsolutePath : goesUp, entry, $"{what} is absolute");
            }

            var parts = new List<string>();
            foreach (var part in path.Split('/', '\\'))
            {
                if (part.Length == 0 || part == ".")
                {
                    continue;
                }

                if (part == "..")
                {
                    throw Refused(goesUp, entry, $"{what} goes up with '..'");
                }

                // Windows leaves the dots and spaces at a name's end out, and the characters it refuses and some names are devices and streams
                if (OperatingSystem.IsWindows() && (part.IndexOfAny(InvalidNameCharacters) >= 0 || part.EndsWith('.') || part.EndsWith(' ') || IsDeviceName(part)))
                {
                    throw Refused(ExtractionRefusal.InvalidName, entry, $"'{part}' isn't a name Windows gives a file");
                }

                parts.Add(part);
            }

            return parts;
        }

        // CON, PRN, AUX, NUL, COM1-9 and LPT1-9, whatever comes after a dot, are devices in every folder of older Windows
        private static bool IsDeviceName(string name)
        {
            var stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            return stem is "CON" or "PRN" or "AUX" or "NUL" ||
                   stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                   stem[3] is >= '1' and <= '9' or '\u00B9' or '\u00B2' or '\u00B3';
        }

        // Every path an entry needs: the folders it goes through are folders (or made ones), and its own path is no other entry's but a
        // folder's named again
        private void Claim(string entry, string[] parts, Kind kind)
        {
            var key = "";
            for (var i = 0; i < parts.Length; i++)
            {
                key = i == 0 ? parts[0] : key + "/" + parts[i];
                var isOwn = i == parts.Length - 1;
                if (!_paths.TryGetValue(key, out var there))
                {
                    _paths[key] = isOwn ? kind : Kind.Directory;
                    continue;
                }

                if (!isOwn)
                {
                    if (there == Kind.Link)
                    {
                        throw Refused(ExtractionRefusal.ThroughLink, entry, $"its path goes through the link {key}");
                    }

                    if (there == Kind.File)
                    {
                        throw Refused(ExtractionRefusal.SamePath, entry, $"its path goes through the file {key}");
                    }

                    continue;
                }

                if (there == Kind.Directory && kind == Kind.Directory)
                {
                    return;
                }

                if (there == Kind.Directory && kind == Kind.Link)
                {
                    throw Refused(ExtractionRefusal.ThroughLink, entry, "it's a link where other entries go into a folder");
                }

                throw Refused(ExtractionRefusal.SamePath, entry, "another entry has its path");
            }
        }

        private string FullPathOf(string entry, IReadOnlyList<string> parts)
        {
            var path = Path.GetFullPath(Path.Join(_root, string.Join(Path.DirectorySeparatorChar, parts)));
            if (!path.StartsWith(_rootPrefix, _pathComparison))
            {
                throw Refused(ExtractionRefusal.LeavesFolder, entry, "its path leads out of the folder");
            }

            return path;
        }

        // Where a link leads, as a path below the root of parts joined with '/', and how many links deep: more than the 40 the systems follow
        // is refused like a loop
        private (string Place, int Hops) PlaceOf(PendingLink link, int depth)
        {
            var key = string.Join('/', link.Parts);
            if (_places.TryGetValue(key, out var known))
            {
                return known.Hops > 0 ? known : throw Refused(ExtractionRefusal.BrokenLink, link.Entry, "it's one of links leading to each other in a loop");
            }

            if (depth >= MostLinkHops)
            {
                throw Refused(ExtractionRefusal.BrokenLink, link.Entry, $"it leads through more than {MostLinkHops} links");
            }

            _places[key] = ("", 0);
            var (place, hops) = Follow(link, depth);
            if (hops >= MostLinkHops)
            {
                throw Refused(ExtractionRefusal.BrokenLink, link.Entry, $"it leads through more than {MostLinkHops} links");
            }

            return _places[key] = (place, hops + 1);
        }

        // The target's parts from the link's folder, the links on the way followed: '..' goes up from where a link led, like the system does
        private (string Place, int Hops) Follow(PendingLink link, int depth)
        {
            if (IsAbsolute(link.Target))
            {
                throw Refused(ExtractionRefusal.LinkLeavesFolder, link.Entry, $"it's a link to {link.Target}, an absolute path");
            }

            var place = link.Parts[..^1].ToList();
            var hops = 0;
            foreach (var part in link.Target.Split('/', '\\'))
            {
                if (part.Length == 0 || part == ".")
                {
                    continue;
                }

                if (part == "..")
                {
                    if (place.Count == 0)
                    {
                        throw Refused(ExtractionRefusal.LinkLeavesFolder, link.Entry, $"it's a link to {link.Target}, out of the folder it's extracted into");
                    }

                    place.RemoveAt(place.Count - 1);
                    continue;
                }

                place.Add(part);
                if (_symbolicLinks.TryGetValue(string.Join('/', place), out var through))
                {
                    var (throughPlace, throughHops) = PlaceOf(through, depth + 1);
                    place = throughPlace.Length == 0 ? [] : [.. throughPlace.Split('/')];
                    hops = Math.Max(hops, throughHops);
                }
            }

            return (string.Join('/', place), hops);
        }

        // The archive's targets with the system's separators, both of which they were followed by: Linux would take "lib\real" for one name,
        // which no entry can have, and the link would lead nowhere
        private void MakeLinks()
        {
            foreach (var link in _symbolicLinks.Values)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var path = FullPathOf(link.Entry, link.Parts);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.CreateSymbolicLink(path, link.Target.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar));
            }
        }

        // A link is a copy of the file it leads to or of the folder, with copies of the links in it, every copy counted like an entry (links
        // leading into each other's folders copy a lot of the archive). What leads nowhere, or into a folder holding the link, has no copy
        private void CopyLinks()
        {
            var children = new Dictionary<string, List<string>>(_paths.Comparer);
            foreach (var path in _paths.Keys)
            {
                var parent = path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : "";
                if (!children.TryGetValue(parent, out var inside))
                {
                    children[parent] = inside = [];
                }

                inside.Add(path);
            }

            foreach (var (key, link) in _symbolicLinks)
            {
                if (!IsCopied(key))
                {
                    Log.WriteLine($"{link.Entry}, a link to {link.Target}, isn't extracted: links are copies on this system, and what it leads to isn't in " +
                                  "the archive or holds the link", Log.LogType.Warning);
                    continue;
                }

                CopyPlace(link.Entry, FullPathOf(link.Entry, link.Parts), _places[key].Place, children, new HashSet<string>(_paths.Comparer) { key });
            }
        }

        private bool IsCopied(string link)
        {
            var place = _places[link].Place;
            return _paths.ContainsKey(place) && !IsUnder(link, place);
        }

        private void CopyPlace(string entry, string destination, string place, Dictionary<string, List<string>> children, HashSet<string> through)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            CountEntry(entry, true);
            if (_paths[place] == Kind.File)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                CopyFile(entry, FullPathOf(entry, place.Split('/')), destination);
                return;
            }

            Directory.CreateDirectory(destination);
            foreach (var child in children.GetValueOrDefault(place) ?? [])
            {
                var copy = Path.Join(destination, child[(child.LastIndexOf('/') + 1)..]);
                if (_paths[child] != Kind.Link)
                {
                    CopyPlace(entry, copy, child, children, through);
                }
                // A link in a link's copy is copied once on the way and no deeper than the system follows links, a loop isn't followed
                else if (IsCopied(child) && through.Count < MostLinkHops && through.Add(child))
                {
                    CopyPlace(entry, copy, _places[child].Place, children, through);
                    through.Remove(child);
                }
            }
        }

        private bool IsUnder(string path, string folder)
        {
            return path.Length > folder.Length + 1 && path[folder.Length] == '/' && path.StartsWith(folder, _pathComparison);
        }

        private void CopyFile(string entry, string source, string destination)
        {
            using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var to = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Copy(from, to, entry, null);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(destination, File.GetUnixFileMode(source));
            }

            SetModified(destination, File.GetLastWriteTimeUtc(source));
        }

        private void Copy(Stream source, Stream destination, string entry, long? compressedLength)
        {
            long entryBytes = 0;
            int read;
            while ((read = source.Read(_buffer, 0, _buffer.Length)) > 0)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                entryBytes += read;
                CountBytes(entry, read);
                if (compressedLength is { } compressed && TooCompressed(entryBytes, compressed))
                {
                    throw Refused(ExtractionRefusal.RatioTooHigh, entry, $"it inflates more than {_limits.MaxRatio} times");
                }

                destination.Write(_buffer, 0, read);
            }
        }

        private void CountEntry(string entry, bool copy = false)
        {
            if (++_entries > _limits.MaxEntries)
            {
                var what = copy ? "the archive and the copies of its links make" : "the archive has";
                throw Refused(ExtractionRefusal.TooManyEntries, entry, $"{what} more than {_limits.MaxEntries} entries");
            }
        }

        private void CountBytes(string entry, long count)
        {
            if (count > _limits.MaxTotalBytes - _bytes)
            {
                throw Refused(ExtractionRefusal.TooLarge, entry, $"the archive holds more than {_limits.MaxTotalBytes} bytes");
            }

            _bytes += count;
            if (TooCompressed(_bytes, _archiveBytes))
            {
                throw Refused(ExtractionRefusal.RatioTooHigh, entry, $"the archive inflates more than {_limits.MaxRatio} times its size");
            }
        }

        private void CheckStreamRatio(long decompressed)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (TooCompressed(decompressed, _archiveBytes))
            {
                throw Refused(ExtractionRefusal.RatioTooHigh, "", $"it inflates more than {_limits.MaxRatio} times its size");
            }
        }

        private bool TooCompressed(long uncompressed, long compressed)
        {
            return uncompressed > RatioFloorBytes && (double)uncompressed > (double)_limits.MaxRatio * Math.Max(compressed, 1);
        }

        private string LinkTargetOf(ZipArchiveEntry entry)
        {
            if (entry.Length > MostLinkTargetBytes)
            {
                throw Refused(ExtractionRefusal.BrokenLink, entry.FullName, "what it leads to isn't a path");
            }

            using var content = entry.Open();
            using var target = new MemoryStream();
            Copy(content, target, entry.FullName, entry.CompressedLength);
            if (target.Length > MostLinkTargetBytes)
            {
                throw Refused(ExtractionRefusal.BrokenLink, entry.FullName, "what it leads to isn't a path");
            }

            return Encoding.UTF8.GetString(target.GetBuffer(), 0, (int)target.Length);
        }

        // A Unix tool puts the file's mode, its type included, into the high half of the external attributes, a Windows tool its attributes into
        // the low half (0x10 a folder, whose name some leave without a separator at its end)
        private static ZipKind KindOf(ZipArchiveEntry entry)
        {
            var type = entry.ExternalAttributes >> 16 & 0xF000;
            var windowsFolder = entry.ExternalAttributes >> 16 == 0 && (entry.ExternalAttributes & 0x10) != 0;
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || type == 0x4000 || windowsFolder)
            {
                return ZipKind.Directory;
            }

            return type switch
            {
                0 or 0x8000 => ZipKind.File,
                0xA000 => ZipKind.Link,
                _ => ZipKind.Special
            };
        }

        // A time the file system can't keep (a zip's of before 1980, a tar's far off) leaves the extraction's
        private static void SetModified(string path, DateTimeOffset modified)
        {
            try
            {
                File.SetLastWriteTimeUtc(path, modified.UtcDateTime);
            }
            catch (Exception exception) when (exception is ArgumentOutOfRangeException or IOException or UnauthorizedAccessException)
            {
            }
        }

        private sealed record PendingLink(string Entry, string[] Parts, string Target);
    }

    // Counts what's read through it and tells after every read
    private sealed class CountingStream(Stream inner, Action<long>? afterRead) : Stream
    {
        public long Count { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            var read = inner.Read(buffer);
            Count += read;
            afterRead?.Invoke(Count);
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}
