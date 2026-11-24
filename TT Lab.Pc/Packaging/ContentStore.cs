using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace TT_Lab.Pc.Packaging;

// What an entry holds: its SHA-256 in lowercase hex and its length. Equal contents are the same content
internal sealed record Content(string Hash, long Size);

// The contents of a package being made, before they have paths: each different one once, by its hash, compressed as it comes in (from any
// number of threads) into a spool file of the store's own, which the package is put together of (ResourceZip). The spool goes with the store
internal sealed class ContentStore : IDisposable
{
    internal readonly record struct Stored(long Offset, long Length, long Size, uint Crc, bool IsDeflated);

    private readonly object _lock = new();
    private readonly Dictionary<string, Stored> _contents = new(StringComparer.Ordinal);
    private readonly FileStream _spool;
    private readonly string _spoolFile;
    private long _end;

    public ContentStore(string spoolFile)
    {
        _spoolFile = spoolFile;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(spoolFile))!);
        _spool = new FileStream(spoolFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.None);
    }

    public static Content ContentOf(ReadOnlySpan<byte> bytes) => new(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length);

    // Keeps the content. Deflated only when it's asked for and smaller so
    public Content Add(byte[] bytes, bool deflate)
    {
        var content = ContentOf(bytes);
        lock (_lock)
        {
            if (_contents.ContainsKey(content.Hash))
            {
                return content;
            }
        }

        var stored = bytes;
        var isDeflated = false;
        if (deflate && Deflated(bytes) is { } smaller)
        {
            stored = smaller;
            isDeflated = true;
        }

        var crc = Crc32.Of(bytes);
        lock (_lock)
        {
            if (!_contents.ContainsKey(content.Hash))
            {
                _spool.Position = _end;
                _spool.Write(stored);
                _contents[content.Hash] = new Stored(_end, stored.Length, bytes.Length, crc, isDeflated);
                _end += stored.Length;
            }
        }

        return content;
    }

    public bool Has(Content content)
    {
        lock (_lock)
        {
            return _contents.ContainsKey(content.Hash);
        }
    }

    // The content's bytes as they were added
    public byte[] Read(Content content)
    {
        var stored = Find(content);
        var bytes = new byte[stored.Length];
        lock (_lock)
        {
            _spool.Position = stored.Offset;
            _spool.ReadExactly(bytes);
        }

        if (!stored.IsDeflated)
        {
            return bytes;
        }

        var result = new byte[stored.Size];
        using var deflated = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress);
        deflated.ReadExactly(result);
        return result;
    }

    internal Stored Find(Content content)
    {
        lock (_lock)
        {
            return _contents.TryGetValue(content.Hash, out var stored) ? stored : throw new InvalidOperationException($"The content {content.Hash} isn't in the store");
        }
    }

    // The bytes the package gets of a content, as they're stored
    internal void CopyTo(Stored stored, Stream target, byte[] buffer)
    {
        var left = stored.Length;
        var position = stored.Offset;
        while (left > 0)
        {
            int read;
            lock (_lock)
            {
                _spool.Position = position;
                read = _spool.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            }

            if (read == 0)
            {
                throw new EndOfStreamException($"{_spoolFile} is shorter than it was written");
            }

            target.Write(buffer, 0, read);
            position += read;
            left -= read;
        }
    }

    private static byte[]? Deflated(byte[] bytes)
    {
        using var output = new MemoryStream(bytes.Length / 2 + 64);
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
        {
            deflate.Write(bytes);
        }

        return output.Length < bytes.Length ? output.ToArray() : null;
    }

    public void Dispose()
    {
        _spool.Dispose();
        File.Delete(_spoolFile);
    }
}
