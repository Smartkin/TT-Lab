using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TT_Lab.Tools.Pcsx2;

namespace TT_Lab.Pc.Tables;

// What the loaded segments of a game executable hold by address, and every pointer among their words that leads to a text
internal sealed class ExecutableData
{
    public const UInt32 WordSize = 4;
    // Every name in the game's tables is a few words long
    private const int MostTextLength = 0x80;

    private readonly byte[] _file;
    private readonly IReadOnlyList<ElfSegment> _segments;
    private readonly SortedDictionary<UInt32, string> _pointers = [];

    // An InvalidDataException for what isn't an executable of the PS2's
    public ExecutableData(byte[] file)
    {
        _file = file;
        _segments = ElfFile.Parse(file).Segments;
        foreach (var (address, word) in Words())
        {
            if (Text(word) is { } text)
            {
                _pointers[address] = text;
            }
        }
    }

    // Every word of the segments
    public IEnumerable<(UInt32 Address, UInt32 Word)> Words()
    {
        foreach (var segment in _segments)
        {
            for (var at = (WordSize - segment.Address % WordSize) % WordSize; at + WordSize <= segment.FileSize; at += WordSize)
            {
                yield return (segment.Address + at, BinaryPrimitives.ReadUInt32LittleEndian(_file.AsSpan((int)(segment.Offset + at))));
            }
        }
    }

    // The word at the address, 0 where nothing is loaded
    public UInt32 Word(UInt32 address)
    {
        var bytes = From(address);
        return bytes.Length < WordSize ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }

    // The bytes from the address to the end of its segment, none where nothing is loaded from the file
    public ReadOnlySpan<byte> From(UInt32 address)
    {
        foreach (var segment in _segments)
        {
            if (address >= segment.Address && address - segment.Address < segment.FileSize)
            {
                var skipped = (int)(address - segment.Address);
                return _file.AsSpan((int)segment.Offset + skipped, (int)segment.FileSize - skipped);
            }
        }

        return [];
    }

    // The text the pointer at the address leads to, none when it leads to anything else
    public string? TextAt(UInt32 address) => _pointers.GetValueOrDefault(address);

    // Where the pointers to texts of a kind are, in the order of their addresses
    public IEnumerable<UInt32> PointersTo(Func<string, bool> isOne) => _pointers.Where(pointer => isOne(pointer.Value)).Select(pointer => pointer.Key);

    // The addresses of the longest run of pointers to texts of a kind with that many bytes from one to the next, none when there's no pointer to one
    public IReadOnlyList<UInt32> LongestRun(Func<string, bool> isOne, UInt32 stride)
    {
        var found = PointersTo(isOne).ToList();
        var addresses = found.ToHashSet();
        IReadOnlyList<UInt32> longest = [];
        foreach (var start in found)
        {
            var run = new List<UInt32>();
            for (var address = start; addresses.Contains(address); address += stride)
            {
                run.Add(address);
            }

            if (run.Count > longest.Count)
            {
                longest = run;
            }
        }

        return longest;
    }

    // The addresses of a table's pointers, none when one of them doesn't lead to a text
    public IReadOnlyList<UInt32> Table(UInt32 start, UInt32 stride, int count)
    {
        var table = Enumerable.Range(0, count).Select(index => start + (UInt32)index * stride).ToList();
        return table.All(_pointers.ContainsKey) ? table : [];
    }

    private string? Text(UInt32 address)
    {
        var bytes = From(address);
        bytes = bytes[..Math.Min(bytes.Length, MostTextLength)];
        var length = bytes.IndexOf((byte)0);
        return length <= 0 || bytes[..length].ContainsAnyExceptInRange((byte)' ', (byte)'~') ? null : Encoding.ASCII.GetString(bytes[..length]);
    }
}
