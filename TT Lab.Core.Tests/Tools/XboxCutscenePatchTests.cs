using System.Buffers.Binary;
using TT_Lab.Discs;
using TT_Lab.Libraries;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Xbox;

namespace TT_Lab.Tests.Tools;

// The recorded cutscenes' fixes of the Xbox releases' default.xbe (XboxCutscenePatch): where they go in each release, the section digest
// made again, the executables they refuse, and the Xbox game (Create Xbox game, the ModManager's installs: WriteXboxImage) getting them only
// for builds with CutScene\*.cts files. Made-up executables of the releases' bytes where the fixes go
public sealed class XboxCutscenePatchTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("TTLabXboxCutscenePatch_").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    // Each release's QueueObjectMovie, its video controller (PAL 0x1f29c0-0x1f7000, 0x110 further in NTSC), Update's table of jumps by
    // state and the never called ParseTokens of SetWobble the code goes into (0x608 bytes, 0xe0 further in NTSC)
    public static TheoryData<string, uint, uint, uint, uint> Releases => new()
    {
        { DiscRelease.XboxPal, 0x1F4F00, 0x1F29C0, 0x1F68DC, 0x196E40 },
        { DiscRelease.XboxNtsc, 0x1F5010, 0x1F2AD0, 0x1F69EC, 0x196F20 }
    };

    private const uint ControllerLength = 0x4640;
    private const uint CaveLength = 0x608;

    [Theory]
    [MemberData(nameof(Releases))]
    public void TheFixesGoWhereTheReleasesCodeIsAndTheDigestFollows(string release, uint queueObjectMovie, uint controller, uint updateTable, uint cave)
    {
        var patch = XboxCutscenePatch.Of(release);
        var retail = TestXbe.CutsceneRetail(release);

        var patched = XboxCutscenePatch.Apply(retail);

        Assert.Same(patch, XboxCutscenePatch.ReleaseOf(retail));
        // QueueObjectMovie jumps into the cave, Update's Ready state goes there too
        Assert.Equal(0xE9, patched[Offset(patch, queueObjectMovie)]);
        Assert.Equal(cave, queueObjectMovie + 5 + BinaryPrimitives.ReadUInt32LittleEndian(patched.AsSpan(Offset(patch, queueObjectMovie) + 1)));
        var ready = BinaryPrimitives.ReadUInt32LittleEndian(patched.AsSpan(Offset(patch, updateTable + 8)));
        Assert.InRange(ready, cave, cave + CaveLength - 1);
        Assert.All(patch.Bytes, bytes => Assert.True(
            bytes.Address >= cave && bytes.Address + bytes.Patched.Length <= cave + CaveLength ||
            bytes.Address >= controller && bytes.Address + bytes.Patched.Length <= controller + ControllerLength, $"{bytes.Address:X}"));

        // Nothing else changes but the section's digest, which is the patched section's
        var expected = retail.ToArray();
        foreach (var bytes in patch.Bytes)
        {
            Assert.Equal(bytes.Retail.Length, bytes.Patched.Length);
            bytes.Patched.CopyTo(expected, Offset(patch, bytes.Address));
        }

        var digest = XboxCutscenePatch.DigestOf(patched.AsSpan((int)patch.Offset, (int)patch.Size));
        Assert.Equal(digest, TestXbe.DigestOf(patched));
        Assert.NotEqual(TestXbe.DigestOf(retail), digest);
        digest.CopyTo(expected, TestXbe.DigestOffset);
        Assert.Equal(expected, patched);
    }

    // An XBE of no release TT Lab knows, of another game, of other code where the fixes go or of its code somewhere else is refused
    [Fact]
    public void OtherExecutablesAreRefused()
    {
        var pal = XboxCutscenePatch.Of(DiscRelease.XboxPal);
        Assert.Contains("isn't a retail one of Xbox PAL and Xbox NTSC", Assert.Throws<InvalidDataException>(() =>
            XboxCutscenePatch.Apply(TestXbe.Make(1, 2, pal.Address, pal.Offset, pal.Size))).Message);
        Assert.Throws<InvalidDataException>(() => XboxCutscenePatch.Apply(TestXbe.Make(pal.Regions, pal.Version, pal.Address, pal.Offset, pal.Size,
            pal.Bytes.Select(bytes => (bytes.Address, bytes.Retail)), titleId: 0x4D530001)));
        Assert.Throws<InvalidDataException>(() => XboxCutscenePatch.Apply(TinyIso.Xbe(0x56550036, 4, 0x13080402)));
        Assert.Throws<InvalidDataException>(() => XboxCutscenePatch.Apply([1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => XboxCutscenePatch.Of(DiscRelease.Ps2Pal101));

        var other = TestXbe.CutsceneRetail(DiscRelease.XboxPal);
        other[Offset(pal, pal.Bytes[3].Address) + 1] ^= 0xFF;
        Assert.Contains($"other code at {pal.Bytes[3].Address:X}", Assert.Throws<InvalidDataException>(() => XboxCutscenePatch.Apply(other)).Message);

        var moved = TestXbe.Make(pal.Regions, pal.Version, pal.Address, pal.Offset + 0x1000, pal.Size, pal.Bytes.Select(bytes => (bytes.Address, bytes.Retail)));
        Assert.Contains("isn't where the release has it", Assert.Throws<InvalidDataException>(() => XboxCutscenePatch.Apply(moved)).Message);

        // NTSC's code in PAL's certificate
        var ntsc = XboxCutscenePatch.Of(DiscRelease.XboxNtsc);
        var mixed = TestXbe.Make(pal.Regions, pal.Version, ntsc.Address, ntsc.Offset, ntsc.Size, ntsc.Bytes.Select(bytes => (bytes.Address, bytes.Retail)));
        Assert.Throws<InvalidDataException>(() => XboxCutscenePatch.Apply(mixed));
    }

    // Create Xbox game and the ModManager's installs (WriteXboxImage) put the disc's default.xbe with the fixes into the game when the built
    // files have cutscenes, the disc folder keeping the retail one; a build without them goes back to the disc's
    [Theory]
    [InlineData(DiscRelease.XboxPal)]
    [InlineData(DiscRelease.XboxNtsc)]
    public void TheXboxGameGetsTheFixesOnlyWithCutscenes(string release)
    {
        var retail = TestXbe.CutsceneRetail(release);
        var disc = MakeDisc(retail);
        var project = new TT_Lab.Project.Project("Image", _root, null, null);
        var built = Path.Combine(_root, "build", "xbox", "files");
        var game = Path.Combine(_root, "build", "xbox", "game");
        var image = Path.Combine(_root, "build", "image", "Image (Xbox).iso");
        Write(Path.Combine(built, "Startup", "Default.rmx"), [4]);
        var staged = Path.Combine(game, "default.xbe");

        project.WriteXboxImage(disc, built, game, image);

        Assert.True(HardLinks.AreSameFile(Path.Combine(disc, "default.xbe"), staged));
        Assert.Equal(retail, ReadFromImage(image));

        Write(Path.Combine(built, "CutScene", "_000_000.cts"), [5]);
        project.WriteXboxImage(disc, built, game, image);

        var patched = XboxCutscenePatch.Apply(retail);
        Assert.Equal(patched, File.ReadAllBytes(staged));
        Assert.Equal(patched, ReadFromImage(image));
        Assert.Equal(retail, File.ReadAllBytes(Path.Combine(disc, "default.xbe")));
        Assert.Equal(patched, File.ReadAllBytes(Path.Combine(_root, "build", "xbox", "executable", "default.xbe")));

        File.Delete(Path.Combine(built, "CutScene", "_000_000.cts"));
        project.WriteXboxImage(disc, built, game, image);

        Assert.True(HardLinks.AreSameFile(Path.Combine(disc, "default.xbe"), staged));
        Assert.Equal(retail, ReadFromImage(image));
    }

    // An executable of no release is refused when a build has cutscenes, and left alone when it doesn't
    [Fact]
    public void TheXboxGameRefusesTheFixesForAnExecutableOfNoRelease()
    {
        var disc = MakeDisc(TinyIso.Xbe(0x56550036, 1, 1));
        var project = new TT_Lab.Project.Project("Image", _root, null, null);
        var built = Path.Combine(_root, "build", "xbox", "files");
        var game = Path.Combine(_root, "build", "xbox", "game");
        var image = Path.Combine(_root, "build", "image", "Image (Xbox).iso");
        Write(Path.Combine(built, "Startup", "Default.rmx"), [4]);
        project.WriteXboxImage(disc, built, game, image);

        Write(Path.Combine(built, "CutScene", "_000_000.cts"), [5]);

        var refusal = Assert.Throws<InvalidDataException>(() => project.WriteXboxImage(disc, built, game, image));
        Assert.Contains("recorded cutscenes", refusal.Message);
        Assert.Contains("regions 1", refusal.Message);
    }

    private string MakeDisc(byte[] executable)
    {
        var disc = Path.Combine(_root, "disc");
        Write(Path.Combine(disc, "default.xbe"), executable);
        Write(Path.Combine(disc, "Startup", "Default.rmx"), [1]);
        return disc;
    }

    private static byte[] ReadFromImage(string image)
    {
        using var disc = DiscSource.Open(image);
        var entry = disc.Find("default.xbe") ?? throw new FileNotFoundException("The image has no default.xbe");
        using var stream = disc.Open(entry);
        var bytes = new byte[entry.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static int Offset(XboxCutscenePatch.ReleasePatch patch, uint address) => (int)(address - patch.Address + patch.Offset);

    private static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }
}
