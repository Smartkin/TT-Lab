using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace TT_Lab.Discs;

// What a disc's files are read from: Open takes a folder (FolderDisc), an Xbox image (XdvdfsImage, tried first: an Xbox redump has a small
// ISO 9660 video partition in front of the game's) or a PS2 image (Iso9660Image), and names the images it doesn't read (compressed ones,
// archives, raw sectors). The images are anyone's files: what's read of them is checked against the image and held to limits, a directory
// that doesn't fit or loops refuses the image without reading more than the image has
internal abstract class DiscSource : IDiscSource
{
    // Past what a game's disc has: an XDVDFS image's tables and an ISO 9660 image's directories are a few kilobytes, the Xbox disc has
    // under 3000 files and no game folders more than a few deep
    internal const int MostFiles = 200_000;
    internal const int MostDepth = 32;
    internal const long MostDirectoryBytes = 16 << 20;
    // Of every directory together: directories overlapping each other would read the same bytes again and again
    internal const long MostAllDirectoryBytes = 64 << 20;

    private static readonly byte[] Gzip = [0x1F, 0x8B];
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] SevenZip = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C];

    private Dictionary<string, DiscEntry>? _byPath;
    private ILookup<string, DiscEntry>? _byUpperPath;

    protected DiscSource(string location)
    {
        Location = location;
    }

    public string Location { get; }

    public abstract string Kind { get; }

    public IReadOnlyList<DiscEntry> Files { get; private set; } = [];

    public static DiscSource Open(string path) => Open(path, XdvdfsImage.PartitionOffsets);

    internal static DiscSource Open(string path, IReadOnlyList<long> xdvdfsOffsets)
    {
        if (Directory.Exists(path))
        {
            return FolderDisc.Open(path);
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        try
        {
            return OpenImage(stream, path, xdvdfsOffsets);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    // An image read from a stream that can seek, which it disposes
    internal static DiscSource OpenImage(Stream stream, string location, IReadOnlyList<long> xdvdfsOffsets)
    {
        var name = Path.GetFileName(location);
        if (WhyNotAnImage(stream) is { } why)
        {
            throw new InvalidDataException($"{name} {why}");
        }

        return (DiscSource?)XdvdfsImage.TryOpen(stream, location, xdvdfsOffsets) ?? Iso9660Image.TryOpen(stream, location) ??
               throw new InvalidDataException($"{name} isn't a disc image TT Lab reads: an ISO image of the PS2 disc, an Xbox (XDVDFS) image or the folder of a disc's files");
    }

    public DiscEntry? Find(string path)
    {
        var normalized = path.Replace('\\', '/').Trim('/');
        _byPath ??= Files.GroupBy(file => file.Path, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        if (_byPath.TryGetValue(normalized, out var exact))
        {
            return exact;
        }

        _byUpperPath ??= Files.ToLookup(file => file.Path.ToUpperInvariant(), StringComparer.Ordinal);
        return _byUpperPath[normalized.ToUpperInvariant()].FirstOrDefault();
    }

    public abstract Stream Open(DiscEntry file);

    public void ExtractTo(string destination, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException($"{target} is there already");
        }

        var partial = target + ".partial";
        if (Directory.Exists(partial))
        {
            Directory.Delete(partial, true);
        }

        Directory.CreateDirectory(partial);
        try
        {
            var total = Math.Max(1, Files.Sum(file => file.Length));
            var copied = 0L;
            var buffer = new byte[1 << 16];
            var rootPrefix = Path.GetFullPath(partial) + Path.DirectorySeparatorChar;
            foreach (var file in Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.GetFullPath(Path.Combine(partial, file.Path.Replace('/', Path.DirectorySeparatorChar)));
                if (!path.StartsWith(rootPrefix, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"{file.Path} leads out of the folder the disc is extracted into");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var source = Open(file);
                using var copy = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    copy.Write(buffer, 0, read);
                    copied += read;
                    progress?.Report((double)copied / total);
                }
            }

            Directory.Move(partial, target);
        }
        catch
        {
            try
            {
                Directory.Delete(partial, true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"{partial} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
            }

            throw;
        }
    }

    public virtual void Dispose()
    {
    }

    protected void SetFiles(List<DiscEntry> files)
    {
        files.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        Files = files;
        _byPath = null;
        _byUpperPath = null;
    }

    // A file or folder name of a disc, which is a name on every system TT Lab extracts it to: none of the separators, nothing Windows refuses,
    // no '.' or '..'
    internal static string? WhyNotName(string name)
    {
        if (name.Length == 0 || name is "." or "..")
        {
            return "has no name";
        }

        if (name.Any(character => character < ' ' || character is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'))
        {
            return $"is named '{new string(name.Select(character => character < ' ' ? '?' : character).ToArray())}', which has a character a file's name can't";
        }

        return name.EndsWith('.') || name.EndsWith(' ') ? $"is named '{name}', which ends with a dot or a space" : null;
    }

    // Images TT Lab doesn't read, by what they start with
    private static string? WhyNotAnImage(Stream stream)
    {
        Span<byte> start = stackalloc byte[16];
        stream.Position = 0;
        var read = stream.ReadAtLeast(start, start.Length, false);
        start = start[..read];
        if (start.StartsWith("MComprHD"u8))
        {
            return "is a CHD image: convert it to an ISO first (chdman extractdvd)";
        }

        if (start.StartsWith("CISO"u8) || start.StartsWith("ZISO"u8))
        {
            return "is a compressed (CSO or ZSO) image: decompress it to an ISO first";
        }

        if (start.StartsWith(Gzip))
        {
            return "is gzip compressed: decompress it to an ISO first";
        }

        if (start.StartsWith(Zip) || start.StartsWith(SevenZip) || start.StartsWith("Rar!"u8))
        {
            return "is an archive: extract the disc image from it first";
        }

        // A raw CD sector's sync pattern: 2352 bytes a sector instead of an ISO's 2048
        if (start.Length >= 12 && start[0] == 0 && start[11] == 0 && start[1..11].IndexOfAnyExcept((byte)0xFF) < 0)
        {
            return "has raw 2352-byte sectors (a BIN of a BIN/CUE): convert it to an ISO of 2048-byte sectors first";
        }

        return null;
    }
}

// A view of part of an image, read under the image's lock so the image's files can be read from several streams at once
internal sealed class ImageSegment : Stream
{
    private readonly Stream _image;
    private readonly object _gate;
    private readonly long _offset;
    private long _position;

    public ImageSegment(Stream image, object gate, long offset, long length)
    {
        _image = image;
        _gate = gate;
        _offset = offset;
        Length = length;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length { get; }

    public override long Position
    {
        get => _position;
        set => _position = value is >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var count = (int)Math.Min(buffer.Length, Math.Max(0, Length - _position));
        if (count == 0)
        {
            return 0;
        }

        int read;
        lock (_gate)
        {
            _image.Position = _offset + _position;
            read = _image.ReadAtLeast(buffer[..count], count, false);
        }

        if (read < count)
        {
            throw new EndOfStreamException("The disc image ends before the file does");
        }

        _position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => Length + offset
        };
        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
