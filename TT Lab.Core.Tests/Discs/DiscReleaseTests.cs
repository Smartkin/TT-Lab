using System.Security.Cryptography;
using System.Text;
using TT_Lab.Discs;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Pcsx2;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Discs;

public sealed class DiscReleaseTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public DiscReleaseTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    private static readonly byte[] Header = [1, 2, 3, 4];
    private static readonly byte[] Archive = Enumerable.Range(0, 10000).Select(i => (byte)(i * 31)).ToArray();

    // The release's files, the archive in the case the release has on its disc
    private static (string Path, byte[] Content)[] Ps2Disc(GameRelease release, byte[]? executable = null, string? version = null)
    {
        var crash6 = release == GameRelease.Pal ? "Crash6/Crash" : "CRASH6/CRASH";
        return
        [
            (release == GameRelease.Pal ? "SYSTEM.CNF" : "system.cnf", TinyIso.SystemCnf(release.Executable, version ?? release.Version)),
            (release.Executable, executable ?? TinyIso.BalancedExecutable(release.Crc)),
            (crash6 + ".BH", Header),
            (crash6 + ".BD", Archive)
        ];
    }

    public static TheoryData<string, string, string> Ps2Releases => new()
    {
        { "PAL 1.01", DiscRelease.Ps2Pal101, "PS2 PAL 1.01" },
        { "NTSC 1.00", DiscRelease.Ps2Ntsc100, "PS2 NTSC 1.00" },
        { "NTSC 2.00", DiscRelease.Ps2Ntsc200, "PS2 NTSC 2.00" }
    };

    [Theory]
    [MemberData(nameof(Ps2Releases))]
    public void APs2DiscIsTheReleaseItsSystemCnfAndExecutableSay(string releaseName, string id, string name)
    {
        var release = GameRelease.All.Single(known => known.Name == releaseName);
        var files = Ps2Disc(release);
        using var disc = Image(TinyIso.Make(files).Bytes);

        var detected = DiscRelease.Detect(disc);

        Assert.Equal(new DetectedRelease(GamePlatform.PS2, id, name, release.Executable, Sha256(files[1].Content)), detected);
        Assert.Equal(name, DiscRelease.NameOf(id));
        Assert.Same(release, DiscRelease.Ps2ReleaseOf(id));
    }

    [Fact]
    public void APs2DiscOfAnotherExecutableOrVersionIsNoRelease()
    {
        var modified = TinyIso.BalancedExecutable(GameRelease.Pal.Crc ^ 1);
        using (var disc = Image(TinyIso.Make(Ps2Disc(GameRelease.Pal, modified)).Bytes))
        {
            Assert.Contains("isn't the PAL 1.01 release's executable", Assert.Throws<InvalidDataException>(() => DiscRelease.Detect(disc)).Message);
        }

        using (var disc = Image(TinyIso.Make(Ps2Disc(GameRelease.Ntsc200, version: "3.00")).Bytes))
        {
            var message = Assert.Throws<InvalidDataException>(() => DiscRelease.Detect(disc)).Message;
            Assert.Contains("SLUS_209.09 version 3.00", message);
            Assert.Contains(GameRelease.Supported, message);
        }

        using (var disc = Image(TinyIso.Make(Ps2Disc(GameRelease.Pal).Where(file => file.Path != "SLES_525.68")).Bytes))
        {
            Assert.Contains("has no SLES_525.68", Assert.Throws<InvalidDataException>(() => DiscRelease.Detect(disc)).Message);
        }
    }

    private static (string Path, byte[] Content)[] XboxDisc(uint titleId, uint regions, uint version) =>
    [
        ("default.xbe", TinyIso.Xbe(titleId, regions, version)),
        ("Startup/Default.rmx", Header),
        ("Levels/Earth/Hub/Beach.rmx", Archive),
        ("Extras/Gallery.psm", [5]),
        ("Language/English.txt", [6]),
        ("Crash6/Music.xwb", [7])
    ];

    [Theory]
    [InlineData(4u, 0x13080402u, DiscRelease.XboxPal, "Xbox PAL")]
    [InlineData(7u, 1u, DiscRelease.XboxNtsc, "Xbox NTSC")]
    public void AnXboxDiscIsTheReleaseItsCertificateSays(uint regions, uint version, string id, string name)
    {
        var files = XboxDisc(XbeCertificate.TwinsanityTitleId, regions, version);
        using var disc = Image(TinyIso.Xdvdfs(files));

        Assert.Equal(new DetectedRelease(GamePlatform.Xbox, id, name, "default.xbe", Sha256(files[0].Content)), DiscRelease.Detect(disc));
        var certificate = XbeCertificate.Read(files[0].Content);
        Assert.Equal("Crash Twinsanity", certificate.TitleName);
        Assert.Equal(regions, certificate.Regions);
    }

    [Fact]
    public void AnotherGameOrXboxReleaseIsRefused()
    {
        using (var disc = Image(TinyIso.Xdvdfs(XboxDisc(0x4D530004, 4, 0x13080402))))
        {
            Assert.Contains("not Crash Twinsanity", Assert.Throws<InvalidDataException>(() => DiscRelease.Detect(disc)).Message);
        }

        using (var disc = Image(TinyIso.Xdvdfs(XboxDisc(XbeCertificate.TwinsanityTitleId, 2, 0x1))))
        {
            Assert.Contains("TT Lab doesn't know (regions 2", Assert.Throws<InvalidDataException>(() => DiscRelease.Detect(disc)).Message);
        }

        using (var disc = Image(TinyIso.Make([("VIDEO_TS/VIDEO_TS.IFO", [1])]).Bytes))
        {
            Assert.Contains("isn't a disc of Crash Twinsanity", Assert.Throws<InvalidDataException>(() => DiscRelease.Detect(disc)).Message);
        }

        Assert.Throws<InvalidDataException>(() => XbeCertificate.Read("XBEH"u8));
        var outside = TinyIso.Xbe(XbeCertificate.TwinsanityTitleId, 4, 1);
        BitConverter.GetBytes(0x10000u + 0x2000).CopyTo(outside, 0x118);
        Assert.Contains("isn't within its headers", Assert.Throws<InvalidDataException>(() => XbeCertificate.Read(outside)).Message);
    }

    // The listing of the archive's files, their paths in upper case
    [Fact]
    public void APs2DiscsFingerprintIsTheListingOfItsArchive()
    {
        using var disc = Image(TinyIso.Make(Ps2Disc(GameRelease.Ntsc100)).Bytes);

        var expected = FileListing.Sha256([("CRASH6/CRASH.BD", Archive.Length, Sha256(Archive)), ("CRASH6/CRASH.BH", Header.Length, Sha256(Header))]);
        Assert.Equal(expected, DiscFingerprint.Compute(disc, GamePlatform.PS2));
        Assert.Equal(
            Encoding.UTF8.GetBytes($"CRASH6/CRASH.BD\t{Archive.Length}\t{Sha256(Archive)}\nCRASH6/CRASH.BH\t{Header.Length}\t{Sha256(Header)}\n"),
            Encoding.UTF8.GetBytes(FileListing.Text([("CRASH6/CRASH.BD", Archive.Length, Sha256(Archive)), ("CRASH6/CRASH.BH", Header.Length, Sha256(Header))])));
    }

    // The same files are the same fingerprint read from a folder or an image whatever their case, a byte changed isn't
    [Fact]
    public void TheFingerprintGoesByTheFilesAlone()
    {
        var files = Ps2Disc(GameRelease.Pal);
        using var image = Image(TinyIso.Make(files).Bytes);
        using var folder = Folder("pal", files.Select(file => (file.Path.ToLowerInvariant(), file.Content)));
        var fingerprint = DiscFingerprint.Compute(image, GamePlatform.PS2);

        Assert.Equal(fingerprint, DiscFingerprint.Compute(folder, GamePlatform.PS2));
        var changed = files.Select(file => file.Path.EndsWith(".BD") ? (file.Path, [.. file.Content[..^1], (byte)(file.Content[^1] ^ 1)]) : file).ToArray();
        using var changedImage = Image(TinyIso.Make(changed).Bytes);
        Assert.NotEqual(fingerprint, DiscFingerprint.Compute(changedImage, GamePlatform.PS2));
        // Files unpacking doesn't read don't count
        using var more = Image(TinyIso.Make(files.Append(("FMV/Intro.pss", [1]))).Bytes);
        Assert.Equal(fingerprint, DiscFingerprint.Compute(more, GamePlatform.PS2));
        using var noArchive = Image(TinyIso.Make(files.Where(file => !file.Path.EndsWith(".BD"))).Bytes);
        Assert.Contains("has no Crash6/Crash.BD", Assert.Throws<InvalidDataException>(() => DiscFingerprint.Compute(noArchive, GamePlatform.PS2)).Message);
    }

    [Fact]
    public void AnXboxDiscsFingerprintIsItsGameFolders()
    {
        var files = XboxDisc(XbeCertificate.TwinsanityTitleId, 4, 0x13080402);
        using var image = Image(TinyIso.Xdvdfs(files));
        using var folder = Folder("xbox", files.Select(file => (file.Path.ToUpperInvariant(), file.Content)));
        var fingerprint = DiscFingerprint.Compute(image, GamePlatform.Xbox);

        var gameFiles = files.Where(file => file.Path.Split('/')[0] is "Startup" or "Levels" or "Extras" or "Language");
        Assert.Equal(FileListing.Sha256(gameFiles.Select(file => (file.Path.ToUpperInvariant(), (long)file.Content.Length, Sha256(file.Content)))), fingerprint);
        Assert.Equal(fingerprint, DiscFingerprint.Compute(folder, GamePlatform.Xbox));
        using var stray = Image(TinyIso.Xdvdfs(files.Append(("Levels/Earth/Hub/stray", [1]))));
        Assert.NotEqual(fingerprint, DiscFingerprint.Compute(stray, GamePlatform.Xbox));
    }

    // What a project and a mod record of a disc, valid as a mod's release
    [Fact]
    public void ARecordIsTheReleaseAndTheFingerprint()
    {
        var files = Ps2Disc(GameRelease.Pal);
        using var disc = Image(TinyIso.Make(files).Bytes);

        var record = DiscRelease.Record(disc);

        Assert.Equal(new TT_Lab.Mods.ReleaseRecord("PS2", DiscRelease.Ps2Pal101, "PS2 PAL 1.01", "SLES_525.68", Sha256(files[1].Content),
            DiscFingerprint.Compute(disc, GamePlatform.PS2)), record);
        Assert.Empty(record.Problems("The release"));
        Assert.Equal(["ps2-pal-1.01", "ps2-ntsc-1.00", "ps2-ntsc-2.00", "xbox-pal", "xbox-ntsc"], DiscRelease.Known.Select(release => release.Id));
        Assert.Equal("Xbox NTSC", DiscRelease.NameOf("xbox-ntsc"));
        Assert.Equal("ps2-pal-9.99", DiscRelease.NameOf("ps2-pal-9.99"));
    }

    private static DiscSource Image(byte[] image) => DiscSource.OpenImage(new MemoryStream(image), "game.iso", XdvdfsImage.PartitionOffsets);

    private FolderDisc Folder(string name, IEnumerable<(string Path, byte[] Content)> files)
    {
        var folder = Path.Combine(_folder, name);
        foreach (var (path, content) in files)
        {
            var file = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, content);
        }

        return FolderDisc.Open(folder);
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
