using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TT_Lab.Tools.Pcsx2;

// A symbol of an ELF's symbol table: its value is its address for the game's data
internal readonly record struct ElfSymbol(string Name, UInt32 Value, UInt32 Size, byte Info, UInt16 SectionIndex)
{
    private const byte GlobalBinding = 1;

    public bool IsDefined => SectionIndex != 0;

    public bool IsGlobal => Info >> 4 == GlobalBinding;
}

// A loaded segment (PT_LOAD): where its bytes are in the file and the address they go to. Past FileSize up to MemorySize it's zeros the
// file doesn't have (.bss)
internal readonly record struct ElfSegment(UInt32 Offset, UInt32 Address, UInt32 FileSize, UInt32 MemorySize);

// A 32 bit little endian ELF as the PS2's executables are, read for what playing a development build needs: its loaded segments, its
// symbol table by the names in its linked string table, and the words its segments put at an address. Every offset and count is checked
// against the file, a file that isn't one is an InvalidDataException
internal sealed class ElfFile
{
    private const UInt32 LoadSegment = 1;
    private const UInt32 SymbolTableSection = 2;
    private const UInt32 StringTableSection = 3;
    private const int SymbolSize = 16;
    // What an entry of a symbol table can be said to be: ELF32's are 16 bytes
    private const int MostSymbolSize = 256;

    private readonly byte[] _bytes;
    private readonly Dictionary<string, ElfSymbol> _symbols = new(StringComparer.Ordinal);

    private ElfFile(byte[] bytes)
    {
        _bytes = bytes;
        var elf = bytes.AsSpan();
        if (elf.Length < 0x34 || !elf[..4].SequenceEqual("\u007fELF"u8))
        {
            throw new InvalidDataException("It isn't an ELF file");
        }

        // EI_CLASS 1 (32 bit), EI_DATA 1 (little endian)
        if (elf[4] != 1 || elf[5] != 1)
        {
            throw new InvalidDataException("It isn't a 32 bit little endian ELF file, a PS2 executable is");
        }

        Entry = BinaryPrimitives.ReadUInt32LittleEndian(elf[0x18..]);
        Segments = ReadSegments(elf);
        ReadSymbols(elf);
    }

    public UInt32 Entry { get; }

    public IReadOnlyList<ElfSegment> Segments { get; }

    // Whether it has a symbol table (a stripped executable hasn't)
    public bool HasSymbols { get; private set; }

    public int SymbolCount => _symbols.Count;

    // PCSX2's CRC, the XOR of the file's 32 bit words (GameExecutable.Crc)
    public UInt32 Crc => GameExecutable.Crc(_bytes);

    public static ElfFile Read(string path)
    {
        return Parse(File.ReadAllBytes(path));
    }

