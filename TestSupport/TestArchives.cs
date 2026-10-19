using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace TT_Lab.Tests.Support;

// Zips and tar.gz files made in tests, entry by entry: files of text, of bytes or of zeros (which compress to almost nothing), folders,
// links and Unix modes, and the tricks safe extraction refuses (names going up or absolute, links leading out, devices and pipes). Names
// and targets go in as they're given, separators and all
public static class TestArchives
{
    public enum Kind
    {
        File,
        Directory,
        SymbolicLink,
        HardLink,
        Fifo
    }

    public sealed record Entry(string Name, Kind Kind, byte[] Content, long Zeros, UnixFileMode? Mode, string? Target);

    public static Entry Text(string name, string text, UnixFileMode? mode = null)
    {
        return new Entry(name, Kind.File, Encoding.UTF8.GetBytes(text), 0, mode, null);
    }

    public static Entry Bytes(string name, byte[] content, UnixFileMode? mode = null)
    {
        return new Entry(name, Kind.File, content, 0, mode, null);
    }

    public static Entry Zeros(string name, long length)
    {
        return new Entry(name, Kind.File, [], length, null, null);
    }

    public static Entry Folder(string name, UnixFileMode? mode = null)
    {
        return new Entry(name, Kind.Directory, [], 0, mode, null);
    }

    public static Entry Link(string name, string target)
    {
        return new Entry(name, Kind.SymbolicLink, [], 0, null, target);
    }

    // Only tar files have them
    public static Entry HardLink(string name, string target)
    {
        return new Entry(name, Kind.HardLink, [], 0, null, target);
    }

    public static Entry Fifo(string name)
    {
        return new Entry(name, Kind.Fifo, [], 0, null, null);
    }

    // The Unix mode and file type go into the high half of an entry's external attributes, as zip tools on Unix put them; a file without a
    // mode has none of them, like a zip made on Windows
    public static MemoryStream Zip(params Entry[] entries)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in entries)
            {
                var zipEntry = archive.CreateEntry(entry.Name, CompressionLevel.Optimal);
                var type = entry.Kind switch
                {
                    Kind.File => 0x8000,
                    Kind.Directory => 0x4000,
                    Kind.SymbolicLink => 0xA000,
                    Kind.Fifo => 0x1000,
                    _ => throw new NotSupportedException("A zip has no hard links")
                };
                var mode = entry.Mode is { } given ? (int)given : entry.Kind == Kind.SymbolicLink ? 0x1FF : 0;
                zipEntry.ExternalAttributes = entry.Kind == Kind.File && mode == 0 ? 0 : unchecked((int)((uint)(type | mode) << 16));
                using var content = zipEntry.Open();
                Write(entry, content);
            }
        }

        stream.Position = 0;
        return stream;
    }

    public static MemoryStream TarGz(params Entry[] entries)
    {
        return TarGz(TarEntryFormat.Pax, null, entries);
    }

    // GNU tar's own format (what `tar czf` writes): long names and link targets in entries of their own
    public static MemoryStream GnuTarGz(params Entry[] entries)
    {
        return TarGz(TarEntryFormat.Gnu, null, entries);
    }

    // With the pax_global_header holding the commit GitHub's archives start with
    public static MemoryStream GitHubTarGz(string commit, params Entry[] entries)
    {
        return TarGz(TarEntryFormat.Pax, commit, entries);
    }

    private static MemoryStream TarGz(TarEntryFormat format, string? commit, Entry[] entries)
    {
        var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionLevel.Optimal, leaveOpen: true))
        using (var writer = new TarWriter(gzip, format, leaveOpen: true))
        {
            if (commit != null)
            {
                writer.WriteEntry(new PaxGlobalExtendedAttributesTarEntry(new Dictionary<string, string> { ["comment"] = commit }));
            }

            foreach (var entry in entries)
            {
                var type = entry.Kind switch
                {
                    Kind.File => TarEntryType.RegularFile,
                    Kind.Directory => TarEntryType.Directory,
                    Kind.SymbolicLink => TarEntryType.SymbolicLink,
                    Kind.HardLink => TarEntryType.HardLink,
                    _ => TarEntryType.Fifo
                };
                TarEntry tarEntry = format == TarEntryFormat.Gnu ? new GnuTarEntry(type, entry.Name) : new PaxTarEntry(type, entry.Name);
                if (entry.Mode is { } mode)
                {
                    tarEntry.Mode = mode;
                }

                if (entry.Target != null)
                {
                    tarEntry.LinkName = entry.Target;
                }

                if (entry.Kind == Kind.File)
                {
                    var content = new MemoryStream();
                    Write(entry, content);
                    content.Position = 0;
                    tarEntry.DataStream = content;
                }

                writer.WriteEntry(tarEntry);
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static void Write(Entry entry, Stream content)
    {
        if (entry.Kind == Kind.SymbolicLink)
        {
            content.Write(Encoding.UTF8.GetBytes(entry.Target!));
            return;
        }

        content.Write(entry.Content);
        var zeros = new byte[1 << 16];
        for (var left = entry.Zeros; left > 0; left -= zeros.Length)
        {
            content.Write(zeros, 0, (int)Math.Min(left, zeros.Length));
        }
    }
}
