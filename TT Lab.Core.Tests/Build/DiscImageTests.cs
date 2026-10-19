using TT_Lab.Libraries;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Archives;

namespace TT_Lab.Tests.Build;

// Build ISO packed the build's files into the disc folder's archive, over the game's, and made the image of the disc folder; the Xbox game
// was a copy of the disc. Images are made of a staging folder now: the disc's files linked, the archive the build's files make, the built
// files and the replacements in their place, and the disc folder stays the game's
public sealed class DiscImageTests : IDisposable
{
    private static readonly DateTime Written = new(2004, 9, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Directory.CreateTempSubdirectory("TTLabImage_").FullName;
    private readonly TT_Lab.Project.Project _project;
    private readonly List<(string Folder, string Image, Dictionary<string, byte[]> Files)> _packed = [];

    public DiscImageTests()
    {
        _project = new TT_Lab.Project.Project("Image", _root, null, null);
        // The tests' output has no native packer: an image here is the list of what its folder had
        _project.MakePs2Image = (folder, image) =>
        {
            var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .ToDictionary(file => Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllBytes);
            _packed.Add((folder, image, files));
            File.WriteAllText(image, string.Join('\n', files.Keys.Order(StringComparer.Ordinal)));
        };
    }

    public void Dispose() => Directory.Delete(_root, true);

    private string Disc => Path.Combine(_root, "disc");

    private string Built => Path.Combine(_root, "build", "files");

    private string Staging => Path.Combine(_root, "build", "staging");

    private string Image => Path.Combine(_root, "build", "image", "Image.iso");

    private string AddToDisc(string path, params byte[] content) => Write(Path.Combine(Disc, path), content);

    private string AddBuilt(string path, params byte[] content) => Write(Path.Combine(Built, path), content);

    private static string Write(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, Written);
        return path;
    }

    // The game's archive: a record of every file's path, offset and length in the header, the files one after the other in the data
    private void AddArchiveToDisc(string folder, string header, string data, params (string Path, byte[] Bytes)[] files)
    {
        Directory.CreateDirectory(Path.Combine(Disc, folder));
        using (var headerWriter = new BinaryWriter(File.Create(Path.Combine(Disc, folder, header))))
        using (var dataFile = File.Create(Path.Combine(Disc, folder, data)))
        {
            headerWriter.Write(0x501);
            foreach (var (path, bytes) in files)
            {
                new BHRecord { Path = path, Offset = (int)dataFile.Position, Length = bytes.Length }.Write(headerWriter);
                dataFile.Write(bytes);
            }
        }

        File.SetLastWriteTimeUtc(Path.Combine(Disc, folder, header), Written);
        File.SetLastWriteTimeUtc(Path.Combine(Disc, folder, data), Written);
    }

    // What BuildRecords and Write made of the build's folder, the archive CreatePs2ArchivesAndIso wrote into the disc folder
    private (byte[] Header, byte[] Data) ArchiveOfTheOldWriter(string folder)
    {
        var header = Path.Combine(_root, "old", "Crash.BH");
        var data = Path.Combine(_root, "old", "Crash.BD");
        Directory.CreateDirectory(Path.GetDirectoryName(header)!);
        var archive = new PS2BD("", header);
        using (var dataFile = new FileStream(data, FileMode.Create, FileAccess.Write))
        using (var writer = new BinaryWriter(dataFile))
        {
            archive.BuildRecords(folder);
            archive.Write(writer);
        }

        return (File.ReadAllBytes(header), File.ReadAllBytes(data));
    }

    private Dictionary<string, (byte[] Bytes, DateTime Written)> DiscFiles()
    {
        return Directory.EnumerateFiles(Disc, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(Disc, file), file => (File.ReadAllBytes(file), File.GetLastWriteTimeUtc(file)));
    }

    private static void AssertSame(Dictionary<string, (byte[] Bytes, DateTime Written)> expected, Dictionary<string, (byte[] Bytes, DateTime Written)> actual)
    {
        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        foreach (var (path, (bytes, written)) in expected)
        {
            Assert.Equal(bytes, actual[path].Bytes);
            Assert.Equal(written, actual[path].Written);
        }
    }

    private static List<string> FilesIn(string folder)
    {
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToList();
    }

