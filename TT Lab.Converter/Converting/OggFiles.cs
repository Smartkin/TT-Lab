using System;
using System.Collections.Generic;
using System.IO;
using OggVorbisEncoder;
using Encoding = System.Text.Encoding;

namespace TT_Lab.Converter.Converting;

// Tracks as Ogg Vorbis files of the fixed quality. A file's loop is in the LOOPSTART and LOOPLENGTH comments, in samples, what players of game
// music read
internal static class OggFiles
{
    public const string LoopStartTag = "LOOPSTART";
    public const string LoopLengthTag = "LOOPLENGTH";

    private const float Quality = 0.6f;
    private const int ChunkFrames = 4096;
    // More than the encoder's largest block: it holds the last samples back, and its last packet ends a block early without any after them
    private const int PaddingFrames = 8192;
    private const float SampleScale = 32768f;

    // serial tells a file's logical stream apart, the same for the same file makes the bytes the same in every conversion
    public static byte[] Encode(IReadOnlyList<short[]> channels, int sampleRate, int loopStart, int loopEnd, int serial)
    {
        var frames = channels[0].Length;
        var total = frames + PaddingFrames;
        var samples = new float[channels.Count][];
        for (var channel = 0; channel < channels.Count; channel++)
        {
            samples[channel] = new float[total];
            for (var frame = 0; frame < frames; frame++)
            {
                samples[channel][frame] = channels[channel][frame] / SampleScale;
            }
        }

        using var output = new MemoryStream(frames / 4 + (1 << 16));
        var info = VorbisInfo.InitVariableBitRate(channels.Count, sampleRate, Quality);
        var comments = new Comments();
        if (loopStart >= 0 && loopEnd > loopStart)
        {
            comments.AddTag(LoopStartTag, loopStart.ToString());
            comments.AddTag(LoopLengthTag, (loopEnd - loopStart).ToString());
        }

        var stream = new OggStream(serial);
        stream.PacketIn(HeaderPacketBuilder.BuildInfoPacket(info));
        stream.PacketIn(HeaderPacketBuilder.BuildCommentsPacket(comments));
        stream.PacketIn(HeaderPacketBuilder.BuildBooksPacket(info));
        while (stream.PageOut(out var page, true))
        {
            Write(output, page);
        }

        var state = ProcessingState.Create(info);
        var ended = false;
        for (var position = 0; position < total && !ended; position += ChunkFrames)
        {
            state.WriteData(samples, Math.Min(ChunkFrames, total - position), position);
            ended = TakePackets(state, stream, output, frames);
        }

        state.WriteEndOfStream();
        if (!ended)
        {
            TakePackets(state, stream, output, frames);
        }

        return output.ToArray();
    }

    // The packet reaching the track's end is the last one, its granule position saying where the samples end: decoders leave out what's after
    private static bool TakePackets(ProcessingState state, OggStream stream, Stream output, int frames)
    {
        while (state.PacketOut(out var packet))
        {
            var isLast = packet.GranulePosition >= frames || packet.EndOfStream;
            stream.PacketIn(isLast ? new OggPacket(packet.PacketData, true, frames, packet.PacketNumber) : packet);
            while (stream.PageOut(out var page, isLast))
            {
                Write(output, page);
            }

            if (isLast)
            {
                return true;
            }
        }

        return false;
    }

    private static void Write(Stream output, OggPage page)
    {
        output.Write(page.Header);
        output.Write(page.Body);
    }

    // What a file's headers say and where its samples end
    public sealed record Header(int Channels, int SampleRate, IReadOnlyDictionary<string, string> Comments, long Samples);

    // Reads a file's pages: its identification and comment headers and its last page's granule position
    public static Header Read(byte[] file)
    {
        var packets = new List<byte[]>();
        var packet = new MemoryStream();
        var position = 0;
        long samples = 0;
        while (position + 27 <= file.Length)
        {
            if (Encoding.ASCII.GetString(file, position, 4) != "OggS")
            {
                throw new InvalidDataException($"There's no Ogg page at {position}");
            }

            samples = BitConverter.ToInt64(file, position + 6);
            var segments = file[position + 26];
            var body = position + 27 + segments;
            for (var segment = 0; segment < segments; segment++)
            {
                var size = file[position + 27 + segment];
                if (packets.Count < 2)
                {
                    packet.Write(file, body, size);
                    if (size < 255)
                    {
                        packets.Add(packet.ToArray());
                        packet = new MemoryStream();
                    }
                }

                body += size;
            }

            position = body;
        }

        if (packets.Count < 2 || packets[0].Length < 16 || Encoding.ASCII.GetString(packets[0], 1, 6) != "vorbis")
        {
            throw new InvalidDataException("The file has no Vorbis headers");
        }

        return new Header(packets[0][11], BitConverter.ToInt32(packets[0], 12), ReadComments(packets[1]), samples);
    }

    private static Dictionary<string, string> ReadComments(byte[] packet)
    {
        var comments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var position = 7;
        position += 4 + BitConverter.ToInt32(packet, position);
        var count = BitConverter.ToInt32(packet, position);
        position += 4;
        for (var index = 0; index < count; index++)
        {
            var length = BitConverter.ToInt32(packet, position);
            var comment = Encoding.UTF8.GetString(packet, position + 4, length);
            position += 4 + length;
            var equals = comment.IndexOf('=');
            if (equals > 0)
            {
                comments[comment[..equals]] = comment[(equals + 1)..];
            }
        }

        return comments;
    }
}
