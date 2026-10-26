using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TT_Lab.Discs;

// An ISO 9660 image, the PS2 disc's file system: the primary volume descriptor from sector 16 on (the descriptors up to the terminator, a UDF
// bridge's recognition sequence after it passed over), its root directory and the directories under it. A directory is records that never
// cross a sector, a name's ";1" version and the dot of a name without an extension are dropped. Files of several extents (over 4 GB) and
// interleaved ones aren't read
internal sealed class Iso9660Image : DiscSource
{
    public const int SectorSize = 2048;
    private const int FirstDescriptorSector = 16;
    private const int MostDescriptors = 64;
    private const int RootRecordOffset = 156;
    private const byte DirectoryFlag = 0x02;
    private const byte AssociatedFlag = 0x04;
    private const byte MultiExtentFlag = 0x80;

    private readonly Stream _image;
    private readonly object _gate = new();
    private readonly Dictionary<DiscEntry, long> _offsets = new();
    private long _directoryBytes;
    private int _entries;

    private Iso9660Image(Stream image, string location) : base(location)
    {
        _image = image;
    }

    public override string Kind => "ISO 9660 image";

    public static new Iso9660Image Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            return TryOpen(stream, path) ?? throw new InvalidDataException($"{Path.GetFileName(path)} isn't an ISO 9660 image");
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    // None when the image has no ISO 9660 volume descriptors, refused when it has one it can't read. It disposes the stream it's opened with
    internal static Iso9660Image? TryOpen(Stream stream, string location)
    {
        var descriptor = new byte[SectorSize];
        byte[]? primary = null;
        for (var sector = FirstDescriptorSector; sector < FirstDescriptorSector + MostDescriptors; sector++)
        {
            if (!TryRead(stream, (long)sector * SectorSize, descriptor) || !descriptor.AsSpan(1, 5).SequenceEqual("CD001"u8))
            {
                break;
            }

            if (descriptor[0] == 0xFF)
            {
                break;
            }

            if (descriptor[0] == 1 && primary == null)
            {
                primary = (byte[])descriptor.Clone();
            }
        }

        if (primary == null)
        {
            return null;
        }

        var name = Path.GetFileName(location);
        var blockSize = BinaryPrimitives.ReadUInt16LittleEndian(primary.AsSpan(128));
        if (blockSize != SectorSize)
        {
            throw new InvalidDataException($"{name} has blocks of {blockSize} bytes, ISO images of the PS2 disc have {SectorSize}");
        }

        var image = new Iso9660Image(stream, location);
        var files = new List<DiscEntry>();
        var root = Record.Of(primary.AsSpan(RootRecordOffset), name, "its root directory");
        image.ReadDirectory(root, string.Empty, 0, files, new HashSet<long>(), name);
        image.SetFiles(files);
        return image;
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

    private void ReadDirectory(Record directory, string path, int depth, List<DiscEntry> files, HashSet<long> read, string name)
    {
        var where = path.Length == 0 ? "its root directory" : path;
        if (depth > MostDepth)
        {
            throw new InvalidDataException($"{name}'s folders go more than {MostDepth} deep at {where}");
        }

        if (directory.Length > MostDirectoryBytes || !Fits(directory.Offset, directory.Length))
        {
            throw new InvalidDataException($"{name}'s directory {where} is {directory.Length} bytes at {directory.Offset}, past the image or more than a directory has");
        }

        // A directory reached again: a loop, or one directory under two names
        if (!read.Add(directory.Offset))
        {
            throw new InvalidDataException($"{name}'s directory {where} leads back to a directory read before it: a loop or a directory under two names");
        }

        _directoryBytes += directory.Length;
        if (_directoryBytes > MostAllDirectoryBytes)
        {
            throw new InvalidDataException($"{name}'s directories have more than {MostAllDirectoryBytes} bytes, more than a game's disc has");
        }

        var data = new byte[directory.Length];
        Read(directory.Offset, data);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var sector = 0; sector < data.Length; sector += SectorSize)
        {
            var end = Math.Min(sector + SectorSize, data.Length);
            for (var at = sector; at < end;)
            {
                var length = data[at];
                // The rest of the sector is padding
                if (length == 0)
                {
                    break;
                }

                if (at + length > end)
                {
                    throw new InvalidDataException($"{name}'s directory {where} has a record crossing its sector");
                }

                var record = Record.Of(data.AsSpan(at, length), name, where);
                at += length;
                if (record.IsSelfOrParent || (record.Flags & AssociatedFlag) != 0)
                {
                    continue;
                }

                if (!names.Add(record.Name))
                {
                    throw new InvalidDataException($"{name}'s directory {where} has two entries named {record.Name}");
                }

                if (++_entries > MostFiles)
                {
                    throw new InvalidDataException($"{name} has more than {MostFiles} files and folders, more than a game's disc has");
                }

                var childPath = path.Length == 0 ? record.Name : $"{path}/{record.Name}";
                if ((record.Flags & DirectoryFlag) != 0)
                {
                    ReadDirectory(record, childPath, depth + 1, files, read, name);
                    continue;
                }

                if ((record.Flags & MultiExtentFlag) != 0)
                {
                    throw new InvalidDataException($"{name}'s {childPath} is in several extents (a file over 4 GB), which TT Lab doesn't read");
                }

                if (!Fits(record.Offset, record.Length))
                {
                    throw new InvalidDataException($"{name}'s {childPath} goes past the image's end: the image is cut short");
                }

                var file = new DiscEntry(childPath, record.Length);
                _offsets[file] = record.Offset;
                files.Add(file);
            }
        }
    }

