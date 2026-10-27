using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace TT_Lab.Patching;

// What a patch is made for and makes: the files' SHA-256 (lowercase hex) and lengths
internal sealed record BinaryPatchInfo(string SourceSha256, long SourceLength, string TargetSha256, long TargetLength);

// TT Lab's binary patch (TTLXPAT1, .ttpatch), what an engine mod carries of its executable: bsdiff 4.3's algorithm (THIRD-PARTY-NOTICES.md)
// with Brotli in place of bzip2 and both files checked by their hashes. A header (the magic, the format, the source's SHA-256 and length, the
// target's SHA-256 and length, the three blocks' lengths, little endian), then three Brotli blocks (quality 11, window 24): the control
// block of bsdiff's (add, copy, seek) triples as ZigZag varints, the diff block of the bytes added to the source's, the extra block of the
// bytes copied as they are. Applying refuses a patch made for another source, any count, read or write outside the files, a target past
// 64 MB, a block with more or less than the patch uses, and a target of another hash. It streams: the blocks are decompressed as they're
// used and the target written as it's made
internal static class BinaryPatch
{
    public const string FormatName = "TTLXPAT1";
    public const string Extension = ".ttpatch";
    public const int Format = 1;
    public const long MostFileBytes = 64 << 20;

    private const int HeaderLength = 116;
    private const int BrotliQuality = 11;
    private const int BrotliWindow = 24;
    private const int ChunkBytes = 1 << 16;
    private const int MostVarintBytes = 10;

    public static byte[] Create(ReadOnlySpan<byte> source, ReadOnlySpan<byte> target)
    {
        using var patch = new MemoryStream();
        Create(source, target, patch);
        return patch.ToArray();
    }

