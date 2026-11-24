using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace TT_Lab.Pc.Packaging;

// Writes a package as a plain ZIP file: its entries sorted by their paths, all of one fixed time, so the same entries are the same file. An entry
// that isn't deflated starts at a multiple of 64 bytes (its local header padded in an extra field), where a port can map it. No ZIP64: what doesn't
// fit into a plain one is refused
internal static class ResourceZip
{
    public const int Alignment = 64;

    private const uint LocalHeader = 0x04034B50;
    private const uint CentralHeader = 0x02014B50;
    private const uint EndHeader = 0x06054B50;
    private const int LocalHeaderSize = 30;
    private const ushort Version = 20;
    private const ushort Utf8Names = 0x0800;
    private const ushort Deflated = 8;
    // 1980-01-01 00:00, the first time a ZIP can have
    private const ushort Date = 0x0021;
    // The extra field Android's zipalign pads with: the alignment, then zeros
    private const ushort PaddingField = 0xD935;
    private const int SmallestPadding = 6;

    private readonly record struct Written(byte[] Name, ContentStore.Stored Stored, long Offset);

    // What fails or is stopped partway leaves no part of the file
    public static void Write(string file, ContentStore store, IEnumerable<KeyValuePair<string, Content>> entries, CancellationToken cancel = default)
    {
        var stream = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        try
        {
            using (stream)
            {
                Write(stream, store, entries, cancel);
            }
        }
        catch
        {
            Delete(file);
            throw;
        }
    }

    // Takes out a file that isn't wanted whole or in part, which fails nothing
    public static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{file} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
        }
    }

    public static void Write(Stream stream, ContentStore store, IEnumerable<KeyValuePair<string, Content>> entries, CancellationToken cancel = default)
    {
        var sorted = entries.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToList();
        if (sorted.Count > ushort.MaxValue - 1)
        {
            throw new InvalidOperationException($"The package would have {sorted.Count} entries, a ZIP file has {ushort.MaxValue - 1} at most");
        }

        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        var buffer = new byte[1 << 20];
        var written = new List<Written>(sorted.Count);
        var offset = 0L;
        foreach (var (path, content) in sorted)
        {
            cancel.ThrowIfCancellationRequested();
            var stored = store.Find(content);
            var name = Encoding.UTF8.GetBytes(path);
            var padding = stored.IsDeflated ? 0 : PaddingAt(offset + LocalHeaderSize + name.Length);
            CheckFits(offset + LocalHeaderSize + name.Length + padding + stored.Length);
            writer.Write(LocalHeader);
            WriteCommon(writer, stored, name.Length, padding);
            writer.Write(name);
            if (padding > 0)
            {
                writer.Write(PaddingField);
                writer.Write((ushort)(padding - 4));
                writer.Write((ushort)Alignment);
                writer.Write(new byte[padding - SmallestPadding]);
            }

            writer.Flush();
            store.CopyTo(stored, stream, buffer);
            written.Add(new Written(name, stored, offset));
            offset += LocalHeaderSize + name.Length + padding + stored.Length;
        }

        var directory = offset;
        foreach (var entry in written)
        {
            writer.Write(CentralHeader);
            writer.Write(Version);
            WriteCommon(writer, entry.Stored, entry.Name.Length, 0);
            // Comment, disk, internal and external attributes
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write(0u);
            writer.Write((uint)entry.Offset);
            writer.Write(entry.Name);
            offset += 46 + entry.Name.Length;
            CheckFits(offset);
        }

        writer.Write(EndHeader);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)written.Count);
        writer.Write((ushort)written.Count);
        writer.Write((uint)(offset - directory));
        writer.Write((uint)directory);
        writer.Write((ushort)0);
        writer.Flush();
    }

    // What a local and a central header have in common, from the version needed to the lengths of the name and the extra field
    private static void WriteCommon(BinaryWriter writer, ContentStore.Stored stored, int nameLength, int extraLength)
    {
        writer.Write(Version);
        writer.Write(Utf8Names);
        writer.Write(stored.IsDeflated ? Deflated : (ushort)0);
        writer.Write((ushort)0);
        writer.Write(Date);
        writer.Write(stored.Crc);
        writer.Write((uint)stored.Length);
        writer.Write((uint)stored.Size);
        writer.Write((ushort)nameLength);
        writer.Write((ushort)extraLength);
    }

    private static int PaddingAt(long dataOffset)
    {
        var padding = (int)(-dataOffset & (Alignment - 1));
        return padding is 0 or >= SmallestPadding ? padding : padding + Alignment;
    }

    private static void CheckFits(long end)
    {
        if (end > uint.MaxValue - 1)
        {
            throw new InvalidOperationException("The package would be past 4 GB, which a ZIP file can't hold");
        }
    }
}
