using System.Text;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;

namespace TT_Lab.Tests.Support;

/// <summary>
/// Music banks made up the way the game's are: a .mh header of a track count, a block size and 20 bytes a track, and a .mb of the tracks' records on
/// 2048 byte boundaries. A mono track is its MSVp header (0x30 bytes, the sizes big endian, a name) and its ADPCM blocks, an interleaved one its
/// sides' blocks alternating, each side's last block padded with what the tools left there
/// </summary>
public static class TestMusicBanks
{
    public const Int32 BlockSize = 0x1000;
    public const Int32 SampleRate = 32000;

    private const Int32 RecordAlignment = 0x800;

    /// <summary>
    /// A track of a bank: samples of a side make a record, the same object of a record twice is the one record under two indexes, like the game's
    /// repeated "undefined" entries
    /// </summary>
    public sealed record Track(PS2MB.RecordType Kind, string? Name = null, short[]? Left = null, short[]? Right = null, int LoopStart = -1, int LoopEnd = -1, Track? SameAs = null);

    public static Track Mono(string name, short[] samples, int loopStart = -1, int loopEnd = -1) => new(PS2MB.RecordType.Mono, name, samples, null, loopStart, loopEnd);

    public static Track Interleaved(short[] left, short[] right, int loopStart = -1, int loopEnd = -1) => new(PS2MB.RecordType.Interleaved, null, left, right, loopStart, loopEnd);

    public static Track InVoiceBank() => new(PS2MB.RecordType.InVoiceBank);

    public static Track Repeat(Track track) => track with { SameAs = track };

    /// <summary>
    /// A ramp of the length that doesn't decode to silence
    /// </summary>
    public static short[] Samples(int length, int step = 37) => Enumerable.Range(0, length).Select(index => (short)(index * step % 20000 - 10000)).ToArray();

    public static (string Header, string Samples) Write(string folder, string name, params Track[] tracks)
    {
        Directory.CreateDirectory(folder);
        var header = Path.Combine(folder, $"{name}.mh");
        var samples = Path.Combine(folder, $"{name}.mb");
        using var data = new MemoryStream();
        var written = new Dictionary<Track, (long Offset, int Size, int End)>();
        using var head = new BinaryWriter(File.Create(header));
        head.Write(tracks.Length);
        head.Write(BlockSize);
        foreach (var track in tracks)
        {
            if (track.Kind == PS2MB.RecordType.InVoiceBank)
            {
                head.Write((int)track.Kind);
                head.Write(0);
                head.Write(0u);
                head.Write(0);
                head.Write(0);
                continue;
            }

            if (track.SameAs == null || !written.TryGetValue(track.SameAs, out var record))
            {
                var bytes = track.Kind == PS2MB.RecordType.Mono ? MonoRecord(track) : InterleavedRecord(track);
                var offset = data.Position;
                data.Write(bytes);
                data.Position = (data.Position + RecordAlignment - 1) / RecordAlignment * RecordAlignment;
                data.SetLength(data.Position);
                record = (offset, bytes.Length, track.Kind == PS2MB.RecordType.Mono ? 0 : LastBlockEnd(track));
                written[track.SameAs ?? track] = record;
            }

            head.Write((int)track.Kind);
            head.Write(record.Size);
            head.Write((uint)record.Offset);
            head.Write(SampleRate);
            head.Write(record.End);
        }

        File.WriteAllBytes(samples, data.ToArray());
        return (header, samples);
    }

    private static byte[] MonoRecord(Track track)
    {
        var blocks = ADPCM.Encode(track.Left, track.LoopStart, track.LoopEnd);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes("MSVp"));
        writer.Write(0x20000000u);
        writer.Write(0);
        writer.Write(BigEndian(blocks.Length));
        writer.Write(BigEndian(SampleRate));
        writer.Write(new byte[12]);
        var name = new byte[0x10];
        Encoding.ASCII.GetBytes(track.Name!).CopyTo(name, 0);
        writer.Write(name);
        writer.Write(blocks);
        return stream.ToArray();
    }

    private static int BigEndian(int value) => System.Net.IPAddress.HostToNetworkOrder(value);

    // Encoded the way the streams are: no end block, the bytes in the last block what the header says, garbage after them
    private static byte[] Blocks(short[] samples, int loopStart, int loopEnd)
    {
        var blocks = ADPCM.Encode(samples, loopStart, loopEnd);
        return loopStart >= 0 ? blocks : blocks[..(blocks.Length - ADPCM.BlockSize)];
    }

    private static int LastBlockEnd(Track track)
    {
        var length = Blocks(track.Left!, track.LoopStart, track.LoopEnd).Length % BlockSize;
        return length == 0 ? BlockSize : length;
    }

    private static byte[] InterleavedRecord(Track track)
    {
        var left = Blocks(track.Left!, track.LoopStart, track.LoopEnd);
        var right = Blocks(track.Right!, track.LoopStart, track.LoopEnd);
        var perSide = (left.Length + BlockSize - 1) / BlockSize;
        var record = new byte[perSide * 2 * BlockSize];
        Array.Fill(record, (byte)0xCD);
        for (var block = 0; block < perSide; block++)
        {
            var leftStart = block * BlockSize;
            left.AsSpan(leftStart, Math.Min(BlockSize, left.Length - leftStart)).CopyTo(record.AsSpan(block * 2 * BlockSize));
            right.AsSpan(leftStart, Math.Min(BlockSize, right.Length - leftStart)).CopyTo(record.AsSpan((block * 2 + 1) * BlockSize));
        }

        return record;
    }
}
