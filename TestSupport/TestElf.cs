using System.Buffers.Binary;
using System.Text;
using TT_Lab.Tools.Pcsx2;

namespace TT_Lab.Tests.Support;

// ELF32 little endian executables made in tests, laid out like the PS2's: one loaded segment from LoadAddress (a .data section over it)
// holding the words given at their addresses, a symbol table (.symtab and its .strtab) of the symbols given as defined global objects, and,
// when a CRC is asked for, a word appended the way the decomp's tools/ps2_crc.py appends it: the file padded to whole words, then the word
// that makes the XOR of every word the CRC
public static class TestElf
{
    public const uint LoadAddress = 0x100000;
    public const int SegmentOffset = 0x1000;

    // Where the development build's symbols are in the ones Development makes (made up: the real build's are elsewhere)
    public const uint GameControllerAddress = 0x2dba08;
    public const uint ChunkManagerAddress = 0x2dc228;
    public const uint StartChunkAddress = 0x2de000;
    public const uint VersionAddress = 0x2db1ec;

    private const int ElfHeaderSize = 0x34;
    private const int ProgramHeaderSize = 0x20;
    private const int SectionHeaderSize = 0x28;

    public static byte[] Make(IReadOnlyDictionary<string, uint> symbols, IReadOnlyDictionary<uint, uint>? words = null, uint? crc = null, bool symbolTable = true)
    {
        words ??= new Dictionary<uint, uint>();
        var end = LoadAddress + 0x100u;
        foreach (var address in words.Keys.Concat(symbols.Values))
        {
            if (address < LoadAddress)
            {
                throw new ArgumentException($"{address:X} is below the segment's {LoadAddress:X}");
            }

            end = Math.Max(end, address + 4);
        }

        var segmentSize = (int)((end - LoadAddress + 15) & ~15u);
        var bytes = new byte[SegmentOffset + segmentSize];
        foreach (var (address, word) in words)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(SegmentOffset + (int)(address - LoadAddress)), word);
        }

        // Names: .shstrtab's and .strtab's, each starting with the empty name
        var sectionNames = new MemoryStream();
        sectionNames.WriteByte(0);
        int SectionName(string name)
        {
            var at = (int)sectionNames.Length;
            sectionNames.Write(Encoding.ASCII.GetBytes(name + "\0"));
            return at;
        }

        var sections = new List<(int Name, uint Type, uint Address, int Offset, int Size, uint Link, uint Info, uint EntrySize)>
        {
            (0, 0, 0, 0, 0, 0, 0, 0),
            (SectionName(".data"), 1, LoadAddress, SegmentOffset, segmentSize, 0, 0, 0)
        };
        var tail = new MemoryStream();
        if (symbolTable)
        {
            var names = new MemoryStream();
            names.WriteByte(0);
            var table = new byte[16 * (symbols.Count + 1)];
            var index = 1;
            foreach (var (name, value) in symbols)
            {
                var entry = table.AsSpan(16 * index++);
                BinaryPrimitives.WriteUInt32LittleEndian(entry, (uint)names.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], value);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], 4);
                // A global object of section 1
                entry[12] = 0x11;
                BinaryPrimitives.WriteUInt16LittleEndian(entry[14..], 1);
                names.Write(Encoding.UTF8.GetBytes(name + "\0"));
            }

            var symbolsAt = bytes.Length + (int)tail.Length;
            tail.Write(table);
            var namesAt = bytes.Length + (int)tail.Length;
            tail.Write(names.ToArray());
            sections.Add((SectionName(".symtab"), 2, 0, symbolsAt, table.Length, (uint)sections.Count + 1, 1, 16));
            sections.Add((SectionName(".strtab"), 3, 0, namesAt, (int)names.Length, 0, 0, 0));
        }

        var sectionNamesIndex = sections.Count;
        var shstrtabName = SectionName(".shstrtab");
        var sectionNamesAt = bytes.Length + (int)tail.Length;
        tail.Write(sectionNames.ToArray());
        sections.Add((shstrtabName, 3, 0, sectionNamesAt, (int)sectionNames.Length, 0, 0, 0));
        while (tail.Length % 4 != 0)
        {
            tail.WriteByte(0);
        }

        var sectionHeadersAt = bytes.Length + (int)tail.Length;
        foreach (var section in sections)
        {
            var header = new byte[SectionHeaderSize];
            BinaryPrimitives.WriteInt32LittleEndian(header, section.Name);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), section.Type);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), section.Address);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), section.Offset);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), section.Size);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), section.Link);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), section.Info);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(36), section.EntrySize);
            tail.Write(header);
        }

        var elf = bytes.AsSpan();
        "\u007fELF"u8.CopyTo(elf);
        elf[4] = 1;
        elf[5] = 1;
        elf[6] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(elf[0x10..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(elf[0x12..], 8);
        BinaryPrimitives.WriteUInt32LittleEndian(elf[0x14..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(elf[0x18..], LoadAddress);
        BinaryPrimitives.WriteUInt32LittleEndian(elf[0x1c..], ElfHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(elf[0x20..], sectionHeadersAt);
        BinaryPrimitives.WriteUInt16LittleEndian(elf[0x28..], ElfHeaderSize);
        BinaryPrimitives.WriteUInt16LittleEndian(elf[0x2a..], ProgramHeaderSize);
        BinaryPrimitives.WriteUInt16LittleEndian(elf[0x2c..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(elf[0x2e..], SectionHeaderSize);
        BinaryPrimitives.WriteUInt16LittleEndian(elf[0x30..], (ushort)sections.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(elf[0x32..], (ushort)sectionNamesIndex);
        var segment = elf[ElfHeaderSize..];
        BinaryPrimitives.WriteUInt32LittleEndian(segment, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(segment[4..], SegmentOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(segment[8..], LoadAddress);
        BinaryPrimitives.WriteUInt32LittleEndian(segment[12..], LoadAddress);
        BinaryPrimitives.WriteUInt32LittleEndian(segment[16..], (uint)segmentSize);
        BinaryPrimitives.WriteUInt32LittleEndian(segment[20..], (uint)segmentSize);
        BinaryPrimitives.WriteUInt32LittleEndian(segment[24..], 7);
        BinaryPrimitives.WriteUInt32LittleEndian(segment[28..], 0x10);

        byte[] made = [.. bytes, .. tail.ToArray()];
        return crc is { } wanted ? WithCrc(made, wanted) : made;
    }

    // The file padded to whole words and the word giving it the CRC appended, like tools/ps2_crc.py
    public static byte[] WithCrc(byte[] file, uint crc)
    {
        byte[] padded = [.. file, .. new byte[(4 - file.Length % 4) % 4]];
        return [.. padded, .. BitConverter.GetBytes(GameExecutable.Crc(padded) ^ crc)];
    }

    // A retail release's executable as far as Play's patch (GameExecutable.Patch) reads it: one loaded segment from LoadAddress covering every
    // address the patch touches, the release's bytes at them, no symbols and no CRC word (WithCrc gives it the release's)
    internal static byte[] RetailLike(GameRelease release)
    {
        var elf = new byte[SegmentOffset + 0x20b000];
        "\u007fELF"u8.CopyTo(elf);
        BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(0x1c), ElfHeaderSize);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(0x2a), ProgramHeaderSize);
        BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(0x2c), 1);
        var header = elf.AsSpan(ElfHeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], SegmentOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], LoadAddress);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], (uint)(elf.Length - SegmentOffset));
        "cdrom0:\\"u8.CopyTo(At(release.LoosePrefix));
        "rb batch=Crash6\\Crash"u8.CopyTo(At(release.LaunchArguments));
        BinaryPrimitives.WriteUInt32LittleEndian(At(release.StartChunkLoad), 0x3c050000 | (release.BeachLiteral + 0x8000) >> 16);
        BinaryPrimitives.WriteUInt32LittleEndian(At(release.StartChunkLoad + 8), 0x24a50000 | release.BeachLiteral & 0xffff);
        new Random(5).NextBytes(At(0x200000)[..64]);
        return elf;

        Span<byte> At(uint address) => elf.AsSpan((int)(SegmentOffset + address - LoadAddress));
    }

    // A retail release's executable as far as Play's patch and the recorded cutscenes' fixes (CutscenePatch) read it: RetailLike with the
    // release's words where the fixes go, given the release's CRC
    internal static byte[] CutsceneRetail(GameRelease release)
    {
        var elf = RetailLike(release);
        foreach (var word in CutscenePatch.Of(release).Words)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan((int)(SegmentOffset + word.Address - LoadAddress)), word.Retail);
        }

        return WithCrc(elf, release.Crc);
    }

    // A development build of the engine: its four symbols, the version word and the development build's CRC, without the symbols named
    public static byte[] Development(uint version = 1, uint? crc = DevelopmentBuild.Crc, params string[] without)
    {
        var symbols = new Dictionary<string, uint>
        {
            [DevelopmentBuild.GameControllerSymbol] = GameControllerAddress,
            [DevelopmentBuild.ChunkManagerSymbol] = ChunkManagerAddress,
            [DevelopmentBuild.StartChunkSymbol] = StartChunkAddress,
            [DevelopmentBuild.VersionSymbol] = VersionAddress,
            ["main"] = LoadAddress + 0x40
        };
        foreach (var name in without)
        {
            symbols.Remove(name);
        }

        return Make(symbols, new Dictionary<uint, uint> { [VersionAddress] = version, [LoadAddress + 0x40] = 0x27bdffd0 }, crc);
    }
}
