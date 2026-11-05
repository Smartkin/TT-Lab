using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Common;

namespace Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives
{
    /// <summary>
    /// A track of a music bank as its header has it, read without its samples
    /// </summary>
    /// <param name="Index">Its place in the bank, what the game plays it by</param>
    /// <param name="Kind">What it is. <see cref="PS2MB.RecordType.InVoiceBank"/> is an entry of the music bank whose track is the same index of
    /// the language's bank, it has no samples of its own</param>
    /// <param name="Offset">Where its record is in the samples' file</param>
    /// <param name="Size">The bytes of its record, a mono track's header included</param>
    /// <param name="SampleRate">Its samples a second, 0 without samples</param>
    /// <param name="StreamValue">Where an interleaved track's samples end in its last block, in bytes (0 for the whole block). 0 on other kinds</param>
    /// <param name="Name">A mono track's name in its header, null for other kinds</param>
    public sealed record MusicBankEntry(Int32 Index, PS2MB.RecordType Kind, Int64 Offset, Int32 Size, Int32 SampleRate, Int32 StreamValue, String Name);

    /// <summary>
    /// A track's samples, one array per channel of the same length (left then right), and the loop its ADPCM flags have
    /// </summary>
    /// <param name="Channels">The samples per channel</param>
    /// <param name="LoopStart">The sample the loop goes back to, -1 when the track has no loop</param>
    /// <param name="LoopEnd">The sample after the loop's last one, -1 when the track has no loop</param>
    public sealed record MusicTrackSamples(Int16[][] Channels, Int32 LoopStart, Int32 LoopEnd);

    /// <summary>
    /// A music bank (a <c>.mh</c> header and its <c>.mb</c> samples) read a track at a time: a bank is hundreds of megabytes, only the header and
    /// each track's mono header are read when it's opened and <see cref="ReadTrack"/> reads what it decodes. Tracks can be read on several threads
    /// at once. What's refused of a bank is an <see cref="InvalidDataException"/> naming the file and the track
    /// </summary>
    public sealed class MusicBank : IDisposable
    {
        // A mono track's header: MSVp, a version word, a zero word, its samples' size and rate (big endian), 12 bytes and its name
        private const Int32 MonoHeaderSize = 0x30;
        private const Int32 MonoNameOffset = 0x20;
        private const Int32 MonoNameSize = 0x10;
        private const UInt32 MonoMagic = 0x7056534D;
        private const Int32 HeaderStart = 8;
        private const Int32 RecordSize = 20;

        private readonly SafeFileHandle _samples;
        private readonly String _name;

        private MusicBank(String name, SafeFileHandle samples, Int32 blockSize, IReadOnlyList<MusicBankEntry> entries)
        {
            _name = name;
            _samples = samples;
            BlockSize = blockSize;
            Entries = entries;
        }

        /// <summary>
        /// The bytes of a side's block of the bank's interleaved tracks
        /// </summary>
        public Int32 BlockSize { get; }

        /// <summary>
        /// The bank's tracks in the order of their indexes
        /// </summary>
        public IReadOnlyList<MusicBankEntry> Entries { get; }