    // The disc's names in the disc's case: a PAL extract's, and an NTSC one's
    [Theory]
    [InlineData("Crash6", "Crash.BH", "Crash.BD")]
    [InlineData("CRASH6", "CRASH.BH", "CRASH.BD")]
    public void ThePs2ImageIsTheDiscWithTheBuildsArchiveAndTheReplacements(string folder, string header, string data)
    {
        AddToDisc("SYSTEM.CNF", 1);
        AddToDisc("SLES_525.68", 2, 2);
        AddToDisc(Path.Combine("MODULES", "IOMAN.IRX"), 3);
        AddToDisc(Path.Combine(folder, "Music.mb"), 4);
        AddArchiveToDisc(folder, header, data, ("Startup\\Default.rm2", [5]), ("Levels\\Earth\\Hub\\Beach.rm2", [6]));
        var random = new Random(3);
        var chunk = new byte[70_000];
        random.NextBytes(chunk);
        AddBuilt(Path.Combine("Startup", "Default.rm2"), chunk);
        AddBuilt(Path.Combine("Levels", "earth", "hub", "beach.rm2"), 7, 7);
        AddBuilt(Path.Combine("Levels", "earth", "hub", "beach.sm2"), 8);
        AddBuilt(Path.Combine("Language", "Code", "English.txt"));
        var elf = Write(Path.Combine(_root, "engine", "SLES_525.68"), [9, 9, 9]);
        var disc = DiscFiles();
        var (oldHeader, oldData) = ArchiveOfTheOldWriter(Built);

        _project.WritePs2Image(Disc, Built, Staging, Image, new Dictionary<string, string> { ["sles_525.68"] = elf });

        AssertSame(disc, DiscFiles());
        Assert.Equal(new[] { "MODULES/IOMAN.IRX", $"{folder}/{data}", $"{folder}/{header}", $"{folder}/Music.mb", "SLES_525.68", "SYSTEM.CNF" }
            .Order(StringComparer.Ordinal), FilesIn(Staging));
        Assert.Equal(oldHeader, File.ReadAllBytes(Path.Combine(Staging, folder, header)));
        Assert.Equal(oldData, File.ReadAllBytes(Path.Combine(Staging, folder, data)));
        Assert.Equal([9, 9, 9], File.ReadAllBytes(Path.Combine(Staging, "SLES_525.68")));
        foreach (var linked in new[] { "SYSTEM.CNF", Path.Combine("MODULES", "IOMAN.IRX"), Path.Combine(folder, "Music.mb") })
        {
            Assert.True(HardLinks.AreSameFile(Path.Combine(Disc, linked), Path.Combine(Staging, linked)), linked);
        }

        // The image is made of the staging folder once it's put together, next to where it goes
        var (packedFolder, packedImage, packedFiles) = Assert.Single(_packed);
        Assert.Equal(Staging, packedFolder);
        Assert.Equal(Image + ".part", packedImage);
        Assert.Equal(oldData, packedFiles[$"{folder}/{data}"]);
        Assert.Equal(string.Join('\n', FilesIn(Staging)), File.ReadAllText(Image));
        Assert.False(File.Exists(Image + ".part"));

        // Made again, the disc's files are left as they're staged and the archive written again the same
        _project.WritePs2Image(Disc, Built, Staging, Image, new Dictionary<string, string> { ["SLES_525.68"] = elf });
        Assert.Equal(2, _packed.Count);
        Assert.Equal(oldData, File.ReadAllBytes(Path.Combine(Staging, folder, data)));
        Assert.True(HardLinks.AreSameFile(elf, Path.Combine(Staging, "SLES_525.68")));
        AssertSame(disc, DiscFiles());

        // Without the replacement the disc's executable is the image's again
        _project.WritePs2Image(Disc, Built, Staging, Image);
        Assert.True(HardLinks.AreSameFile(Path.Combine(Disc, "SLES_525.68"), Path.Combine(Staging, "SLES_525.68")));
    }

