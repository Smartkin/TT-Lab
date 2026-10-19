using System.Buffers.Binary;
using System.Text;
using TT_Lab.Discs;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Discs;

public sealed class DiscReaderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public DiscReaderTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    private static readonly (string Path, byte[] Content)[] Ps2Files =
    [
        ("SYSTEM.CNF", "BOOT2 = cdrom0:\\SLES_525.68;1\r\n"u8.ToArray()),
        ("Crash6/Crash.BH", [1, 2, 3]),
        ("Crash6/Crash.BD", Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray()),
        ("FMV/Intro.pss", []),
        ("README", "no extension"u8.ToArray())
    ];

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AnIsoImageListsItsFilesWithoutTheirVersions(bool udf, bool versions)
    {
        using var disc = Iso(TinyIso.Make(Ps2Files, udf, versions).Bytes);

        Assert.Equal("ISO 9660 image", disc.Kind);
        Assert.Equal(["Crash6/Crash.BD", "Crash6/Crash.BH", "FMV/Intro.pss", "README", "SYSTEM.CNF"], disc.Files.Select(file => file.Path));
        foreach (var (path, content) in Ps2Files)
        {
            var file = disc.Find(path)!;
            Assert.Equal(content.Length, file.Length);
            Assert.Equal(content, Read(disc, file));
        }

        Assert.Same(disc.Find("Crash6/Crash.BD"), disc.Find("crash6\\CRASH.bd"));
        Assert.Same(disc.Find("README"), disc.Find("/readme"));
        Assert.Null(disc.Find("Crash6/Crash"));
    }

    [Fact]
    public void ADirectoryOfSeveralSectorsIsReadWhole()
    {
        var files = Enumerable.Range(0, 100).Select(i => ($"LEVELS/FILE_NUMBER_{i:000}.RM2", new[] { (byte)i })).ToArray();
        var image = TinyIso.Make(files);

        Assert.True(image.Records["LEVELS/FILE_NUMBER_099.RM2"] / TinyIso.SectorSize > image.Records["LEVELS/FILE_NUMBER_000.RM2"] / TinyIso.SectorSize + 1);
        using var disc = Iso(image.Bytes);
        Assert.Equal(files.Select(file => file.Item1), disc.Files.Select(file => file.Path));
        Assert.Equal([(byte)57], Read(disc, disc.Find("levels/file_number_057.rm2")!));
    }

    [Fact]
    public void AFileOfSeveralExtentsIsRefused()
    {
        var image = TinyIso.Make(Ps2Files, flags: path => path == "Crash6/Crash.BD" ? (byte)0x80 : (byte)0);

        Assert.Contains("several extents", Assert.Throws<InvalidDataException>(() => Iso(image.Bytes)).Message);
    }

    public static TheoryData<string, Action<TinyIso.Image>, string> BrokenIsos => new()
    {
        { "a root of 2 GB", image => Both32(image.Bytes, TinyIso.RootRecordOffset + 10, 0x7FFFF800), "past the image or more than a directory has" },
        { "a root past the image", image => Both32(image.Bytes, TinyIso.RootRecordOffset + 2, 0x00FFFFFF), "past the image" },
        { "a file past the image", image => Both32(image.Bytes, image.Records["Crash6/Crash.BD"] + 2, 4000), "cut short" },
        { "a folder looping back", image => Both32(image.Bytes, image.Records["Crash6"] + 2, (uint)image.DirectorySectors[""]), "leads back" },
        { "a name past its record", image => image.Bytes[image.Records["README"] + 32] = 200, "name doesn't fit" },
        { "a record too short", image => image.Bytes[image.Records["README"]] = 10, "too short" },
        { "an interleaved file", image => image.Bytes[image.Records["README"] + 26] = 1, "interleaved" },
        { "a slash in a name", image => image.Bytes[image.Records["README"] + 34] = (byte)'/', "a file's name can't" },
        {
            "a name going up", image =>
            {
                image.Bytes[image.Records["README"] + 32] = 2;
                Encoding.ASCII.GetBytes("..").CopyTo(image.Bytes, image.Records["README"] + 33);
            },
            "has no name"
        },
        { "two entries of a name", image => Encoding.ASCII.GetBytes("Crash.BH;1").CopyTo(image.Bytes, image.Records["Crash6/Crash.BD"] + 33), "two entries named Crash.BH" },
        { "blocks of 512 bytes", image => Both16(image.Bytes, TinyIso.PrimaryDescriptorOffset + 128, 512), "blocks of 512 bytes" }
    };

    [Theory]
    [MemberData(nameof(BrokenIsos))]
    public void ABrokenIsoImageIsRefusedWithoutReadingWhatItDoesntHave(string name, Action<TinyIso.Image> breakIt, string expected)
    {
        var image = TinyIso.Make(Ps2Files);
        breakIt(image);

        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var exception = Assert.Throws<InvalidDataException>(() => Iso(image.Bytes));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - allocated < 4 << 20, $"{name} allocated {GC.GetAllocatedBytesForCurrentThread() - allocated} bytes");
        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public void ARecordCrossingItsSectorIsRefused()
    {
        var files = Enumerable.Range(0, 60).Select(i => ($"LEVELS/FILE_NUMBER_{i:000}.RM2", new[] { (byte)i })).ToArray();
        var image = TinyIso.Make(files);
        var last = image.Records.Values.Where(offset => offset % TinyIso.SectorSize > TinyIso.SectorSize - 200).Max();
        image.Bytes[last] = 255;

        Assert.Contains("crossing its sector", Assert.Throws<InvalidDataException>(() => Iso(image.Bytes)).Message);
    }

    [Fact]
    public void FoldersGoingTooDeepAreRefused()
    {
        var deep = string.Join('/', Enumerable.Repeat("D", DiscSource.MostDepth + 2)) + "/FILE";

        Assert.Contains("deep", Assert.Throws<InvalidDataException>(() => Iso(TinyIso.Make([(deep, [1])]).Bytes)).Message);
        using var allowed = Iso(TinyIso.Make([(string.Join('/', Enumerable.Repeat("D", DiscSource.MostDepth)) + "/FILE", [1])]).Bytes);
        Assert.Single(allowed.Files);
    }

    private static readonly (string Path, byte[] Content)[] XboxFiles =
    [
        ("default.xbe", TinyIso.Xbe(0x56550036, 4, 0x13080402)),
        ("Startup/Default.rmx", [1, 2, 3, 4]),
        ("Levels/Earth/Hub/Beach.rmx", Enumerable.Range(0, 3000).Select(i => (byte)(i * 7)).ToArray()),
        ("Levels/Earth/Hub/Beach.smx", [9]),
        ("Language/English.txt", []),
        .. Enumerable.Range(0, 120).Select(i => ($"Extras/Picture{i:000}.psm", new[] { (byte)i }))
    ];

    [Fact]
    public void AnXboxImageMadeByTtLabReadsBack()
    {
        using var disc = DiscSource.OpenImage(new MemoryStream(TinyIso.Xdvdfs(XboxFiles)), "game.iso", XdvdfsImage.PartitionOffsets);

        var image = Assert.IsType<XdvdfsImage>(disc);
        Assert.Equal(0, image.Partition);
        Assert.Equal(XboxFiles.Select(file => file.Path).Order(StringComparer.Ordinal), disc.Files.Select(file => file.Path));
        foreach (var (path, content) in XboxFiles)
        {
            Assert.Equal(content, Read(disc, disc.Find(path)!));
        }

        Assert.Same(disc.Find("Levels/Earth/Hub/Beach.rmx"), disc.Find("LEVELS\\earth\\hub\\BEACH.RMX"));
    }

    // A redump of an Xbox disc has a small ISO 9660 video partition at its start and the game's partition after it
    [Fact]
    public void ARedumpsGamePartitionIsReadRatherThanItsVideoOne()
    {
        const long partition = 0x100000;
        var video = TinyIso.Make([("VIDEO_TS/VIDEO_TS.IFO", [1])]).Bytes;
        var game = TinyIso.Xdvdfs(XboxFiles);
        var redump = new byte[partition + game.Length];
        video.CopyTo(redump, 0);
        game.CopyTo(redump, partition);
        var path = Path.Combine(_folder, "redump.iso");
        File.WriteAllBytes(path, redump);

        using var disc = DiscSource.Open(path, [0, partition]);
        Assert.Equal(partition, Assert.IsType<XdvdfsImage>(disc).Partition);
        Assert.NotNull(disc.Find("default.xbe"));
        Assert.Null(disc.Find("VIDEO_TS/VIDEO_TS.IFO"));
        // Without the game's partition where it looks, the video's
        using var video2 = DiscSource.Open(path, [0]);
        Assert.IsType<Iso9660Image>(video2);
    }

    public static TheoryData<string, Action<byte[], Xdvdfs>, string> BrokenXboxImages => new()
    {
        { "a root of 2 GB", (image, xdvdfs) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(xdvdfs.Descriptor + 24), 0x7FFFF800), "past the image or more than a directory has" },
        { "an entry looping", (image, xdvdfs) => BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(xdvdfs.Child), (ushort)((xdvdfs.Child - xdvdfs.Root) / 4)), "loop" },
        { "a name of nothing", (image, xdvdfs) => image[xdvdfs.Child + 13] = 0, "name doesn't fit" },
        { "a name of characters past ASCII", (image, xdvdfs) => image[xdvdfs.Child + 14] = 0xE9, "past ASCII" },
        { "a file past the image", (image, xdvdfs) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(xdvdfs.File + 4), 0x00FFFFFF), "cut short" },
        { "a folder looping back", (image, xdvdfs) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(xdvdfs.Folder + 4), (uint)(xdvdfs.Root / 2048)), "leads back" },
        { "a child past the table", (image, xdvdfs) => BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(xdvdfs.Child), 0xFFF0), "past its end" },
        // Tables too short for the empty one's marks read past their end
        { "a root of a byte", (image, xdvdfs) => BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(xdvdfs.Descriptor + 24), 1), "past its end" },
        {
            "a root of 2 bytes of the empty one's mark", (image, xdvdfs) =>
            {
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(xdvdfs.Root), 0xFFFF);
                BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(xdvdfs.Descriptor + 24), 2);
            },
            "past its end"
        },
        {
            "a folder of 3 bytes of the empty one's mark", (image, xdvdfs) =>
            {
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan((int)BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(xdvdfs.Folder + 4)) * 2048), 0xFFFF);
                BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(xdvdfs.Folder + 8), 3);
            },
            "past its end"
        }
    };

    [Theory]
    [MemberData(nameof(BrokenXboxImages))]
    public void ABrokenXboxImageIsRefusedWithoutReadingWhatItDoesntHave(string name, Action<byte[], Xdvdfs> breakIt, string expected)
    {
        var image = TinyIso.Xdvdfs(XboxFiles);
        breakIt(image, Xdvdfs.Of(image));

        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var exception = Assert.Throws<InvalidDataException>(() => DiscSource.OpenImage(new MemoryStream(image), "game.iso", [0]));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - allocated < 4 << 20, $"{name} allocated {GC.GetAllocatedBytesForCurrentThread() - allocated} bytes");
        Assert.Contains(expected, exception.Message);
    }

    [Theory]
    [InlineData(new byte[] { 0x4D, 0x43, 0x6F, 0x6D, 0x70, 0x72, 0x48, 0x44, 0, 0, 0, 0 }, "CHD")]
    [InlineData(new byte[] { 0x43, 0x49, 0x53, 0x4F, 0, 0, 0, 0 }, "CSO or ZSO")]
    [InlineData(new byte[] { 0x5A, 0x49, 0x53, 0x4F, 0, 0, 0, 0 }, "CSO or ZSO")]
    [InlineData(new byte[] { 0x1F, 0x8B, 8, 0 }, "gzip")]
    [InlineData(new byte[] { 0x50, 0x4B, 3, 4 }, "archive")]
    [InlineData(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }, "archive")]
    [InlineData(new byte[] { 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 2, 0 }, "2352-byte sectors")]
    [InlineData(new byte[] { 1, 2, 3, 4 }, "isn't a disc image TT Lab reads")]
    public void ImagesTtLabDoesntReadAreRefusedByName(byte[] start, string expected)
    {
        var path = Path.Combine(_folder, "image.bin");
        var bytes = new byte[0x20000];
        start.CopyTo(bytes, 0);
        File.WriteAllBytes(path, bytes);

        Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => DiscSource.Open(path)).Message);
        // Not held open
        File.Delete(path);
    }

    [Fact]
    public void AFolderIsADisc()
    {
        var folder = Path.Combine(_folder, "disc");
        foreach (var (path, content) in Ps2Files)
        {
            var file = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, content);
        }

        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Path.Combine(folder, "FMV", "Linked.bd"), Path.Combine(folder, "Crash6", "Crash.BD"));
            Directory.CreateSymbolicLink(Path.Combine(folder, "FMV", "Up"), folder);
        }

        using var disc = DiscSource.Open(folder);
        Assert.Equal("folder", disc.Kind);
        var expected = Ps2Files.Select(file => file.Path).ToList();
        if (!OperatingSystem.IsWindows())
        {
            expected.Add("FMV/Linked.bd");
            Assert.Equal(5000, disc.Find("fmv/linked.BD")!.Length);
        }

        Assert.Equal(expected.Order(StringComparer.Ordinal), disc.Files.Select(file => file.Path));
        Assert.Equal(Ps2Files[2].Content, Read(disc, disc.Find("CRASH6/CRASH.BD")!));
    }

    [Fact]
    public void AnImageExtractsIntoAFolderOfItsOwn()
    {
        using var disc = Iso(TinyIso.Make(Ps2Files).Bytes);
        var destination = Path.Combine(_folder, "extracted");
        var reported = new List<double>();

        disc.ExtractTo(destination, new SynchronousProgress(reported.Add));

        Assert.Equal(Ps2Files[2].Content, File.ReadAllBytes(Path.Combine(destination, "Crash6", "Crash.BD")));
        Assert.True(File.Exists(Path.Combine(destination, "FMV", "Intro.pss")));
        Assert.Equal(1.0, reported[^1]);
        Assert.Throws<IOException>(() => disc.ExtractTo(destination));

        var cancelled = Path.Combine(_folder, "cancelled");
        Assert.Throws<OperationCanceledException>(() => disc.ExtractTo(cancelled, null, new CancellationToken(true)));
        Assert.False(Directory.Exists(cancelled));
        Assert.False(Directory.Exists(cancelled + ".partial"));
    }

    private static DiscSource Iso(byte[] image) => DiscSource.OpenImage(new MemoryStream(image), "game.iso", XdvdfsImage.PartitionOffsets);

    private static byte[] Read(IDiscSource disc, DiscEntry file)
    {
        using var stream = disc.Open(file);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static void Both32(byte[] image, int at, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(at), value);
        BinaryPrimitives.WriteUInt32BigEndian(image.AsSpan(at + 4), value);
    }

    private static void Both16(byte[] image, int at, ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(at), value);
        BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(at + 2), value);
    }

    // Where XboxImageMaker put the volume descriptor, the root's table, an entry under the root's first one, a file's entry and a folder's
    public sealed record Xdvdfs(int Descriptor, int Root, int Child, int File, int Folder)
    {
        public static Xdvdfs Of(byte[] image)
        {
            const int descriptor = 32 * 2048;
            var root = (int)BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(descriptor + 20)) * 2048;
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(descriptor + 24));
            var entries = new List<int>();
            var pending = new Stack<int>([0]);
            while (pending.TryPop(out var at))
            {
                entries.Add(root + at);
                foreach (var child in new[] { BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(root + at)), BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(root + at + 2)) })
                {
                    if (child != 0 && child * 4 < size)
                    {
                        pending.Push(child * 4);
                    }
                }
            }

            var child1 = root + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(root)) * 4;
            return new Xdvdfs(descriptor, root, child1, entries.First(entry => image[entry + 12] != 0x10), entries.First(entry => image[entry + 12] == 0x10));
        }
    }

    private sealed class SynchronousProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
