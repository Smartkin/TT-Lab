using System.IO.Compression;
using System.Security.Cryptography;
using TT_Lab.Mods;
using TT_Lab.Tests.Support;
using TT_Lab.Util;

namespace TT_Lab.Tests.Mods;

public sealed class ModPackageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public ModPackageTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    // The manifest goes first, pictures stored as they are, and the same mod is the same bytes
    [Fact]
    public void APackageWrittenOpensWithItsManifestAndFiles()
    {
        var manifest = TestMods.Manifest();
        using var stream = TestMods.Package(manifest);
        var bytes = stream.ToArray();

        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            Assert.Equal(ModPackageLayout.ManifestEntry, zip.Entries[0].FullName);
            var preview = zip.GetEntry(ModPackageLayout.PreviewEntry)!;
            Assert.Equal(preview.Length, preview.CompressedLength);
            Assert.All(zip.Entries, entry => Assert.Equal(new DateTime(2026, 10, 19, 12, 0, 0), entry.LastWriteTime.DateTime));
        }

        Assert.Equal(SHA256.HashData(bytes), SHA256.HashData(TestMods.Package(manifest).ToArray()));

        using var package = ModPackage.Open(new MemoryStream(bytes));
        Assert.Equal(manifest.ToText(), package.Manifest.ToText());
        Assert.Contains($"assets/{TestMods.Id}/levels/beach/Beach.json", package.Entries);
        Assert.Equal(TestMods.Files(manifest)[ModPackageLayout.PreviewEntry], package.ReadEntry(ModPackageLayout.PreviewEntry, 1024));
        Assert.Throws<InvalidDataException>(() => package.ReadEntry(ModPackageLayout.PreviewEntry, 4));
        Assert.Throws<FileNotFoundException>(() => package.ReadEntry("assets/nothing", 4));
    }

    [Fact]
    public void APackageExtractsIntoAFolderOfItsOwn()
    {
        var path = Path.Combine(_folder, "beach.ttmod");
        File.WriteAllBytes(path, TestMods.Package(TestMods.Manifest()).ToArray());
        var destination = Path.Combine(_folder, "mods", TestMods.Id);

        Assert.Equal(TestMods.Id, ModPackage.ReadManifest(path).Id);
        using (var package = ModPackage.Open(path))
        {
            package.ExtractTo(destination);
        }

        Assert.Equal(TestMods.Manifest().ToBytes(), File.ReadAllBytes(Path.Combine(destination, "manifest.json")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(destination, "assets", TestMods.Id, "levels", "beach", "Beach.json")));
        Assert.True(File.Exists(Path.Combine(destination, "engine", "SLES_525.68.ttpatch")));
        Assert.True(File.Exists(Path.Combine(destination, "plugins", "someone.water", "plugin.json")));
        Assert.False(Directory.Exists(destination + ".partial"));
        // The file isn't held: the mod can be replaced once it's closed
        File.Delete(path);
    }

    // The manifest is the core's own, a theory's data and parameters are public: the entries are made of it as an object
    public static TheoryData<string, Func<object, IEnumerable<(string, byte[])>>, string> Refused => new()
    {
        { "no manifest", manifest => TestMods.Entries((ModManifest)manifest).Skip(1), "has no manifest.json" },
        { "an entry the manifest has no place for", manifest => TestMods.Entries((ModManifest)manifest).Append(("readme.txt", [1])), "readme.txt isn't part of a mod package" },
        { "another package's folder", manifest => TestMods.Entries((ModManifest)manifest).Append(("assets/PS2/x.json", [1])), "isn't in a folder of one of the mod's packages" },
        { "a plugin it doesn't carry", manifest => TestMods.Entries((ModManifest)manifest).Append(("plugins/someone.fire/plugin.json", [1])), "isn't in the folder of a plugin" },
        { "going up", manifest => TestMods.Entries((ModManifest)manifest).Append(($"assets/{TestMods.Id}/../../evil.txt", [1])), "folder named . or .." },
        { "absolute", manifest => TestMods.Entries((ModManifest)manifest).Append(("/etc/evil", [1])), "is absolute" },
        { "backslashes", manifest => TestMods.Entries((ModManifest)manifest).Append(($"assets\\{TestMods.Id}\\x.json", [1])), "has a '\\'" },
        { "a drive", manifest => TestMods.Entries((ModManifest)manifest).Append(("C:/evil", [1])), "character Windows refuses" },
        { "a name Windows drops the end of", manifest => TestMods.Entries((ModManifest)manifest).Append(($"assets/{TestMods.Id}/x. ", [1])), "ending with a dot or a space" },
        { "too long", manifest => TestMods.Entries((ModManifest)manifest).Append(($"assets/{TestMods.Id}/{new string('x', 200)}", [1])), "longer than 200" },
        { "two entries named alike", manifest => TestMods.Entries((ModManifest)manifest).Append(($"assets/{TestMods.Id}/Levels/beach/Beach.json", [1])), "differ only in their case" },
        { "an entry twice", manifest => TestMods.Entries((ModManifest)manifest).Append(($"assets/{TestMods.Id}/levels/beach/Beach.json", [1])), "is there twice" },
        { "a missing package file", manifest => TestMods.Entries((ModManifest)manifest).Where(entry => entry.Item1 != ModPackageLayout.PackageFileOf(TestMods.Id + ".Objects")), "has no assets/smartkin.beach-remix.Objects/smartkin.beach-remix.Objects.json" },
        { "a missing preview", manifest => TestMods.Entries((ModManifest)manifest).Where(entry => entry.Item1 != ModPackageLayout.PreviewEntry), "has no preview.png" },
        { "a plugin without its plugin.json", manifest => TestMods.Entries((ModManifest)manifest).Where(entry => entry.Item1 != "plugins/someone.water/plugin.json"), "has no plugins/someone.water/plugin.json" },
        { "a missing binary patch", manifest => TestMods.Entries((ModManifest)manifest).Where(entry => entry.Item1 != "engine/SLES_525.68.ttpatch"), "has no engine/SLES_525.68.ttpatch" },
        { "an invalid manifest", manifest => TestMods.Entries(TestMods.Changed(json => json["Id"] = "nobody")), "nobody isn't an ID" }
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void WhatIsntAModPackageIsRefusedWithWhy(string name, Func<object, IEnumerable<(string, byte[])>> entries, string expected)
    {
        using var zip = TestMods.RawZip(entries(TestMods.Manifest()));

        var exception = Assert.Throws<ModPackageException>(() => ModPackage.Open(zip));
        Assert.True(exception.Problems.Any(problem => problem.Contains(expected, StringComparison.Ordinal)), $"{name}: {exception.Message}");
    }

    [Fact]
    public void AFileThatIsntAZipOrHasNoValidManifestIsRefused()
    {
        Assert.Contains("isn't a zip TT Lab reads", Assert.Throws<ModPackageException>(() => ModPackage.Open(new MemoryStream("not a zip"u8.ToArray()))).Message);
        using var notJson = TestMods.RawZip([("manifest.json", "{ broken"u8.ToArray())]);
        Assert.Contains("isn't a JSON object", Assert.Throws<ModPackageException>(() => ModPackage.Open(notJson)).Message);
        using var newer = TestMods.RawZip([("manifest.json", "{\"Format\": 7}"u8.ToArray())]);
        Assert.Contains("newer TT Lab", Assert.Throws<ModPackageException>(() => ModPackage.Open(newer)).Message);
        Assert.Throws<ArgumentException>(() => ModPackage.Open(new UnseekableStream()));
        // A zip whose directory doesn't read
        var broken = TestMods.Package(TestMods.Manifest()).ToArray();
        var directory = broken.AsSpan().LastIndexOf("PK\u0001\u0002"u8);
        broken[directory + 3] = 0x7F;
        Assert.Contains("isn't a zip TT Lab reads", Assert.Throws<ModPackageException>(() => ModPackage.Open(new MemoryStream(broken))).Message);
    }

    [Fact]
    public void ExtractingIsHeldToTheModLimits()
    {
        Assert.Equal(new ExtractionLimits(200_000, 8L * 1024 * 1024 * 1024, 200), ModPackage.Limits);

        // A file of zeros inflating past 200 times its compressed bytes
        var manifest = TestMods.Manifest();
        var files = TestMods.Files(manifest);
        files[$"assets/{TestMods.Id}/zeros.bin"] = new byte[4 << 20];
        using (var package = ModPackage.Open(TestMods.Package(manifest, files)))
        {
            var destination = Path.Combine(_folder, "bomb");
            var refused = Assert.Throws<ExtractionRefusedException>(() => package.ExtractTo(destination));
            Assert.Equal(ExtractionRefusal.RatioTooHigh, refused.Reason);
            Assert.False(Directory.Exists(destination));
            Assert.False(Directory.Exists(destination + ".partial"));
        }

        using (var package = ModPackage.Open(TestMods.Package(manifest)))
        {
            var destination = Path.Combine(_folder, "many");
            Assert.Equal(ExtractionRefusal.TooManyEntries,
                Assert.Throws<ExtractionRefusedException>(() => package.ExtractTo(destination, new ExtractionLimits(3, long.MaxValue, int.MaxValue), CancellationToken.None)).Reason);
            Assert.Equal(ExtractionRefusal.TooLarge,
                Assert.Throws<ExtractionRefusedException>(() => package.ExtractTo(destination, new ExtractionLimits(1000, 64, int.MaxValue), CancellationToken.None)).Reason);
            Assert.False(Directory.Exists(destination));
        }
    }

    [Fact]
    public void LinksInAModAreRefused()
    {
        var manifest = TestMods.Manifest();
        var entries = TestArchives.Zip(TestMods.Entries(manifest)
            .Select(entry => TestArchives.Bytes(entry.Entry, entry.Content))
            .Append(TestArchives.Link($"assets/{TestMods.Id}/link", "../../../etc/passwd"))
            .ToArray());
        using var package = ModPackage.Open(entries);

        var destination = Path.Combine(_folder, "links");
        Assert.Equal(ExtractionRefusal.LinksRefused, Assert.Throws<ExtractionRefusedException>(() => package.ExtractTo(destination)).Reason);
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public void TheWriterOnlyWritesWhatTheManifestHasAPlaceFor()
    {
        var manifest = TestMods.Manifest();
        using var stream = new MemoryStream();
        using var writer = new ModPackageWriter(stream, manifest, leaveOpen: true);

        Assert.Throws<ArgumentException>(() => writer.Add("readme.txt", [1]));
        Assert.Throws<ArgumentException>(() => writer.Add("manifest.json", [1]));
        Assert.Throws<ArgumentException>(() => writer.Add($"assets/{TestMods.Id}/", [1]));
        Assert.Throws<ArgumentException>(() => writer.Add($"assets/{TestMods.Id}/../x", [1]));
        writer.Add($"assets/{TestMods.Id}/a.json", [1]);
        Assert.Throws<ArgumentException>(() => writer.Add($"assets/{TestMods.Id}/A.json", [1]));
        var missing = Assert.Throws<ModPackageException>(writer.Finish);
        Assert.Contains($"The package has no {ModPackageLayout.PackageFileOf(TestMods.Id)}", missing.Problems);
        Assert.Contains("The package has no engine/source.patch", missing.Problems);

        Assert.Throws<ModPackageException>(() => new ModPackageWriter(new MemoryStream(), TestMods.Changed(json => json["Version"] = "one")));
    }

    // The package's file under a name of another case is in on Windows but not where opening it looks: Finish took it for the package's file
    // and finished a package Open refuses
    [Fact]
    public void TheWriterChecksTheFilesTheManifestNeedsByTheirExactNames()
    {
        var manifest = TestMods.Manifest();
        var files = TestMods.Files(manifest);
        var packageFile = ModPackageLayout.PackageFileOf(TestMods.Id);
        var renamed = $"assets/{TestMods.Id}/{TestMods.Id.ToUpperInvariant()}.json";
        files[renamed] = files[packageFile];
        files.Remove(packageFile);
        using var stream = new MemoryStream();
        using var writer = new ModPackageWriter(stream, manifest, leaveOpen: true);
        foreach (var (entry, content) in files)
        {
            writer.Add(entry, content);
        }

        Assert.Contains($"The package has no {packageFile}", Assert.Throws<ModPackageException>(writer.Finish).Problems);
        // What the writer refuses Open refuses too
        using var raw = TestMods.RawZip(TestMods.Entries(manifest, files));
        Assert.Contains($"The package has no {packageFile}", Assert.Throws<ModPackageException>(() => ModPackage.Open(raw)).Problems);
    }

    // Their bounds went past an int: the writer and Open threw a FormatException instead of taking the range
    [Theory]
    [InlineData("^2147483647.0.0")]
    [InlineData("~1.2147483647.0")]
    [InlineData("^0.0.2147483647")]
    public void ADependencyOnTheLargestVersionsIsOne(string range)
    {
        var manifest = TestMods.Changed(json => json["Dependencies"]![0]!["Range"] = range);

        Assert.Empty(manifest.Validate());
        using var package = ModPackage.Open(TestMods.Package(manifest));
        Assert.Equal(range, package.Manifest.Dependencies.Single().Range);
    }

    private sealed class UnseekableStream : MemoryStream
    {
        public override bool CanSeek => false;
    }
}