    [Fact]
    public void AnImageThatIsntMadeLeavesTheLastOne()
    {
        AddToDisc("SYSTEM.CNF", 1);
        AddArchiveToDisc("Crash6", "Crash.BH", "Crash.BD");
        AddBuilt(Path.Combine("Startup", "Default.rm2"), 2);
        _project.WritePs2Image(Disc, Built, Staging, Image);
        var made = File.ReadAllText(Image);

        Assert.Throws<OperationCanceledException>(() => _project.WritePs2Image(Disc, Built, Staging, Image, null, new CancellationToken(true)));
        _project.MakePs2Image = (_, image) =>
        {
            File.WriteAllText(image, "half");
            throw new IOException("The packer stopped");
        };
        Assert.Throws<IOException>(() => _project.WritePs2Image(Disc, Built, Staging, Image));
        Assert.Throws<DirectoryNotFoundException>(() => _project.WritePs2Image(Disc, Path.Combine(_root, "nothing built"), Staging, Image));
        Assert.Throws<FileNotFoundException>(() => _project.WritePs2Image(Disc, Built, Staging, Image,
            new Dictionary<string, string> { ["SLES_525.68"] = Path.Combine(_root, "engine", "missing") }));

        Assert.Equal(made, File.ReadAllText(Image));
        Assert.False(File.Exists(Image + ".part"));
    }

    [Fact]
    public void TheXboxGameIsTheDiscsFilesLinkedWithTheBuildsInTheirPlace()
    {
        AddToDisc("default.xbe", 1);
        AddToDisc(Path.Combine("Startup", "Default.rmx"), 2);
        AddToDisc(Path.Combine("Levels", "Earth", "Hub", "Beach.rmx"), 3);
        AddToDisc(Path.Combine("Levels", "Earth", "Hub", "Beach.smx"), 4);
        AddToDisc(Path.Combine("Media", "Intro.xmv"), 5);
        var disc = DiscFiles();
        AddBuilt(Path.Combine("Startup", "Default.rmx"), 6, 6);
        // The build writes the chunks' paths in lower case, a new chunk's folder among the disc's
        AddBuilt(Path.Combine("Levels", "earth", "hub", "beach.rmx"), 7, 7);
        AddBuilt(Path.Combine("Levels", "earth", "new", "new.rmx"), 8);
        var game = Path.Combine(_root, "build", "xbox", "game");
        var image = Path.Combine(_root, "build", "image", "Image (Xbox).iso");

        _project.WriteXboxImage(Disc, Built, game, image);

        AssertSame(disc, DiscFiles());
        var expected = new Dictionary<string, byte[]>
        {
            ["Levels/Earth/Hub/Beach.rmx"] = [7, 7],
            ["Levels/Earth/Hub/Beach.smx"] = [4],
            ["Levels/Earth/new/new.rmx"] = [8],
            ["Media/Intro.xmv"] = [5],
            ["Startup/Default.rmx"] = [6, 6],
            ["default.xbe"] = [1]
        };
        Assert.Equal(expected.Keys, FilesIn(game));
        foreach (var linked in new[] { "default.xbe", Path.Combine("Levels", "Earth", "Hub", "Beach.smx"), Path.Combine("Media", "Intro.xmv") })
        {
            Assert.True(HardLinks.AreSameFile(Path.Combine(Disc, linked), Path.Combine(game, linked)), linked);
        }

        Assert.True(HardLinks.AreSameFile(Path.Combine(Built, "Levels", "earth", "hub", "beach.rmx"), Path.Combine(game, "Levels", "Earth", "Hub", "Beach.rmx")));
        var bytes = File.ReadAllBytes(image);
        foreach (var (path, content) in expected)
        {
            var entry = XboxImageTests.Find(bytes, path);
            Assert.NotNull(entry);
            Assert.Equal(content, bytes.AsSpan((int)(entry.Value.Sector * XboxImageMaker.SectorSize), (int)entry.Value.Size).ToArray());
        }

        Assert.False(File.Exists(image + ".part"));

        // The chunks the build no longer has give the disc's files their place back
        File.Delete(Path.Combine(Built, "Levels", "earth", "hub", "beach.rmx"));
        Directory.Delete(Path.Combine(Built, "Levels", "earth", "new"), true);
        _project.WriteXboxImage(Disc, Built, game, image);

        Assert.Equal(["Levels/Earth/Hub/Beach.rmx", "Levels/Earth/Hub/Beach.smx", "Media/Intro.xmv", "Startup/Default.rmx", "default.xbe"], FilesIn(game));
        Assert.True(HardLinks.AreSameFile(Path.Combine(Disc, "Levels", "Earth", "Hub", "Beach.rmx"), Path.Combine(game, "Levels", "Earth", "Hub", "Beach.rmx")));
        Assert.Null(XboxImageTests.Find(File.ReadAllBytes(image), "Levels/Earth/new/new.rmx"));
        AssertSame(disc, DiscFiles());
    }
}