    private bool Fits(long offset, long length) => offset >= 0 && length >= 0 && offset <= _image.Length - length;

    private void Read(long offset, byte[] buffer)
    {
        if (!TryRead(_image, offset, buffer))
        {
            throw new InvalidDataException($"{Path.GetFileName(Location)} is cut short");
        }
    }

    private static bool TryRead(Stream stream, long offset, byte[] buffer)
    {
        if (offset < 0 || offset > stream.Length - buffer.Length)
        {
            return false;
        }

        stream.Position = offset;
        return stream.ReadAtLeast(buffer, buffer.Length, false) == buffer.Length;
    }

    private readonly record struct Record(long Offset, long Length, byte Flags, string Name, bool IsSelfOrParent)
    {
        public static Record Of(ReadOnlySpan<byte> bytes, string image, string where)
        {
            const int fixedLength = 33;
            if (bytes.Length < fixedLength + 1 || bytes[0] < fixedLength + 1 || bytes[0] > bytes.Length)
            {
                throw new InvalidDataException($"{image}'s directory {where} has a record too short to be one");
            }

            var nameLength = bytes[32];
            if (nameLength == 0 || fixedLength + nameLength > bytes[0])
            {
                throw new InvalidDataException($"{image}'s directory {where} has a record whose name doesn't fit it");
            }

            // The extended attribute record comes first in the extent
            var extent = (long)BinaryPrimitives.ReadUInt32LittleEndian(bytes[2..]) + bytes[1];
            var length = (long)BinaryPrimitives.ReadUInt32LittleEndian(bytes[10..]);
            var flags = bytes[25];
            var identifier = bytes.Slice(fixedLength, nameLength);
            if (nameLength == 1 && identifier[0] is 0 or 1)
            {
                return new Record(extent * SectorSize, length, flags, string.Empty, true);
            }

            if (bytes[26] != 0 || bytes[27] != 0)
            {
                throw new InvalidDataException($"{image}'s directory {where} has an interleaved file, which TT Lab doesn't read");
            }

            var name = Encoding.Latin1.GetString(identifier);
            var version = name.LastIndexOf(';');
            if (version >= 0)
            {
                name = name[..version];
            }

            if ((flags & DirectoryFlag) == 0 && name.EndsWith('.'))
            {
                name = name[..^1];
            }

            if (WhyNotName(name) is { } why)
            {
                throw new InvalidDataException($"{image}'s directory {where} has an entry that {why}");
            }

            return new Record(extent * SectorSize, length, flags, name, false);
        }
    }
}