        /// <summary>
        /// Opens the bank of a header and its samples' file
        /// </summary>
        public static MusicBank Open(String headerPath, String samplesPath)
        {
            var name = Path.GetFileName(headerPath);
            var header = new PS2MH();
            var headerLength = new FileInfo(headerPath).Length;
            if (headerLength < HeaderStart)
            {
                throw new InvalidDataException($"{name} is too short to be a music bank's header");
            }

            using (var stream = new FileStream(headerPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(stream))
            {
                var count = reader.ReadInt32();
                if (count < 0 || HeaderStart + (Int64)count * RecordSize > headerLength)
                {
                    throw new InvalidDataException($"{name} says it has {count} tracks, it's only {headerLength} bytes long");
                }

                stream.Position = 0;
                header.Read(reader, (Int32)headerLength);
            }

            var samples = File.OpenHandle(samplesPath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            try
            {
                var entries = header.Records.Select((record, index) => ReadEntry(name, samples, record, index)).ToList();
                if (entries.Any(entry => entry.Kind == PS2MB.RecordType.Interleaved) && (header.BlockSize <= 0 || header.BlockSize % ADPCM.BlockSize != 0))
                {
                    throw new InvalidDataException($"{name} has interleaved tracks and a block size of {header.BlockSize}");
                }

                return new MusicBank(name, samples, header.BlockSize, entries);
            }
            catch
            {
                samples.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Reads and decodes a track, what it keeps is what's read of it. <see cref="PS2MB.RecordType.InVoiceBank"/> has no samples and is refused
        /// </summary>
        public MusicTrackSamples ReadTrack(MusicBankEntry entry)
        {
            switch (entry.Kind)
            {
                case PS2MB.RecordType.Mono:
                    var bytes = ReadBytes(entry.Offset + MonoHeaderSize, entry.Size - MonoHeaderSize);
                    ADPCM.FindLoop(bytes, out var loopStart, out var loopEnd);
                    return new MusicTrackSamples(new[] { ADPCM.Decode(bytes) }, loopStart, loopEnd);
                case PS2MB.RecordType.Interleaved:
                    return ReadInterleaved(entry);
                default:
                    throw new InvalidOperationException($"Track {entry.Index} of {_name} has no samples of its own");
            }
        }

        /// <summary>
        /// Lets go of the samples' file
        /// </summary>
        public void Dispose()
        {
            _samples.Dispose();
        }

        private MusicTrackSamples ReadInterleaved(MusicBankEntry entry)
        {
            var blocks = entry.Size / BlockSize;
            if (entry.Size % BlockSize != 0 || blocks % 2 != 0)
            {
                throw new InvalidDataException($"Track {entry.Index} of {_name} isn't a number of pairs of blocks of {BlockSize} bytes: it's {entry.Size} bytes");
            }

            var bytes = ReadBytes(entry.Offset, entry.Size);
            var perSide = blocks / 2;
            // The stream ends where its last block's data does, the rest of that block is what the tools left there
            var lastBlock = entry.StreamValue > 0 && entry.StreamValue <= BlockSize ? entry.StreamValue : BlockSize;
            var length = perSide == 0 ? 0 : (perSide - 1) * BlockSize + lastBlock;
            var sides = new Byte[2][];
            for (var side = 0; side < 2; side++)
            {
                sides[side] = new Byte[perSide * BlockSize];
                for (var block = 0; block < perSide; block++)
                {
                    bytes.AsSpan((block * 2 + side) * BlockSize, BlockSize).CopyTo(sides[side].AsSpan(block * BlockSize));
                }
            }

            var left = ADPCM.Decode(sides[0].AsSpan(0, length));
            var right = ADPCM.Decode(sides[1].AsSpan(0, length));
            ADPCM.FindLoop(sides[0].AsSpan(0, length), out var loopStart, out var loopEnd);
            if (loopStart < 0)
            {
                ADPCM.FindLoop(sides[1].AsSpan(0, length), out loopStart, out loopEnd);
            }

            if (left.Length != right.Length)
            {
                var samples = Math.Min(left.Length, right.Length);
                left = left.AsSpan(0, samples).ToArray();
                right = right.AsSpan(0, samples).ToArray();
            }

            return new MusicTrackSamples(new[] { left, right }, loopStart, loopEnd);
        }

        private Byte[] ReadBytes(Int64 offset, Int32 count)
        {
            var bytes = new Byte[count];
            var done = 0;
            while (done < count)
            {
                var read = RandomAccess.Read(_samples, bytes.AsSpan(done), offset + done);
                if (read == 0)
                {
                    throw new InvalidDataException($"{_name}'s samples end at {offset + done}, inside a track");
                }

                done += read;
            }

            return bytes;
        }

        private static MusicBankEntry ReadEntry(String name, SafeFileHandle samples, MHRecord record, Int32 index)
        {
            if (record.Type is not (PS2MB.RecordType.Mono or PS2MB.RecordType.Interleaved or PS2MB.RecordType.InVoiceBank))
            {
                throw new InvalidDataException($"Track {index} of {name} is of a kind no bank has: {(Int32)record.Type}");
            }

            if (record.Type == PS2MB.RecordType.InVoiceBank)
            {
                return new MusicBankEntry(index, record.Type, record.Offset, record.Size, record.SampleRate, record.StreamValue, null);
            }

            if (record.Size < 0 || record.SampleRate <= 0 || record.Offset + (Int64)record.Size > RandomAccess.GetLength(samples))
            {
                throw new InvalidDataException($"Track {index} of {name} doesn't fit its samples' file: {record.Size} bytes at {record.Offset}, {record.SampleRate} samples a second");
            }

            if (record.Type == PS2MB.RecordType.Interleaved)
            {
                return new MusicBankEntry(index, record.Type, record.Offset, record.Size, record.SampleRate, record.StreamValue, null);
            }

            if (record.Size < MonoHeaderSize)
            {
                throw new InvalidDataException($"Track {index} of {name} is mono and shorter than a mono track's header");
            }

            Span<Byte> head = stackalloc Byte[MonoHeaderSize];
            if (RandomAccess.Read(samples, head, record.Offset) != MonoHeaderSize || BitConverter.ToUInt32(head) != MonoMagic)
            {
                throw new InvalidDataException($"Track {index} of {name} is mono and has no MSVp header at {record.Offset}");
            }

            var nameBytes = head.Slice(MonoNameOffset, MonoNameSize);
            var length = nameBytes.IndexOf((Byte)0);
            var trackName = Encoding.Latin1.GetString(length < 0 ? nameBytes : nameBytes[..length]);
            return new MusicBankEntry(index, record.Type, record.Offset, record.Size, record.SampleRate, record.StreamValue, trackName);
        }
    }
}