    public static void Create(ReadOnlySpan<byte> source, ReadOnlySpan<byte> target, Stream output)
    {
        if (source.Length > MostFileBytes || target.Length > MostFileBytes)
        {
            throw new ArgumentException($"A patch is made of files of at most {MostFileBytes} bytes");
        }

        using var control = new BlockWriter();
        using var diff = new BlockWriter();
        using var extra = new BlockWriter();
        Diff(source, target, control, diff, extra);
        var blocks = new[] { control.Finish(), diff.Finish(), extra.Finish() };

        Span<byte> header = stackalloc byte[HeaderLength];
        "TTLXPAT1"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], Format);
        SHA256.HashData(source, header[12..44]);
        BinaryPrimitives.WriteInt64LittleEndian(header[44..], source.Length);
        SHA256.HashData(target, header[52..84]);
        BinaryPrimitives.WriteInt64LittleEndian(header[84..], target.Length);
        for (var i = 0; i < blocks.Length; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(header[(92 + 8 * i)..], blocks[i].Length);
        }

        output.Write(header);
        foreach (var block in blocks)
        {
            output.Write(block);
        }
    }

    // The target the patch makes of the source, refused (InvalidDataException naming why) when the patch isn't for the source or isn't one
    public static byte[] Apply(ReadOnlySpan<byte> source, ReadOnlySpan<byte> patch)
    {
        var info = Info(patch);
        var target = new byte[info.TargetLength];
        using var output = new MemoryStream(target);
        Apply(source, patch, info, output);
        return target;
    }

    // Writes the target into the output as it's made: one that's refused partway leaves what was written of it, which the caller drops
    public static void Apply(ReadOnlySpan<byte> source, Stream patch, Stream output)
    {
        var header = new byte[HeaderLength];
        patch.ReadExactlyOrRefuse(header);
        var info = Info(header, false);
        var blocks = BlockLengths(header);
        long length = blocks.Control + blocks.Diff + blocks.Extra;
        if (patch.CanSeek && patch.Length - patch.Position != length)
        {
            throw new InvalidDataException("The patch's blocks aren't the lengths its header says: it's cut short or has more after them");
        }

        // As much as the stream has, not what the header claims
        using var whole = new MemoryStream();
        whole.Write(header);
        var buffer = new byte[ChunkBytes];
        for (long left = length; left > 0;)
        {
            var read = patch.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (read == 0)
            {
                throw new InvalidDataException("The patch is cut short");
            }

            whole.Write(buffer, 0, read);
            left -= read;
        }

        if (patch.ReadByte() >= 0)
        {
            throw new InvalidDataException("The patch has more after its blocks");
        }

        Apply(source, whole.GetBuffer().AsSpan(0, (int)whole.Length), info, output);
    }

    public static BinaryPatchInfo Info(ReadOnlySpan<byte> patch) => Info(patch, true);

    // What the patch's header says, without the blocks after it
    public static BinaryPatchInfo Info(Stream patch)
    {
        var header = new byte[HeaderLength];
        patch.ReadExactlyOrRefuse(header);
        return Info(header, false);
    }

    private static BinaryPatchInfo Info(ReadOnlySpan<byte> patch, bool whole)
    {
        if (patch.Length < HeaderLength || !patch.StartsWith("TTLXPAT1"u8))
        {
            throw new InvalidDataException($"The file isn't a TT Lab binary patch ({FormatName})");
        }

        var format = BinaryPrimitives.ReadUInt32LittleEndian(patch[8..]);
        if (format != Format)
        {
            throw new InvalidDataException($"The patch is of format {format}, this TT Lab reads {Format}");
        }

        var sourceLength = BinaryPrimitives.ReadInt64LittleEndian(patch[44..]);
        var targetLength = BinaryPrimitives.ReadInt64LittleEndian(patch[84..]);
        if (sourceLength is < 0 or > MostFileBytes || targetLength is < 0 or > MostFileBytes)
        {
            throw new InvalidDataException($"The patch is for files of {sourceLength} and {targetLength} bytes, a patch's files have at most {MostFileBytes}");
        }

        var blocks = BlockLengths(patch);
        if (whole && blocks.Control + blocks.Diff + blocks.Extra != patch.Length - HeaderLength)
        {
            throw new InvalidDataException("The patch's blocks aren't the lengths its header says: it's cut short or has more after them");
        }

        return new BinaryPatchInfo(Hex(patch[12..44]), sourceLength, Hex(patch[52..84]), targetLength);
    }

    private static (int Control, int Diff, int Extra) BlockLengths(ReadOnlySpan<byte> header)
    {
        // A block can't be larger than what compresses into it at its worst: past the files' bytes and some
        const long mostBlockBytes = 2 * MostFileBytes + (1 << 20);
        var lengths = new long[3];
        for (var i = 0; i < 3; i++)
        {
            lengths[i] = BinaryPrimitives.ReadInt64LittleEndian(header[(92 + 8 * i)..]);
            if (lengths[i] is < 0 or > mostBlockBytes)
            {
                throw new InvalidDataException($"The patch's block {i + 1} is {lengths[i]} bytes long, not a block's length");
            }
        }

        return ((int)lengths[0], (int)lengths[1], (int)lengths[2]);
    }

    private static void Apply(ReadOnlySpan<byte> source, ReadOnlySpan<byte> patch, BinaryPatchInfo info, Stream output)
    {
        if (source.Length != info.SourceLength || Hex(SHA256.HashData(source)) != info.SourceSha256)
        {
            throw new InvalidDataException($"The patch is made for another file (of {info.SourceLength} bytes, SHA-256 {info.SourceSha256})");
        }

        var (controlLength, diffLength, extraLength) = BlockLengths(patch);
        var control = new BlockReader(patch.Slice(HeaderLength, controlLength), "control");
        var diff = new BlockReader(patch.Slice(HeaderLength + controlLength, diffLength), "diff");
        var extra = new BlockReader(patch.Slice(HeaderLength + controlLength + diffLength, extraLength), "extra");
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var chunk = ArrayPool<byte>.Shared.Rent(ChunkBytes);
            try
            {
                long sourceAt = 0;
                long targetAt = 0;
                long triples = 0;
                var targetLength = info.TargetLength;
                while (targetAt < targetLength)
                {
                    // Every triple after the first makes a byte of the target at least
                    if (++triples > targetLength + 1)
                    {
                        throw new InvalidDataException("The patch's control block goes on without making the target");
                    }

                    var add = control.ReadVarint();
                    var copy = control.ReadVarint();
                    var seek = control.ReadVarint();
                    if (add < 0 || copy < 0 || add > targetLength - targetAt || copy > targetLength - targetAt - add)
                    {
                        throw new InvalidDataException("The patch writes outside its target");
                    }

                    if (add > 0 && (sourceAt < 0 || add > source.Length - sourceAt))
                    {
                        throw new InvalidDataException("The patch reads outside its source");
                    }

                    for (long done = 0; done < add;)
                    {
                        var count = (int)Math.Min(ChunkBytes, add - done);
                        var bytes = chunk.AsSpan(0, count);
                        diff.ReadExactly(bytes);
                        var from = source.Slice((int)(sourceAt + done), count);
                        for (var i = 0; i < count; i++)
                        {
                            bytes[i] += from[i];
                        }

                        Write(output, hash, bytes);
                        done += count;
                    }

                    sourceAt += add;
                    targetAt += add;
                    for (long done = 0; done < copy;)
                    {
                        var count = (int)Math.Min(ChunkBytes, copy - done);
                        var bytes = chunk.AsSpan(0, count);
                        extra.ReadExactly(bytes);
                        Write(output, hash, bytes);
                        done += count;
                    }

                    targetAt += copy;
                    if (seek < -sourceAt || seek > source.Length - sourceAt)
                    {
                        throw new InvalidDataException("The patch seeks outside its source");
                    }

                    sourceAt += seek;
                }

                control.End();
                diff.End();
                extra.End();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }

            var made = Hex(hash.GetHashAndReset());
            if (made != info.TargetSha256)
            {
                throw new InvalidDataException($"The patch made a file of SHA-256 {made}, not the {info.TargetSha256} it says: it's damaged");
            }
        }
        finally
        {
            control.Dispose();
            diff.Dispose();
            extra.Dispose();
        }
    }

    private static void Write(Stream output, IncrementalHash hash, ReadOnlySpan<byte> bytes)
    {
        output.Write(bytes);
        hash.AppendData(bytes);
    }

    // bsdiff 4.3's diff: for each place of the target the longest match the source has (a binary search of its suffix array), taken once
    // it's longer by 8 than what the last match's offset gives there, the bytes between extended forward from the last match and backward
    // from the new one as long as at least half of them agree, their differences going to the diff block, what neither covers to the extra
    private static void Diff(ReadOnlySpan<byte> source, ReadOnlySpan<byte> target, BlockWriter control, BlockWriter diff, BlockWriter extra)
    {
        var suffixes = SuffixSort.Sort(source);
        var triples = new TripleWriter(control);
        var differences = new byte[ChunkBytes];
        int scan = 0, length = 0, position = 0, lastScan = 0, lastPosition = 0, lastOffset = 0;
        while (scan < target.Length)
        {
            var oldScore = 0;
            var scored = scan += length;
            for (; scan < target.Length; scan++)
            {
                length = Search(suffixes, source, target[scan..], out position);
                for (; scored < scan + length; scored++)
                {
                    if (Agrees(source, target, scored + lastOffset, scored))
                    {
                        oldScore++;
                    }
                }

                if (length == oldScore && length != 0 || length > oldScore + 8)
                {
                    break;
                }

                if (Agrees(source, target, scan + lastOffset, scan))
                {
                    oldScore--;
                }
            }

            if (length == oldScore && scan != target.Length)
            {
                continue;
            }

            int agreeing = 0, bestForward = 0, forward = 0;
            for (var i = 0; lastScan + i < scan && lastPosition + i < source.Length;)
            {
                if (source[lastPosition + i] == target[lastScan + i])
                {
                    agreeing++;
                }

                i++;
                if (agreeing * 2 - i > bestForward * 2 - forward)
                {
                    bestForward = agreeing;
                    forward = i;
                }
            }

            var backward = 0;
            if (scan < target.Length)
            {
                int bestBackward = 0;
                agreeing = 0;
                for (var i = 1; scan >= lastScan + i && position >= i; i++)
                {
                    if (source[position - i] == target[scan - i])
                    {
                        agreeing++;
                    }

                    if (agreeing * 2 - i > bestBackward * 2 - backward)
                    {
                        bestBackward = agreeing;
                        backward = i;
                    }
                }
            }

            // Where the two extensions overlap, the split that agrees most
            if (lastScan + forward > scan - backward)
            {
                var overlap = lastScan + forward - (scan - backward);
                int score = 0, bestScore = 0, split = 0;
                for (var i = 0; i < overlap; i++)
                {
                    if (target[lastScan + forward - overlap + i] == source[lastPosition + forward - overlap + i])
                    {
                        score++;
                    }

                    if (target[scan - backward + i] == source[position - backward + i])
                    {
                        score--;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        split = i + 1;
                    }
                }

                forward += split - overlap;
                backward -= split;
            }

            for (var done = 0; done < forward;)
            {
                var count = Math.Min(differences.Length, forward - done);
                for (var i = 0; i < count; i++)
                {
                    differences[i] = (byte)(target[lastScan + done + i] - source[lastPosition + done + i]);
                }

                diff.Write(differences.AsSpan(0, count));
                done += count;
            }

            extra.Write(target[(lastScan + forward)..(scan - backward)]);
            triples.Add(forward, scan - backward - (lastScan + forward), position - backward - (lastPosition + forward));
            lastScan = scan - backward;
            lastPosition = position - backward;
            lastOffset = position - scan;
        }

        triples.Finish();
    }

    private static bool Agrees(ReadOnlySpan<byte> source, ReadOnlySpan<byte> target, int sourceAt, int targetAt)
    {
        return sourceAt >= 0 && sourceAt < source.Length && source[sourceAt] == target[targetAt];
    }

    // The source's suffix sharing the longest start with the target, and how long that is
    private static int Search(int[] suffixes, ReadOnlySpan<byte> source, ReadOnlySpan<byte> target, out int position)
    {
        var start = 0;
        var end = source.Length;
        while (end - start >= 2)
        {
            var middle = start + (end - start) / 2;
            var suffix = source[suffixes[middle]..];
            var compared = Math.Min(suffix.Length, target.Length);
            if (suffix[..compared].SequenceCompareTo(target[..compared]) < 0)
            {
                start = middle;
            }
            else
            {
                end = middle;
            }
        }

        var atStart = source[suffixes[start]..].CommonPrefixLength(target);
        var atEnd = source[suffixes[end]..].CommonPrefixLength(target);
        if (atStart > atEnd)
        {
            position = suffixes[start];
            return atStart;
        }

        position = suffixes[end];
        return atEnd;
    }

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    private static void ReadExactlyOrRefuse(this Stream stream, Span<byte> buffer)
    {
        if (stream.ReadAtLeast(buffer, buffer.Length, false) != buffer.Length)
        {
            throw new InvalidDataException("The patch is cut short");
        }
    }

    // The triples written as ZigZag varints, a triple of nothing to add or copy put into the seek of the one before it: only the first can be
    // one, which applying counts on
    private sealed class TripleWriter(BlockWriter control)
    {
        private readonly byte[] _varints = new byte[3 * MostVarintBytes];
        private (long Add, long Copy, long Seek)? _pending;

        public void Add(long add, long copy, long seek)
        {
            if (add == 0 && copy == 0 && _pending is { } pending)
            {
                _pending = (pending.Add, pending.Copy, pending.Seek + seek);
                return;
            }

            Flush();
            _pending = (add, copy, seek);
        }

        public void Finish() => Flush();

        private void Flush()
        {
            if (_pending is not { } pending)
            {
                return;
            }

            var length = Varint(pending.Add, 0);
            length = Varint(pending.Copy, length);
            length = Varint(pending.Seek, length);
            control.Write(_varints.AsSpan(0, length));
            _pending = null;
        }

        private int Varint(long value, int at)
        {
            var zigZag = (ulong)((value << 1) ^ (value >> 63));
            while (zigZag >= 0x80)
            {
                _varints[at++] = (byte)(zigZag | 0x80);
                zigZag >>= 7;
            }

            _varints[at++] = (byte)zigZag;
            return at;
        }
    }

    // A Brotli block compressed as it's written
    private sealed class BlockWriter : IDisposable
    {
        private readonly MemoryStream _block = new();
        private readonly byte[] _input = new byte[ChunkBytes];
        private readonly byte[] _output = new byte[ChunkBytes];
        private BrotliEncoder _encoder = new(BrotliQuality, BrotliWindow);
        private int _buffered;

        public void Write(ReadOnlySpan<byte> bytes)
        {
            while (bytes.Length > 0)
            {
                var count = Math.Min(bytes.Length, _input.Length - _buffered);
                bytes[..count].CopyTo(_input.AsSpan(_buffered));
                _buffered += count;
                bytes = bytes[count..];
                if (_buffered == _input.Length)
                {
                    Compress(false);
                }
            }
        }

        public byte[] Finish()
        {
            Compress(true);
            return _block.ToArray();
        }

        public void Dispose()
        {
            _encoder.Dispose();
        }

        private void Compress(bool final)
        {
            var input = _input.AsSpan(0, _buffered);
            while (true)
            {
                var status = _encoder.Compress(input, _output, out var consumed, out var written, final);
                _block.Write(_output, 0, written);
                input = input[consumed..];
                if (status == System.Buffers.OperationStatus.Done && input.Length == 0)
                {
                    break;
                }

                if (status == System.Buffers.OperationStatus.InvalidData)
                {
                    throw new InvalidOperationException("Brotli couldn't compress a patch's block");
                }
            }

            _buffered = 0;
        }
    }

    // A Brotli block decompressed as it's read, its bytes through a buffer of its own
    private ref struct BlockReader
    {
        private readonly ReadOnlySpan<byte> _block;
        private readonly string _name;
        private readonly byte[] _buffer;
        private BrotliDecoder _decoder;
        private int _consumed;
        private int _start;
        private int _end;
        private bool _done;

        public BlockReader(ReadOnlySpan<byte> block, string name)
        {
            _block = block;
            _name = name;
            _buffer = ArrayPool<byte>.Shared.Rent(ChunkBytes);
            _decoder = new BrotliDecoder();
        }

        public long ReadVarint()
        {
            ulong value = 0;
            for (var i = 0; i < MostVarintBytes; i++)
            {
                if (_start == _end && !Refill())
                {
                    throw new InvalidDataException($"The patch's {_name} block ends in a number");
                }

                var part = _buffer[_start++];
                if (i == MostVarintBytes - 1 && part > 1)
                {
                    throw new InvalidDataException($"The patch's {_name} block has a number past 64 bits");
                }

                value |= (ulong)(part & 0x7F) << (7 * i);
                if ((part & 0x80) == 0)
                {
                    return (long)(value >> 1) ^ -(long)(value & 1);
                }
            }

            throw new InvalidDataException($"The patch's {_name} block has a number past 64 bits");
        }

        public void ReadExactly(Span<byte> destination)
        {
            while (destination.Length > 0)
            {
                if (_start == _end && !Refill())
                {
                    throw new InvalidDataException($"The patch's {_name} block has less than the patch uses");
                }

                var count = Math.Min(destination.Length, _end - _start);
                _buffer.AsSpan(_start, count).CopyTo(destination);
                _start += count;
                destination = destination[count..];
            }
        }

        // Nothing left to read, the block's stream ended with its last byte
        public void End()
        {
            if (_start != _end || Refill())
            {
                throw new InvalidDataException($"The patch's {_name} block has more than the patch uses");
            }

            if (_consumed != _block.Length)
            {
                throw new InvalidDataException($"The patch's {_name} block has more after its stream");
            }
        }

        public void Dispose()
        {
            _decoder.Dispose();
            ArrayPool<byte>.Shared.Return(_buffer);
        }

        // False at the stream's end
        private bool Refill()
        {
            while (!_done)
            {
                var status = _decoder.Decompress(_block[_consumed..], _buffer.AsSpan(0, ChunkBytes), out var consumed, out var written);
                _consumed += consumed;
                _start = 0;
                _end = written;
                switch (status)
                {
                    case System.Buffers.OperationStatus.Done:
                        _done = true;
                        break;
                    case System.Buffers.OperationStatus.NeedMoreData when consumed == 0 && written == 0:
                        throw new InvalidDataException($"The patch's {_name} block is cut short");
                    case System.Buffers.OperationStatus.InvalidData:
                        throw new InvalidDataException($"The patch's {_name} block isn't Brotli");
                }

                if (written > 0)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
