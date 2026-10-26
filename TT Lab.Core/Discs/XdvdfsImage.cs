using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TT_Lab.Discs;

// An Xbox disc image (XDVDFS, what Libraries.XboxImageMaker writes): the volume descriptor 32 sectors into the game's partition, which is at
// the image's start or, in a redump, after a small video partition; every directory a table of entries forming a binary tree of their names,
// 0xFF past the last. Sectors are counted from the partition's start
internal sealed class XdvdfsImage : DiscSource
{
    public const int SectorSize = 2048;
    private const long VolumeDescriptorSector = 32;
    private const int EntryHeaderLength = 14;
    private const byte DirectoryAttribute = 0x10;
    private const ushort NoEntry = 0xFFFF;

    // Where the game's partition starts: a plain image's at 0, redumps' of XGD2 (Twinsanity's), XGD1 and XGD3 discs after their video partition
    internal static readonly IReadOnlyList<long> PartitionOffsets = [0, 0x18300000, 0x0FD90000, 0x02080000];

    private static readonly byte[] Magic = "MICROSOFT*XBOX*MEDIA"u8.ToArray();

    private readonly Stream _image;
    private readonly object _gate = new();
    private readonly Dictionary<DiscEntry, long> _offsets = new();
    private long _directoryBytes;
    private int _entries;

    private XdvdfsImage(Stream image, string location, long partition) : base(location)
    {
        _image = image;
        Partition = partition;
    }

    public override string Kind => "XDVDFS image";

    // Where the game's partition starts in the image
    public long Partition { get; }

    public static new XdvdfsImage Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            return TryOpen(stream, path, PartitionOffsets) ?? throw new InvalidDataException($"{Path.GetFileName(path)} isn't an Xbox (XDVDFS) image");
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    // None when there's no volume descriptor at any of the offsets, refused when there's one it can't read. It disposes the stream it's
    // opened with
    internal static XdvdfsImage? TryOpen(Stream stream, string location, IReadOnlyList<long> offsets)
    {
        var descriptor = new byte[SectorSize];
        foreach (var partition in offsets)
        {
            var at = partition + VolumeDescriptorSector * SectorSize;
            if (at < 0 || at > stream.Length - SectorSize)
            {
                continue;
            }

            stream.Position = at;
            if (stream.ReadAtLeast(descriptor, SectorSize, false) != SectorSize || !descriptor.AsSpan(0, Magic.Length).SequenceEqual(Magic) ||
                !descriptor.AsSpan(0x7EC, Magic.Length).SequenceEqual(Magic))
            {
                continue;
            }

            var image = new XdvdfsImage(stream, location, partition);
            var files = new List<DiscEntry>();
            image.ReadDirectory(BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(20)), BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(24)),
                string.Empty, 0, files, new HashSet<long>());
            image.SetFiles(files);
            return image;
        }

        return null;
    }

    public override Stream Open(DiscEntry file)
    {
        if (!_offsets.TryGetValue(file, out var offset))
        {
            throw new ArgumentException($"{file.Path} isn't a file of {Location}", nameof(file));
        }

        return new ImageSegment(_image, _gate, offset, file.Length);
    }

    public override void Dispose()
    {
        _image.Dispose();
    }

    private void ReadDirectory(long sector, long size, string path, int depth, List<DiscEntry> files, HashSet<long> read)
    {
        var name = Path.GetFileName(Location);
        var where = path.Length == 0 ? "its root directory" : path;
        if (size == 0)
        {
            return;
        }

        if (depth > MostDepth)
        {
            throw new InvalidDataException($"{name}'s folders go more than {MostDepth} deep at {where}");
        }

        var offset = Partition + sector * SectorSize;
        if (size > MostDirectoryBytes || !Fits(offset, size))
        {
            throw new InvalidDataException($"{name}'s directory {where} is {size} bytes at sector {sector}, past the image or more than a directory has");
        }

        if (!read.Add(sector))
        {
            throw new InvalidDataException($"{name}'s directory {where} leads back to a directory read before it: a loop or a directory under two names");
        }

        _directoryBytes += size;
        if (_directoryBytes > MostAllDirectoryBytes)
        {
            throw new InvalidDataException($"{name}'s directories have more than {MostAllDirectoryBytes} bytes, more than a game's disc has");
        }

        var table = new byte[size];
        _image.Position = offset;
        if (_image.ReadAtLeast(table, table.Length, false) != table.Length)
        {
            throw new InvalidDataException($"{name} is cut short");
        }

        // An empty directory's table; one too short for its marks has an entry past its end
        if (table.Length >= 4 && BinaryPrimitives.ReadUInt16LittleEndian(table) == NoEntry && BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(2)) == NoEntry)
        {
            return;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(0);
        while (pending.TryPop(out var at))
        {
            if (!visited.Add(at))
            {
                throw new InvalidDataException($"{name}'s directory {where} has entries leading to each other in a loop");
            }

            if (at > table.Length - EntryHeaderLength)
            {
                throw new InvalidDataException($"{name}'s directory {where} has an entry past its end");
            }

            var entry = table.AsSpan(at);
            var left = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            var right = BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]);
            var start = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            var attributes = entry[12];
            var nameLength = entry[13];
            if (nameLength == 0 || at + EntryHeaderLength + nameLength > table.Length)
            {
                throw new InvalidDataException($"{name}'s directory {where} has an entry whose name doesn't fit it");
            }

            var nameBytes = entry.Slice(EntryHeaderLength, nameLength);
            var entryName = Encoding.ASCII.GetString(nameBytes);
            var whyNotName = nameBytes.IndexOfAnyExceptInRange((byte)0x20, (byte)0x7E) >= 0 ? "has a name of characters past ASCII" : WhyNotName(entryName);
            if (whyNotName != null)
            {
                throw new InvalidDataException($"{name}'s directory {where} has an entry that {whyNotName}");
            }

            if (!names.Add(entryName))
            {
                throw new InvalidDataException($"{name}'s directory {where} has two entries named {entryName}");
            }

            if (++_entries > MostFiles)
            {
                throw new InvalidDataException($"{name} has more than {MostFiles} files and folders, more than a game's disc has");
            }

            // 0 is none, the tree's root being the table's first entry
            foreach (var child in new[] { left, right }.Where(child => child is not 0 and not NoEntry))
            {
                pending.Push(child * 4);
            }

            var childPath = path.Length == 0 ? entryName : $"{path}/{entryName}";
            if ((attributes & DirectoryAttribute) != 0)
            {
                ReadDirectory(start, length, childPath, depth + 1, files, read);
                continue;
            }

            var fileOffset = Partition + (long)start * SectorSize;
            if (!Fits(fileOffset, length))
            {
                throw new InvalidDataException($"{name}'s {childPath} goes past the image's end: the image is cut short");
            }

            var file = new DiscEntry(childPath, length);
            _offsets[file] = fileOffset;
            files.Add(file);
        }
    }

    private bool Fits(long offset, long length) => offset >= 0 && length >= 0 && offset <= _image.Length - length;
}
