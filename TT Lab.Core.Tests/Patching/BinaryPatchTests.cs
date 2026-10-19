using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using TT_Lab.Mods;
using TT_Lab.Patching;
using Xunit.Abstractions;

namespace TT_Lab.Tests.Patching;

public sealed class BinaryPatchTests(ITestOutputHelper output)
{
    private static byte[] Random(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // What an executable looks like to the diff: code of repeated shapes, tables and stretches of zeros
    private static byte[] ExecutableLike(int length, int seed)
    {
        var random = new Random(seed);
        var bytes = new byte[length];
        for (var at = 0; at < length;)
        {
            var count = Math.Min(length - at, random.Next(16, 4096));
            switch (random.Next(4))
            {
                case 0:
                    break;
                case 1:
                    random.NextBytes(bytes.AsSpan(at, count));
                    break;
                default:
                    for (var i = 0; i + 4 <= count; i += 4)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at + i), 0x24000000u | (uint)random.Next(0x400) << 16 | (uint)random.Next(0x100));
                    }

                    break;
            }

            at += count;
        }

        return bytes;
    }

    public static TheoryData<string, byte[], byte[]> Pairs()
    {
        var source = Random(64 << 10, 1);
        var block = Random(3000, 2);
        return new TheoryData<string, byte[], byte[]>
        {
            { "unrelated", source, Random(50 << 10, 3) },
            { "identical", source, source },
            { "a block inserted", source, [.. source[..20000], .. block, .. source[20000..]] },
            { "a block deleted", source, [.. source[..20000], .. source[23000..]] },
            { "blocks moved", source, [.. source[40000..], .. source[..40000]] },
            { "words changed", source, source.Select((value, i) => i % 1000 == 7 ? (byte)(value + 1) : value).ToArray() },
            { "an empty source", [], block },
            { "an empty target", source, [] },
            { "both empty", [], [] },
            { "one byte", [1], [2] },
            { "repeated bytes", new byte[10000], [.. new byte[5000], 1, .. new byte[5000]] }
        };
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void APatchMakesItsTargetOfItsSource(string name, byte[] source, byte[] target)
    {
        var patch = BinaryPatch.Create(source, target);

        Assert.True(target.AsSpan().SequenceEqual(BinaryPatch.Apply(source, patch)), name);
        var info = BinaryPatch.Info(patch);
        Assert.Equal(new BinaryPatchInfo(Sha256(source), source.Length, Sha256(target), target.Length), info);
        // The same patch twice, and through streams
        Assert.Equal(patch, BinaryPatch.Create(source, target));
        using var made = new MemoryStream();
        BinaryPatch.Apply(source, new MemoryStream(patch), made);
        Assert.Equal(target, made.ToArray());
        Assert.Equal(info, BinaryPatch.Info(new MemoryStream(patch)));
    }

    // The header, then three Brotli blocks: the triples as ZigZag varints, the differences, the bytes copied
    [Fact]
    public void APatchIsLaidOutTheFormatsWay()
    {
        var source = Random(30000, 4);
        var target = (byte[])source.Clone();
        target[100]++;
        Array.Copy(Random(500, 5), 0, target, 20000, 500);
        var patch = BinaryPatch.Create(source, target);

        Assert.Equal("TTLXPAT1"u8.ToArray(), patch[..8]);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(8)));
        Assert.Equal(SHA256.HashData(source), patch[12..44]);
        Assert.Equal(source.Length, BinaryPrimitives.ReadInt64LittleEndian(patch.AsSpan(44)));
        Assert.Equal(SHA256.HashData(target), patch[52..84]);
        Assert.Equal(target.Length, BinaryPrimitives.ReadInt64LittleEndian(patch.AsSpan(84)));
        var lengths = Enumerable.Range(0, 3).Select(i => (int)BinaryPrimitives.ReadInt64LittleEndian(patch.AsSpan(92 + 8 * i))).ToArray();
        Assert.Equal(patch.Length, 116 + lengths.Sum());

        var control = Decompress(patch.AsSpan(116, lengths[0]));
        var diff = Decompress(patch.AsSpan(116 + lengths[0], lengths[1]));
        var extra = Decompress(patch.AsSpan(116 + lengths[0] + lengths[1], lengths[2]));
        var triples = Triples(control);
        Assert.Equal(diff.Length, triples.Sum(triple => triple.Add));
        Assert.Equal(extra.Length, triples.Sum(triple => triple.Copy));
        Assert.Equal(target.Length, diff.Length + extra.Length);
        // bsdiff's way of making the target: the differences added to the source's bytes, the extra bytes, the source's place moved
        var made = new List<byte>();
        long sourceAt = 0, diffAt = 0, extraAt = 0;
        foreach (var (add, copy, seek) in triples)
        {
            made.AddRange(Enumerable.Range(0, (int)add).Select(i => (byte)(diff[diffAt + i] + source[sourceAt + i])));
            made.AddRange(extra.Skip((int)extraAt).Take((int)copy));
            sourceAt += add + seek;
            diffAt += add;
            extraAt += copy;
        }

        Assert.Equal(target, made);
        Assert.Equal(BinaryPatch.FormatName, EngineManifest.BinaryPatchFormat);
        Assert.Equal(".ttpatch", BinaryPatch.Extension);
    }

    // A patch put together by hand from the format's description, for a made-up pair: what applies is the format, not the writer's choices
    [Fact]
    public void APatchMadeByHandFromTheFormatApplies()
    {
        var source = "ABCDEFGH"u8.ToArray();
        var target = "ABCxyzDEFGH!ABC"u8.ToArray();
        // "ABC" added to nothing, "xyz" copied; "DEFGH" added, "!" copied, back 8; "ABC" added
        var patch = Patch(source, target, [3, 3, 0, 5, 1, -8, 3, 0, 0], new byte[11], "xyz!"u8.ToArray());

        Assert.Equal(target, BinaryPatch.Apply(source, patch));
        // Differences added to the source's bytes
        var shifted = "BBCxyzEEFGH!ABC"u8.ToArray();
        Assert.Equal(shifted, BinaryPatch.Apply(source, Patch(source, shifted, [3, 3, 0, 5, 1, -8, 3, 0, 0], [1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0], "xyz!"u8.ToArray())));
    }

    public static TheoryData<string, Func<byte[], byte[], byte[]>, string> BrokenPatches => new()
    {
        { "adding past the target", (source, target) => Patch(source, target, [16, 0, 0], new byte[16], []), "writes outside its target" },
        { "copying past the target", (source, target) => Patch(source, target, [0, 16, 0], [], new byte[16]), "writes outside its target" },
        { "a negative count", (source, target) => Patch(source, target, [-1, 0, 0], [], []), "writes outside its target" },
        { "reading past the source", (source, target) => Patch(source, target, [0, 0, 6, 8, 0, 0], new byte[8], []), "reads outside its source" },
        { "seeking before the source", (source, target) => Patch(source, target, [3, 0, -4], new byte[3], []), "seeks outside its source" },
        { "triples making nothing", (source, target) => Patch(source, target, Enumerable.Repeat(0L, 300).ToArray(), [], []), "goes on without making the target" },
        { "a number past 64 bits", (source, target) => Patch(source, target, [], [], [], control: [0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x01]), "past 64 bits" },
        { "a block ending in a number", (source, target) => Patch(source, target, [], [], [], control: [0x80]), "ends in a number" },
        { "a diff block too short", (source, target) => Patch(source, target, [8, 0, 0], new byte[4], []), "less than the patch uses" },
        { "a diff block too long", (source, target) => Patch(source, target, [8, 0, 0], new byte[9], []), "more than the patch uses" },
        { "an extra block too long", (source, target) => Patch(source, target, [8, 0, 0], new byte[8], [1]), "more than the patch uses" },
        { "more after a block's stream", (source, target) => Patch(source, target, [8, 0, 0], new byte[8], [], extraTrailing: [0x3B]), "more after its stream" },
        { "a block that isn't Brotli", (source, target) => Patch(source, target, [8, 0, 0], new byte[8], [], diffRaw: [0xFF, 0xFF, 0xFF, 0xFF]), "isn't Brotli" },
        { "a target of another hash", (source, target) => Patch(source, target, [8, 0, 0], new byte[8], [], targetHash: SHA256.HashData([1])), "it's damaged" },
        { "another source", (source, target) => Patch([.. source[..^1], 0], target, [8, 0, 0], new byte[8], []), "made for another file" },
        { "a target past 64 MB", (source, target) => SetLong(Patch(source, target, [8, 0, 0], new byte[8], []), 84, 65L << 20), "at most" },
        { "a negative block", (source, target) => SetLong(Patch(source, target, [8, 0, 0], new byte[8], []), 100, -1), "not a block's length" },
        { "a newer format", (source, target) => SetInt(Patch(source, target, [8, 0, 0], new byte[8], []), 8, 2), "format 2" },
        { "another magic", (source, target) => SetInt(Patch(source, target, [8, 0, 0], new byte[8], []), 0, 0x42534442), "isn't a TT Lab binary patch" },
        { "more after the blocks", (source, target) => [.. Patch(source, target, [8, 0, 0], new byte[8], []), 0], "cut short or has more" },
        { "cut short", (source, target) => Patch(source, target, [8, 0, 0], new byte[8], [])[..^1], "cut short or has more" }
    };

    [Theory]
    [MemberData(nameof(BrokenPatches))]
    public void ABrokenPatchIsRefusedWithWhy(string name, Func<byte[], byte[], byte[]> make, string expected)
    {
        var source = "ABCDEFGH"u8.ToArray();
        var target = "ABCDEFGH"u8.ToArray();

        var exception = Assert.Throws<InvalidDataException>(() => BinaryPatch.Apply(source, make(source, target)));
        Assert.Contains(expected, exception.Message);
        output.WriteLine($"{name}: {exception.Message}");
    }

    // No change of a byte makes another target: it's refused, or it changed nothing the patch makes (a Brotli window that's never used)
    [Fact]
    public void NoByteOfAPatchChangedMakesAnotherTarget()
    {
        var source = Random(4000, 6);
        var target = source.Select((value, i) => i % 97 == 0 ? (byte)(value ^ 0x5A) : value).Concat(Random(300, 7)).ToArray();
        var patch = BinaryPatch.Create(source, target);
        var refused = 0;
        for (var i = 0; i < patch.Length; i++)
        {
            foreach (var flip in new byte[] { 0x01, 0x80 })
            {
                var changed = (byte[])patch.Clone();
                changed[i] ^= flip;
                try
                {
                    Assert.Equal(target, BinaryPatch.Apply(source, changed));
                }
                catch (InvalidDataException)
                {
                    refused++;
                }
            }
        }

        // Every change in the header and nearly every one in the blocks
        Assert.True(refused > patch.Length * 2 * 9 / 10, $"{refused} of {patch.Length * 2} changes refused");
    }

    [Fact]
    public void APatchCutShortAnywhereIsRefused()
    {
        var source = Random(2000, 8);
        var patch = BinaryPatch.Create(source, [.. source[500..], .. Random(100, 9)]);

        for (var length = 0; length < patch.Length; length++)
        {
            Assert.Throws<InvalidDataException>(() => BinaryPatch.Apply(source, patch.AsSpan(0, length)));
            Assert.Throws<InvalidDataException>(() => BinaryPatch.Apply(source, new MemoryStream(patch, 0, length), new MemoryStream()));
        }
    }

    // A header claiming blocks of hundreds of megabytes over a stream of a few bytes allocates what the stream has
    [Fact]
    public void BlockLengthsArentTakenAtTheirWord()
    {
        var source = "ABCDEFGH"u8.ToArray();
        var patch = SetLong(SetLong(Patch(source, source, [8, 0, 0], new byte[8], []), 100, 120L << 20), 108, 120L << 20);

        var allocated = GC.GetAllocatedBytesForCurrentThread();
        Assert.Contains("cut short", Assert.Throws<InvalidDataException>(() => BinaryPatch.Apply(source, new UnseekableStream(patch), new MemoryStream())).Message);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - allocated < 4 << 20);
        Assert.Contains("cut short or has more", Assert.Throws<InvalidDataException>(() => BinaryPatch.Apply(source, new MemoryStream(patch), new MemoryStream())).Message);
    }

    // bsdiff's point: a block moved is a seek, its bytes come from the source
    [Fact]
    public void AMovedBlockGivesASmallPatch()
    {
        var source = Random(1 << 20, 10);
        var target = (byte[])source.Clone();
        source.AsSpan(100000, 65536).CopyTo(target.AsSpan(700000));
        source.AsSpan(700000, 65536).CopyTo(target.AsSpan(100000));

        var patch = BinaryPatch.Create(source, target);

        Assert.True(patch.Length < 4096, $"{patch.Length} bytes");
        Assert.Equal(target, BinaryPatch.Apply(source, patch));
    }

    // About the size of the decomp's executable: the retail one is 2 MB, the normal build 3 MB
    [Fact]
    public void AnExecutableOfFourMegabytesIsPatchedInSeconds()
    {
        var source = ExecutableLike(4 << 20, 11);
        var target = (byte[])source.Clone();
        var random = new Random(12);
        for (var i = 0; i < 2000; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(random.Next(target.Length / 4) * 4), (uint)random.Next());
        }

        target = [.. target[..1000000], .. ExecutableLike(200000, 13), .. target[1000000..3000000], .. target[3500000..]];

        var timer = Stopwatch.StartNew();
        var patch = BinaryPatch.Create(source, target);
        var made = timer.Elapsed;
        Assert.Equal(target, BinaryPatch.Apply(source, patch));
        output.WriteLine($"made in {made.TotalSeconds:0.00} s, applied in {(timer.Elapsed - made).TotalSeconds:0.00} s, {patch.Length} bytes");
        Assert.True(made < TimeSpan.FromSeconds(20), $"{made.TotalSeconds} s");
    }

    [Fact]
    public void FilesPastTheLimitArentPatched()
    {
        Assert.Throws<ArgumentException>(() => BinaryPatch.Create(new byte[(64 << 20) + 1], []));
    }

    // The patch of the triples (ZigZag varints), the diff and extra bytes as given, each block Brotli of the format's settings
    private static byte[] Patch(byte[] source, byte[] target, long[] triples, byte[] diff, byte[] extra, byte[]? control = null, byte[]? extraTrailing = null,
        byte[]? diffRaw = null, byte[]? targetHash = null)
    {
        var controlBytes = control ?? triples.SelectMany(Varint).ToArray();
        byte[][] blocks = [Compress(controlBytes), diffRaw ?? Compress(diff), [.. Compress(extra), .. extraTrailing ?? []]];
        var patch = new byte[116 + blocks.Sum(block => block.Length)];
        "TTLXPAT1"u8.CopyTo(patch);
        BinaryPrimitives.WriteUInt32LittleEndian(patch.AsSpan(8), 1);
        SHA256.HashData(source).CopyTo(patch, 12);
        BinaryPrimitives.WriteInt64LittleEndian(patch.AsSpan(44), source.Length);
        (targetHash ?? SHA256.HashData(target)).CopyTo(patch, 52);
        BinaryPrimitives.WriteInt64LittleEndian(patch.AsSpan(84), target.Length);
        var at = 116;
        for (var i = 0; i < 3; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(patch.AsSpan(92 + 8 * i), blocks[i].Length);
            blocks[i].CopyTo(patch, at);
            at += blocks[i].Length;
        }

        return patch;
    }

    private static IEnumerable<byte> Varint(long value)
    {
        var zigZag = (ulong)((value << 1) ^ (value >> 63));
        while (zigZag >= 0x80)
        {
            yield return (byte)(zigZag | 0x80);
            zigZag >>= 7;
        }

        yield return (byte)zigZag;
    }

    private static List<(long Add, long Copy, long Seek)> Triples(byte[] control)
    {
        var values = new List<long>();
        ulong value = 0;
        var shift = 0;
        foreach (var part in control)
        {
            value |= (ulong)(part & 0x7F) << shift;
            shift += 7;
            if ((part & 0x80) == 0)
            {
                values.Add((long)(value >> 1) ^ -(long)(value & 1));
                value = 0;
                shift = 0;
            }
        }

        return values.Chunk(3).Select(triple => (triple[0], triple[1], triple[2])).ToList();
    }

    private static byte[] Compress(byte[] bytes)
    {
        using var encoder = new BrotliEncoder(11, 24);
        var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(bytes.Length) + 64];
        encoder.Compress(bytes, compressed, out _, out var written, true);
        return compressed[..written];
    }

    private static byte[] Decompress(ReadOnlySpan<byte> block)
    {
        using var decompressed = new MemoryStream();
        using (var brotli = new BrotliStream(new MemoryStream(block.ToArray()), CompressionMode.Decompress))
        {
            brotli.CopyTo(decompressed);
        }

        return decompressed.ToArray();
    }

    private static byte[] SetLong(byte[] patch, int at, long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(patch.AsSpan(at), value);
        return patch;
    }

    private static byte[] SetInt(byte[] patch, int at, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(patch.AsSpan(at), value);
        return patch;
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class UnseekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
