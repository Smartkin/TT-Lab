using System.Buffers.Binary;
using System.Text;
using TT_Lab.Libraries;

namespace TT_Lab.Tests.Support;

// Disc images made in tests: tiny ISO 9660 images the way the PS2 disc has its files (a primary volume descriptor, a terminator, a UDF
// bridge's recognition sequence after it when asked, directories of records that never cross a sector, names with their ";1" version),
// XDVDFS images of XboxImageMaker, and the files that tell a release: a SYSTEM.CNF, an executable of a release's CRC and an Xbox
// executable's certificate. Make tells where each entry's directory record is, for tests that break them
public static class TinyIso
{
    public const int SectorSize = 2048;
    public const int PrimaryDescriptorOffset = 16 * SectorSize;
    // The root directory's record in the primary volume descriptor
    public const int RootRecordOffset = PrimaryDescriptorOffset + 156;

    // The image, the offset of every entry's directory record by its path ('/' between folders, as given) and every directory's sector
    public sealed record Image(byte[] Bytes, IReadOnlyDictionary<string, int> Records, IReadOnlyDictionary<string, int> DirectorySectors);

    // flags gives an entry's record more flags (0x80 several extents), by its path
    public static Image Make(IEnumerable<(string Path, byte[] Content)> files, bool udf = false, bool versions = true, Func<string, byte>? flags = null)
    {
        var root = new Folder(string.Empty, null);
        foreach (var (path, content) in files)
        {
            var parts = path.Split('/');
            var folder = root;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                folder = folder.Folders.FirstOrDefault(child => child.Name == parts[i]) ?? folder.Add(new Folder(parts[i], folder));
            }

            folder.Files.Add((parts[^1], path, content));
        }

        var folders = new List<Folder>();
        var pending = new Queue<Folder>([root]);
        while (pending.TryDequeue(out var folder))
        {
            folders.Add(folder);
            folder.Folders.ForEach(pending.Enqueue);
        }

        var sector = 18 + (udf ? 3 : 0);
        foreach (var folder in folders)
        {
            folder.Sector = sector;
            folder.Size = Layout(Records(folder, versions).Select(record => record.Length)).Size;
            sector += folder.Size / SectorSize;
        }