    public static ElfFile Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return new ElfFile(bytes);
    }

    // The symbol of that exact name, a defined global one before a local one of the same name (static functions and data of several files
    // can share a name), none when the table has none of it
    public ElfSymbol? FindSymbol(string name)
    {
        return _symbols.TryGetValue(name, out var symbol) ? symbol : null;
    }

    // The word a loaded segment puts at the address, from the file's bytes: false for an address no segment's file bytes cover (.bss)
    public bool TryReadWord(UInt32 address, out UInt32 word)
    {
        foreach (var segment in Segments)
        {
            if (address >= segment.Address && (UInt64)address + 4 <= (UInt64)segment.Address + segment.FileSize)
            {
                word = BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan((int)(segment.Offset + (address - segment.Address)), 4));
                return true;
            }
        }

        word = 0;
        return false;
    }

    private static List<ElfSegment> ReadSegments(ReadOnlySpan<byte> elf)
    {
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(elf[0x1c..]);
        var size = BinaryPrimitives.ReadUInt16LittleEndian(elf[0x2a..]);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(elf[0x2c..]);
        var segments = new List<ElfSegment>();
        if (count == 0)
        {
            return segments;
        }

        if (size < 32 || (UInt64)offset + (UInt64)size * count > (UInt64)elf.Length)
        {
            throw new InvalidDataException("Its program headers aren't in the file");
        }

        for (var i = 0; i < count; i++)
        {
            var header = elf[(int)(offset + i * size)..];
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LoadSegment)
            {
                continue;
            }

            var segment = new ElfSegment(BinaryPrimitives.ReadUInt32LittleEndian(header[4..]), BinaryPrimitives.ReadUInt32LittleEndian(header[8..]),
                BinaryPrimitives.ReadUInt32LittleEndian(header[16..]), BinaryPrimitives.ReadUInt32LittleEndian(header[20..]));
            if ((UInt64)segment.Offset + segment.FileSize > (UInt64)elf.Length)
            {
                throw new InvalidDataException($"Its segment loaded at {segment.Address:X} has bytes past the file's end");
            }

            segments.Add(segment);
        }

        return segments;
    }

    private readonly record struct Section(UInt32 Type, UInt32 Offset, UInt32 Size, UInt32 Link, UInt32 EntrySize);

    private void ReadSymbols(ReadOnlySpan<byte> elf)
    {
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(elf[0x20..]);
        var size = BinaryPrimitives.ReadUInt16LittleEndian(elf[0x2e..]);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(elf[0x30..]);
        if (count == 0)
        {
            return;
        }

        if (size < 40 || (UInt64)offset + (UInt64)size * count > (UInt64)elf.Length)
        {
            throw new InvalidDataException("Its section headers aren't in the file");
        }

        var sections = new Section[count];
        for (var i = 0; i < count; i++)
        {
            var header = elf[(int)(offset + i * size)..];
            sections[i] = new Section(BinaryPrimitives.ReadUInt32LittleEndian(header[4..]), BinaryPrimitives.ReadUInt32LittleEndian(header[16..]),
                BinaryPrimitives.ReadUInt32LittleEndian(header[20..]), BinaryPrimitives.ReadUInt32LittleEndian(header[24..]),
                BinaryPrimitives.ReadUInt32LittleEndian(header[36..]));
        }

        foreach (var table in sections)
        {
            if (table.Type != SymbolTableSection)
            {
                continue;
            }

            if (table.Link >= sections.Length || sections[table.Link].Type != StringTableSection)
            {
                throw new InvalidDataException("Its symbol table's names aren't in a string table");
            }

            var strings = sections[table.Link];
            if ((UInt64)table.Offset + table.Size > (UInt64)elf.Length || (UInt64)strings.Offset + strings.Size > (UInt64)elf.Length ||
                table.EntrySize != 0 && table.EntrySize is < SymbolSize or > MostSymbolSize)
            {
                throw new InvalidDataException("Its symbol table isn't in the file");
            }

            HasSymbols = true;
            var entrySize = table.EntrySize == 0 ? SymbolSize : (int)table.EntrySize;
            var names = elf.Slice((int)strings.Offset, (int)strings.Size);
            // The first entry is the table's null symbol
            for (var at = entrySize; at + SymbolSize <= table.Size; at += entrySize)
            {
                var entry = elf[(int)(table.Offset + at)..];
                var nameOffset = BinaryPrimitives.ReadUInt32LittleEndian(entry);
                if (nameOffset == 0 || nameOffset >= names.Length)
                {
                    continue;
                }

                var nameBytes = names[(int)nameOffset..];
                var end = nameBytes.IndexOf((byte)0);
                if (end <= 0)
                {
                    continue;
                }

                var symbol = new ElfSymbol(Encoding.UTF8.GetString(nameBytes[..end]), BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]), entry[12], BinaryPrimitives.ReadUInt16LittleEndian(entry[14..]));
                if (!_symbols.TryGetValue(symbol.Name, out var known) || Rank(symbol) > Rank(known))
                {
                    _symbols[symbol.Name] = symbol;
                }
            }
        }
    }

    // A defined global symbol is the name's, then a defined local one, then a reference to it
    private static int Rank(ElfSymbol symbol)
    {
        return symbol.IsDefined ? symbol.IsGlobal ? 2 : 1 : 0;
    }
}
