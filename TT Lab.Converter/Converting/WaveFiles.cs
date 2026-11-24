using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TT_Lab.Converter.Converting;

// The WAV files of tracks and sounds. A loop is in a sampler chunk, which audio tools and TT Lab read (Riff.LoadRiff): its first sample and its last one
internal static class WaveFiles
{
    private const int HeaderSize = 12;
    private const int ChunkHeaderSize = 8;
    private const int FormatSize = 16;
    private const int SamplerSize = 60;
    private const ushort Pcm = 1;
    private const int BufferFrames = 4096;

    // A track's file as 16 bit PCM, written straight from its channels (left then right): it's never in memory whole next to them
    public static void Write(Stream output, IReadOnlyList<short[]> channels, int sampleRate, int loopStart, int loopEnd)
    {
        var frames = channels[0].Length;
        var frameSize = channels.Count * sizeof(short);
        var samplesSize = (long)frames * frameSize;
        var hasLoop = HasLoop(loopStart, loopEnd);
        var size = HeaderSize + ChunkHeaderSize + FormatSize + ChunkHeaderSize + samplesSize + (hasLoop ? ChunkHeaderSize + SamplerSize : 0);
        using var writer = new BinaryWriter(output, Encoding.ASCII, true);
        writer.Write("RIFF"u8);
        writer.Write(checked((uint)(size - ChunkHeaderSize)));
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(FormatSize);
        writer.Write(Pcm);
        writer.Write((ushort)channels.Count);
        writer.Write(sampleRate);
        writer.Write(sampleRate * frameSize);
        writer.Write((ushort)frameSize);
        writer.Write((ushort)(sizeof(short) * 8));
        writer.Write("data"u8);
        writer.Write((uint)samplesSize);
        var buffer = new short[BufferFrames * channels.Count];
        for (var start = 0; start < frames; start += BufferFrames)
        {
            var count = Math.Min(BufferFrames, frames - start);
            for (var channel = 0; channel < channels.Count; channel++)
            {
                var samples = channels[channel].AsSpan(start, count);
                for (var frame = 0; frame < count; frame++)
                {
                    buffer[frame * channels.Count + channel] = samples[frame];
                }
            }

            writer.Write(MemoryMarshal.AsBytes(buffer.AsSpan(0, count * channels.Count)));
        }

        if (hasLoop)
        {
            WriteLoop(writer, (uint)sampleRate, loopStart, loopEnd);
        }
    }

    // The same samples played at another rate
    public static byte[] WithRate(byte[] wave, uint rate)
    {
        var bytes = (byte[])wave.Clone();
        var format = FormatChunk(wave);
        var blockAlign = BitConverter.ToUInt16(wave, format + ChunkHeaderSize + 12);
        BitConverter.TryWriteBytes(bytes.AsSpan(format + ChunkHeaderSize + 4), rate);
        BitConverter.TryWriteBytes(bytes.AsSpan(format + ChunkHeaderSize + 8), rate * blockAlign);
        return bytes;
    }

    public static byte[] WithLoop(byte[] wave, int loopStart, int loopEnd)
    {
        if (!HasLoop(loopStart, loopEnd))
        {
            return wave;
        }

        var rate = RateOf(wave);
        using var output = new MemoryStream(wave.Length + ChunkHeaderSize + SamplerSize);
        using var writer = new BinaryWriter(output);
        writer.Write(wave, 0, HeaderSize);
        var position = HeaderSize;
        while (position + ChunkHeaderSize <= wave.Length)
        {
            var size = BitConverter.ToUInt32(wave, position + 4);
            var total = (int)Math.Min(ChunkHeaderSize + (long)size + (size & 1), wave.Length - position);
            if (Encoding.ASCII.GetString(wave, position, 4) != "smpl")
            {
                writer.Write(wave, position, total);
            }

            position += total;
        }

        WriteLoop(writer, rate, loopStart, loopEnd);
        writer.Flush();
        var bytes = output.ToArray();
        BitConverter.TryWriteBytes(bytes.AsSpan(4), bytes.Length - ChunkHeaderSize);
        return bytes;
    }

    public static uint RateOf(byte[] wave) => BitConverter.ToUInt32(wave, FormatChunk(wave) + ChunkHeaderSize + 4);

    private static bool HasLoop(int loopStart, int loopEnd) => loopStart >= 0 && loopEnd > loopStart;

    private static void WriteLoop(BinaryWriter writer, uint rate, int loopStart, int loopEnd)
    {
        writer.Write("smpl"u8);
        writer.Write(SamplerSize);
        writer.Write(0);
        writer.Write(0);
        writer.Write(rate == 0 ? 0 : (int)(1_000_000_000L / rate));
        writer.Write(60);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(1);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(loopStart);
        writer.Write(loopEnd - 1);
        writer.Write(0);
        writer.Write(0);
    }

    // Where its format chunk starts, as far as a PCM format has
    private static int FormatChunk(byte[] wave)
    {
        var position = HeaderSize;
        while (position + ChunkHeaderSize <= wave.Length)
        {
            var size = BitConverter.ToUInt32(wave, position + 4);
            if (Encoding.ASCII.GetString(wave, position, 4) == "fmt " && size >= FormatSize && position + ChunkHeaderSize + FormatSize <= wave.Length)
            {
                return position;
            }

            position += ChunkHeaderSize + (int)Math.Min(size + (size & 1), int.MaxValue - position - ChunkHeaderSize);
        }

        throw new InvalidDataException("The WAV file has no format chunk");
    }
}
