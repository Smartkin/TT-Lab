using System;
using System.IO;
using System.Text;

namespace TT_Lab.Converter.Converting;

// A sound's WAV file with its loop in a sampler chunk, which audio tools and TT Lab read (Riff.LoadRiff): its first sample and its last one
internal static class WaveFiles
{
    private const int HeaderSize = 12;
    private const int ChunkHeaderSize = 8;
    private const int SamplerSize = 60;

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
        if (loopStart < 0 || loopEnd <= loopStart)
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

        writer.Write(Encoding.ASCII.GetBytes("smpl"));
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
        writer.Flush();
        var bytes = output.ToArray();
        BitConverter.TryWriteBytes(bytes.AsSpan(4), bytes.Length - ChunkHeaderSize);
        return bytes;
    }

    public static uint RateOf(byte[] wave) => BitConverter.ToUInt32(wave, FormatChunk(wave) + ChunkHeaderSize + 4);

    // Where its format chunk starts, as far as a PCM format has
    private static int FormatChunk(byte[] wave)
    {
        const int formatSize = 16;
        var position = HeaderSize;
        while (position + ChunkHeaderSize <= wave.Length)
        {
            var size = BitConverter.ToUInt32(wave, position + 4);
            if (Encoding.ASCII.GetString(wave, position, 4) == "fmt " && size >= formatSize && position + ChunkHeaderSize + formatSize <= wave.Length)
            {
                return position;
            }

            position += ChunkHeaderSize + (int)Math.Min(size + (size & 1), int.MaxValue - position - ChunkHeaderSize);
        }

        throw new InvalidDataException("The WAV file has no format chunk");
    }
}
