using System.IO.Compression;
using System.Text;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc.Tests;

// A package as a file: any ZIP reader reads it, stored entries start where they can be mapped, the same entries are the same bytes
public sealed class PackageFileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public PackageFileTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private ContentStore NewStore(string name = "spool") => new(Path.Combine(_root, name));

    private static byte[] Random(int seed, int length)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static byte[] WriteZip(ContentStore store, IEnumerable<KeyValuePair<string, Content>> entries)
    {
        using var stream = new MemoryStream();
        ResourceZip.Write(stream, store, entries);
        return stream.ToArray();
    }

    [Fact]
    public void TheCrcIsTheZips()
    {
        Assert.Equal(0xCBF43926u, Crc32.Of("123456789"u8));
        Assert.Equal(0u, Crc32.Of([]));
    }

    // What isn't whole isn't a package
    [Fact]
    public void AFileThatCantBeFinishedIsTakenOut()
    {
        using var store = NewStore();
        var file = Path.Combine(_root, "Resources.zip");
        var missing = ContentStore.ContentOf([1, 2, 3]);
        Assert.Throws<InvalidOperationException>(() => ResourceZip.Write(file, store, [new("a.bin", store.Add([4, 5, 6], false)), new("b.bin", missing)]));
        Assert.False(File.Exists(file));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => ResourceZip.Write(file, store, [new("a.bin", store.Add([4, 5, 6], false))], cancel.Token));
        Assert.False(File.Exists(file));
    }

    // What's of the name can't be in the way: the package isn't written and it's left alone
    [Fact]
    public void AFolderWhereTheFileWouldBeStays()
    {
        using var store = NewStore();
        var file = Path.Combine(_root, "Resources.zip");
        Directory.CreateDirectory(Path.Combine(file, "mine"));
        Assert.ThrowsAny<Exception>(() => ResourceZip.Write(file, store, [new("a.bin", store.Add([4, 5, 6], false))]));
        Assert.True(Directory.Exists(Path.Combine(file, "mine")));
    }

    // The store's file taken out already is nothing that fails
    [Fact]
    public void AStoreWithoutItsFileIsLetGoOf()
    {
        var store = NewStore();
        if (!OperatingSystem.IsWindows())
        {
            File.Delete(Path.Combine(_root, "spool"));
            Directory.CreateDirectory(Path.Combine(_root, "spool"));
        }

        store.Add(Random(1, 100000), true);
        store.Dispose();
    }

    [Fact]
    public void AnyZipReaderReadsIt()
    {
        using var store = NewStore();
        var contents = new Dictionary<string, byte[]>
        {
            ["Texture/Sand.png"] = Random(1, 1000),
            ["Material/Sänd.json"] = Encoding.UTF8.GetBytes(new string('a', 5000)),
            ["Empty.bin"] = [],
            ["SoundEffect/Splash.wav"] = Random(2, 77)
        };
        var entries = contents.ToDictionary(entry => entry.Key, entry => store.Add(entry.Value, !entry.Key.EndsWith(".png") && !entry.Key.EndsWith(".wav")));
        using var zip = new ZipArchive(new MemoryStream(WriteZip(store, entries)));
        Assert.Equal(contents.Keys.Order(StringComparer.Ordinal), zip.Entries.Select(entry => entry.FullName));
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            using var read = new MemoryStream();
            stream.CopyTo(read);
            Assert.Equal(contents[entry.FullName], read.ToArray());
            Assert.Equal(new DateTime(1980, 1, 1), entry.LastWriteTime.DateTime);
        }

        Assert.True(zip.GetEntry("Material/Sänd.json")!.CompressedLength < 100);
        Assert.Equal(1000, zip.GetEntry("Texture/Sand.png")!.CompressedLength);
    }

    [Fact]
    public void StoredEntriesStartAtMultiplesOfSixtyFour()
    {
        using var store = NewStore();
        var entries = Enumerable.Range(0, 130).ToDictionary(index => $"Texture/{new string('n', index)}{index:000}.png", index => store.Add(Random(index + 10, 3 + index), false));
        var file = WriteZip(store, entries);
        var checkedEntries = 0;
        for (var offset = 0; BitConverter.ToUInt32(file, offset) == 0x04034B50;)
        {
            var size = BitConverter.ToInt32(file, offset + 18);
            var data = offset + 30 + BitConverter.ToUInt16(file, offset + 26) + BitConverter.ToUInt16(file, offset + 28);
            Assert.Equal(0, data % ResourceZip.Alignment);
            offset = data + size;
            checkedEntries++;
        }

        Assert.Equal(130, checkedEntries);
        using var zip = new ZipArchive(new MemoryStream(file));
        Assert.Equal(130, zip.Entries.Count);
    }

    [Fact]
    public void TheSameEntriesAreTheSameFileInWhateverOrderTheyCame()
    {
        var contents = Enumerable.Range(0, 20).Select(index => (Path: $"Kind{index % 3}/{index}.bin", Bytes: Random(index, 500 + index))).ToList();
        using var first = NewStore("first");
        using var second = NewStore("second");
        var a = WriteZip(first, contents.Select(entry => KeyValuePair.Create(entry.Path, first.Add(entry.Bytes, true))).ToList());
        contents.Reverse();
        var b = WriteZip(second, contents.Select(entry => KeyValuePair.Create(entry.Path, second.Add(entry.Bytes, true))).ToList());
        Assert.Equal(a, b);
    }

    [Fact]
    public void TheSameContentIsKeptOnceAndReadsBack()
    {
        using var store = NewStore();
        var text = Encoding.UTF8.GetBytes(new string('x', 10_000));
        var contents = Enumerable.Range(0, 32).AsParallel().Select(_ => store.Add(text, true)).ToList();
        Assert.Single(contents.Distinct());
        Assert.Equal(text, store.Read(contents[0]));
        Assert.True(store.Has(contents[0]));
        Assert.False(store.Has(ContentStore.ContentOf([1])));
        Assert.True(new FileInfo(Path.Combine(_root, "spool")).Length < 1000);
        // What doesn't get smaller is stored
        var random = Random(5, 4000);
        Assert.Equal(random, store.Read(store.Add(random, true)));
    }

    [Fact]
    public void TheSpoolGoesWithTheStore()
    {
        var store = NewStore();
        store.Add(Random(1, 10), true);
        store.Dispose();
        Assert.False(File.Exists(Path.Combine(_root, "spool")));
    }
}