        var fileSectors = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var file in folders.SelectMany(folder => folder.Files))
        {
            fileSectors[file.Path] = sector;
            sector += (file.Content.Length + SectorSize - 1) / SectorSize;
        }

        var image = new byte[sector * SectorSize];
        WriteDescriptor(image, 16, 1, "CD001");
        WriteBoth32(image, PrimaryDescriptorOffset + 80, (uint)sector);
        WriteBoth16(image, PrimaryDescriptorOffset + 120, 1);
        WriteBoth16(image, PrimaryDescriptorOffset + 124, 1);
        WriteBoth16(image, PrimaryDescriptorOffset + 128, SectorSize);
        Encoding.ASCII.GetBytes("PLAYSTATION".PadRight(32)).CopyTo(image, PrimaryDescriptorOffset + 8);
        Encoding.ASCII.GetBytes("TINY".PadRight(32)).CopyTo(image, PrimaryDescriptorOffset + 40);
        image[PrimaryDescriptorOffset + 881] = 1;
        WriteRecord(image, RootRecordOffset, [0], root.Sector, root.Size, 0x02);
        WriteDescriptor(image, 17, 0xFF, "CD001");
        if (udf)
        {
            WriteDescriptor(image, 18, 0, "BEA01");
            WriteDescriptor(image, 19, 0, "NSR02");
            WriteDescriptor(image, 20, 0, "TEA01");
        }

        var records = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            var list = Records(folder, versions).ToList();
            var (offsets, _) = Layout(list.Select(record => record.Length));
            for (var i = 0; i < list.Count; i++)
            {
                var (identifier, path, isFolder, _) = list[i];
                var at = folder.Sector * SectorSize + offsets[i];
                var (extent, length) = i switch
                {
                    0 => (folder.Sector, folder.Size),
                    1 => (folder.Parent?.Sector ?? folder.Sector, folder.Parent?.Size ?? folder.Size),
                    _ when isFolder => (folders.Single(child => child.Path == path).Sector, folders.Single(child => child.Path == path).Size),
                    _ => (fileSectors[path!], Content(folders, path!).Length)
                };
                WriteRecord(image, at, identifier, extent, length, (byte)((isFolder ? 0x02 : 0) | (path != null ? flags?.Invoke(path) ?? 0 : 0)));
                if (path != null)
                {
                    records[path] = at;
                }
            }
        }

        foreach (var folder in folders)
        {
            foreach (var (_, path, content) in folder.Files)
            {
                content.CopyTo(image, fileSectors[path] * SectorSize);
            }
        }

        return new Image(image, records, folders.ToDictionary(folder => folder.Path, folder => folder.Sector, StringComparer.Ordinal));
    }

    // An XDVDFS image of the files, made by XboxImageMaker through a folder of its own
    public static byte[] Xdvdfs(IEnumerable<(string Path, byte[] Content)> files)
    {
        var folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var source = Path.Combine(folder, "files");
            foreach (var (path, content) in files)
            {
                var file = Path.Combine(source, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, content);
            }

            var image = Path.Combine(folder, "image.iso");
            XboxImageMaker.Make(source, image);
            return File.ReadAllBytes(image);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // BOOT2 = cdrom0:\<executable>;1 and VER = <version>
    public static byte[] SystemCnf(string executable, string version, string mode = "PAL")
    {
        return Encoding.ASCII.GetBytes($"BOOT2 = cdrom0:\\{executable};1\r\nVER = {version}\r\nVMODE = {mode}\r\n");
    }

    // An executable of the length (a multiple of 4) whose words XOR to the CRC, like GameExecutable.Patch balances its own: the last word
    // makes up for the others
    public static byte[] BalancedExecutable(uint crc, int length = 4096, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes.AsSpan(0, length - 4));
        "\u007fELF"u8.CopyTo(bytes);
        var xor = 0u;
        for (var i = 0; i < length - 4; i += 4)
        {
            xor ^= BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i));
        }

        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(length - 4), xor ^ crc);
        return bytes;
    }

    // An Xbox executable's headers with a certificate of the title, regions and version
    public static byte[] Xbe(uint titleId, uint regions, uint version, string title = "Crash Twinsanity")
    {
        const uint baseAddress = 0x10000;
        const int certificate = 0x200;
        var bytes = new byte[0x1000];
        "XBEH"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x104), baseAddress);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x108), (uint)bytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x118), baseAddress + certificate);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(certificate), 0x1D0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(certificate + 8), titleId);
        Encoding.Unicode.GetBytes(title).CopyTo(bytes, certificate + 0xC);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(certificate + 0xA0), regions);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(certificate + 0xAC), version);
        return bytes;
    }

    private static byte[] Content(List<Folder> folders, string path) => folders.SelectMany(folder => folder.Files).Single(file => file.Path == path).Content;

    // ".", "..", then the folders and files by name: their identifiers, paths and whether they're folders
    private static IEnumerable<(byte[] Identifier, string? Path, bool IsFolder, int Length)> Records(Folder folder, bool versions)
    {
        var children = folder.Folders.Select(child => (Encoding.ASCII.GetBytes(child.Name), (string?)child.Path, true))
            .Concat(folder.Files.Select(file => (Encoding.ASCII.GetBytes(file.Name + (versions ? ";1" : string.Empty)), (string?)file.Path, false)))
            .OrderBy(child => Encoding.ASCII.GetString(child.Item1), StringComparer.Ordinal);
        foreach (var (identifier, path, isFolder) in new[] { (new byte[] { 0 }, (string?)null, true), (new byte[] { 1 }, null, true) }.Concat(children))
        {
            yield return (identifier, path, isFolder, 33 + identifier.Length + (identifier.Length % 2 == 0 ? 1 : 0));
        }
    }

    // Records one after another, the next sector when one wouldn't fit in what's left of its own
    private static (List<int> Offsets, int Size) Layout(IEnumerable<int> lengths)
    {
        var offsets = new List<int>();
        var at = 0;
        foreach (var length in lengths)
        {
            if (at % SectorSize + length > SectorSize)
            {
                at = (at / SectorSize + 1) * SectorSize;
            }

            offsets.Add(at);
            at += length;
        }

        return (offsets, (at + SectorSize - 1) / SectorSize * SectorSize);
    }

    private static void WriteDescriptor(byte[] image, int sector, byte type, string identifier)
    {
        image[sector * SectorSize] = type;
        Encoding.ASCII.GetBytes(identifier).CopyTo(image, sector * SectorSize + 1);
        image[sector * SectorSize + 6] = 1;
    }

    private static void WriteRecord(byte[] image, int at, byte[] identifier, int extent, int length, byte flags)
    {
        var recordLength = 33 + identifier.Length + (identifier.Length % 2 == 0 ? 1 : 0);
        image[at] = (byte)recordLength;
        WriteBoth32(image, at + 2, (uint)extent);
        WriteBoth32(image, at + 10, (uint)length);
        image[at + 18] = 104;
        image[at + 19] = 10;
        image[at + 20] = 19;
        image[at + 25] = flags;
        WriteBoth16(image, at + 28, 1);
        image[at + 32] = (byte)identifier.Length;
        identifier.CopyTo(image, at + 33);
    }

    private static void WriteBoth32(byte[] image, int at, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(at), value);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(at + 4), value);
    }

    private static void WriteBoth16(byte[] image, int at, ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(at), value);
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(at + 2), value);
    }

    private sealed class Folder(string name, Folder? parent)
    {
        public string Name { get; } = name;
        public Folder? Parent { get; } = parent;
        public string Path { get; } = parent == null || parent.Path.Length == 0 ? name : $"{parent.Path}/{name}";
        public List<Folder> Folders { get; } = [];
        public List<(string Name, string Path, byte[] Content)> Files { get; } = [];
        public int Sector { get; set; }
        public int Size { get; set; }

        public Folder Add(Folder folder)
        {
            Folders.Add(folder);
            return folder;
        }
    }
}
