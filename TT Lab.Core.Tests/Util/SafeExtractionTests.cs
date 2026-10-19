using System.Runtime.Versioning;
using System.Text;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using static TT_Lab.Tests.Support.TestArchives;

namespace TT_Lab.Tests.Util;

// Archives TT Lab can't trust only ever extract into their own folder, within their limits, and a refused or failed extraction leaves nothing
public sealed class SafeExtractionTests : IDisposable
{
    private static readonly ExtractionLimits ModLimits = new(200_000, 8L << 30, 200);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public SafeExtractionTests()
    {
        Directory.CreateDirectory(_root);
    }

    private string Destination => Path.Combine(_root, "out");

    private string Partial => Destination + ".partial";

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            // The mode tests leave folders without the user's write permission
            MakeWritable(new DirectoryInfo(_root));
        }

        Directory.Delete(_root, true);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void AnArchiveIsExtractedWithItsFoldersAndFiles(string format)
    {
        Extract(format, ExtractionLimits.None, LinkPolicy.Refuse, false,
            Folder("a/"), Text("a/one.txt", "one"), Text("two.txt", "two"), Text("a/b/three.txt", "three"), Text("./c/four.txt", "four"), Folder("empty/"));

        Assert.Equal("one", ReadOut("a/one.txt"));
        Assert.Equal("two", ReadOut("two.txt"));
        Assert.Equal("three", ReadOut("a/b/three.txt"));
        Assert.Equal("four", ReadOut("c/four.txt"));
        Assert.True(Directory.Exists(Path.Combine(Destination, "empty")));
        Assert.False(Directory.Exists(Partial));
    }

    // A backslash is a separator in every archive on every system: a zip made by a Windows tool extracts the same on Linux
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void BackslashesSeparateFolders(string format)
    {
        Extract(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Text("a\\b\\c.txt", "c"));

        Assert.Equal("c", ReadOut("a/b/c.txt"));
    }

    [Theory]
    [InlineData("zip", "../evil.txt")]
    [InlineData("zip", "..\\evil.txt")]
    [InlineData("zip", "a/../../evil.txt")]
    [InlineData("zip", "a\\..\\..\\evil.txt")]
    [InlineData("zip", "a/../b.txt")]
    [InlineData("tar.gz", "../evil.txt")]
    [InlineData("tar.gz", "..\\evil.txt")]
    [InlineData("tar.gz", "a/../../evil.txt")]
    [InlineData("tar.gz", "a\\..\\..\\evil.txt")]
    [InlineData("tar.gz", "a/../b.txt")]
    public void NamesGoingUpAreRefused(string format, string name)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false, Text("fine.txt", "fine"), Text(name, "evil"));

        Assert.Equal(ExtractionRefusal.LeavesFolder, refusal.Reason);
        Assert.Equal(name, refusal.Entry);
        Assert.False(File.Exists(Path.Combine(_root, "evil.txt")));
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("zip", "/abs.txt")]
    [InlineData("zip", "\\abs.txt")]
    [InlineData("zip", "C:/abs.txt")]
    [InlineData("zip", "C:\\abs.txt")]
    [InlineData("zip", "C:abs.txt")]
    [InlineData("zip", "\\\\server\\share\\abs.txt")]
    [InlineData("tar.gz", "/abs.txt")]
    [InlineData("tar.gz", "\\abs.txt")]
    [InlineData("tar.gz", "C:/abs.txt")]
    [InlineData("tar.gz", "C:abs.txt")]
    public void AbsoluteNamesAreRefused(string format, string name)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false, Text(name, "abs"));

        Assert.Equal(ExtractionRefusal.AbsolutePath, refusal.Reason);
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void LinksAreRefusedUnlessKept(string format)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Text("a.txt", "a"), Link("b.txt", "a.txt"));

        Assert.Equal(ExtractionRefusal.LinksRefused, refusal.Reason);
        Assert.Equal("b.txt", refusal.Entry);
        AssertNothingLeft();
    }

    [Fact]
    public void HardLinksAreRefusedUnlessKept()
    {
        var refusal = Refused("tar.gz", ExtractionLimits.None, LinkPolicy.Refuse, false, Text("a.txt", "a"), HardLink("b.txt", "a.txt"));

        Assert.Equal(ExtractionRefusal.LinksRefused, refusal.Reason);
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("zip", "../../outside")]
    [InlineData("zip", "/etc/passwd")]
    [InlineData("zip", "C:\\Windows")]
    [InlineData("zip", "b/../../../outside")]
    [InlineData("zip", "..\\..\\outside")]
    [InlineData("tar.gz", "../../outside")]
    [InlineData("tar.gz", "/etc/passwd")]
    [InlineData("tar.gz", "sub/../../../outside")]
    public void LinksOutOfTheFolderAreRefused(string format, string target)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false, Text("a/file.txt", "a"), Link("a/out", target));

        Assert.Equal(ExtractionRefusal.LinkLeavesFolder, refusal.Reason);
        Assert.Equal("a/out", refusal.Entry);
        AssertNothingLeft();
    }

    // Each link stays in the folder on its own, together they lead out: one to the root, the other going up from there. Followed by the
    // system, the second leads where the first leads and then up, the same written out without links would only go up to the root
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void LinksLeadingOutThroughOtherLinksAreRefused(string format)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false,
            Link("escape", "sub/self/../outside"), Folder("sub/"), Link("sub/self", ".."));

        Assert.Equal(ExtractionRefusal.LinkLeavesFolder, refusal.Reason);
        Assert.Equal("escape", refusal.Entry);
        AssertNothingLeft();

        refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false,
            Folder("a/b/"), Link("deep", "a/b"), Link("up", "deep/../../.."));
        Assert.Equal(ExtractionRefusal.LinkLeavesFolder, refusal.Reason);
        Assert.Equal("up", refusal.Entry);
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void LinksLeadingToEachOtherAreRefused(string format)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false, Link("a", "b"), Link("b", "a"));

        Assert.Equal(ExtractionRefusal.BrokenLink, refusal.Reason);
        AssertNothingLeft();
    }

    // Linux follows 40 links of a path, a chain of more leads nowhere there: refused whichever order the archive has them in
    [Theory]
    [InlineData("zip", false)]
    [InlineData("zip", true)]
    [InlineData("tar.gz", false)]
    [InlineData("tar.gz", true)]
    public void ChainsOfMoreThanFortyLinksAreRefused(string format, bool reversed)
    {
        Entry[] Chain(int length)
        {
            var links = Enumerable.Range(0, length).Select(i => Link($"l{i}", i == length - 1 ? "d" : $"l{i + 1}"));
            return [Folder("d/"), Text("d/x.txt", "x"), .. (reversed ? links.Reverse() : links)];
        }

        Extract(format, ExtractionLimits.None, LinkPolicy.Keep, false, Chain(40));
        Assert.Equal("x", ReadOut("l0/x.txt"));
        Directory.Delete(Destination, true);

        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false, Chain(41));
        Assert.Equal(ExtractionRefusal.BrokenLink, refusal.Reason);
        AssertNothingLeft();
    }

    // Every link leads through the next one twice: followed again each time, that's 2^30 links followed
    [Theory]
    [InlineData("zip", false)]
    [InlineData("zip", true)]
    [InlineData("tar.gz", false)]
    [InlineData("tar.gz", true)]
    public void EveryLinkIsFollowedOnce(string format, bool copyLinks)
    {
        // Making links needs a privilege there
        if (!copyLinks && OperatingSystem.IsWindows())
        {
            return;
        }

        var links = Enumerable.Range(0, 30).Select(i => Link($"l{i}", i == 29 ? "d" : $"l{i + 1}/../l{i + 1}"));
        var archive = Archive(format, [Folder("d/"), Text("d/x.txt", "x"), .. links]);
        SafeExtraction.Extract(FormatOf(format), archive, Destination, ExtractionLimits.None, LinkPolicy.Keep, false, copyLinks, CancellationToken.None);

        if (copyLinks)
        {
            Assert.Equal("x", ReadOut("l0/x.txt"));
            return;
        }

        // The system gives up on it (more than 40 links followed), it's still a link in the folder
        Assert.Equal("l1/../l1", new DirectoryInfo(Path.Combine(Destination, "l0")).LinkTarget);
    }

    // Links leading into each other's folders copy the archive over and over where links are copies: every copy is an entry
    [Fact]
    public void CopiesOfLinksCountAsEntries()
    {
        Entry[] entries = [Text("d/a.txt", "a"), Text("d/b.txt", "b"), Link("l1", "d"), Link("l2", "d"), Link("l3", "d")];

        var refusal = Assert.Throws<ExtractionRefusedException>(() => SafeExtraction.Extract(ArchiveFormat.TarGz, Archive("tar.gz", entries), Destination,
            new ExtractionLimits(13, long.MaxValue, int.MaxValue), LinkPolicy.Keep, false, true, CancellationToken.None));
        Assert.Equal(ExtractionRefusal.TooManyEntries, refusal.Reason);
        AssertNothingLeft();

        // Each link a folder and its two files
        SafeExtraction.Extract(ArchiveFormat.TarGz, Archive("tar.gz", entries), Destination, new ExtractionLimits(14, long.MaxValue, int.MaxValue), LinkPolicy.Keep,
            false, true, CancellationToken.None);
        Assert.Equal("b", ReadOut("l3/b.txt"));
    }

    // Nothing is written through a link, whichever comes first: the link or what would go through it
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void EntriesGoingThroughALinkAreRefused(string format)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false, Folder("lib/"), Link("lib64", "lib"), Text("lib64/x.so", "x"));
        Assert.Equal(ExtractionRefusal.ThroughLink, refusal.Reason);
        Assert.Equal("lib64/x.so", refusal.Entry);
        AssertNothingLeft();

        refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false, Folder("lib/"), Text("lib64/x.so", "x"), Link("lib64", "lib"));
        Assert.Equal(ExtractionRefusal.ThroughLink, refusal.Reason);
        Assert.Equal("lib64", refusal.Entry);
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void LinksInTheFolderAreKept(string format)
    {
        Extract(format, ExtractionLimits.None, LinkPolicy.Keep, false,
            Link("b.txt", "a.txt"), Text("a.txt", "a"), Text("lib/x.so", "x"), Link("lib64", "lib"), Link("bin/tool", "../lib/x.so"), Link("dangling", "nowhere"));

        Assert.Equal("a", ReadOut("b.txt"));
        Assert.Equal("x", ReadOut("lib64/x.so"));
        Assert.Equal("x", ReadOut("bin/tool"));
        if (OperatingSystem.IsWindows())
        {
            // Copies, and nothing to copy of what leads nowhere
            Assert.Null(new FileInfo(Path.Combine(Destination, "b.txt")).LinkTarget);
            Assert.False(File.Exists(Path.Combine(Destination, "dangling")));
            return;
        }

        Assert.Equal("a.txt", new FileInfo(Path.Combine(Destination, "b.txt")).LinkTarget);
        Assert.Equal("lib", new DirectoryInfo(Path.Combine(Destination, "lib64")).LinkTarget);
        Assert.Equal("../lib/x.so", new FileInfo(Path.Combine(Destination, "bin", "tool")).LinkTarget);
        Assert.Equal("nowhere", new FileInfo(Path.Combine(Destination, "dangling")).LinkTarget);
    }

    // Windows' way, on any system: links are copies of what they lead to, a folder's copy with the copies of the links in it
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void LinksAreCopiesWhereLinksCantBeMade(string format)
    {
        var archive = Archive(format,
            Link("all", "lib"), Text("a.txt", "a"), Link("b.txt", "a.txt"), Text("lib/real/x.so", "x"), Link("lib/x.so", "real/x.so"), Link("lib/again", "real"),
            Link("dangling", "nowhere"), Link("lib/real/loop", ".."));
        SafeExtraction.Extract(FormatOf(format), archive, Destination, ExtractionLimits.None, LinkPolicy.Keep, false, true, CancellationToken.None);

        Assert.Equal("a", ReadOut("b.txt"));
        Assert.Equal("x", ReadOut("lib/x.so"));
        Assert.Equal("x", ReadOut("lib/again/x.so"));
        Assert.Equal("x", ReadOut("all/x.so"));
        Assert.Equal("x", ReadOut("all/again/x.so"));
        Assert.Equal("x", ReadOut("all/real/x.so"));
        foreach (var file in Directory.GetFiles(Destination, "*", SearchOption.AllDirectories))
        {
            Assert.Null(new FileInfo(file).LinkTarget);
        }

        // Nothing to copy, and a copy of a folder holding the link would hold the copy
        Assert.False(File.Exists(Path.Combine(Destination, "dangling")));
        Assert.False(Directory.Exists(Path.Combine(Destination, "lib", "real", "loop")));
    }

    // A backslash separates the folders of a link's target like an entry's: the link leads where its checks followed it, a link with the
    // system's separators or a copy
    [Theory]
    [InlineData("zip", false)]
    [InlineData("zip", true)]
    [InlineData("tar.gz", false)]
    [InlineData("tar.gz", true)]
    public void BackslashesSeparateTheFoldersOfALinksTarget(string format, bool copyLinks)
    {
        // Making links needs a privilege there
        if (!copyLinks && OperatingSystem.IsWindows())
        {
            return;
        }

        var archive = Archive(format, Text("lib/real/x.so", "x"), Link("lib64", "lib\\real"), Link("bin\\tool", "..\\lib\\real\\x.so"));
        SafeExtraction.Extract(FormatOf(format), archive, Destination, ExtractionLimits.None, LinkPolicy.Keep, false, copyLinks, CancellationToken.None);

        Assert.Equal("x", ReadOut("lib64/x.so"));
        Assert.Equal("x", ReadOut("bin/tool"));
        if (!copyLinks)
        {
            Assert.Equal("lib/real", new DirectoryInfo(Path.Combine(Destination, "lib64")).LinkTarget);
            Assert.Equal("../lib/real/x.so", new FileInfo(Path.Combine(Destination, "bin", "tool")).LinkTarget);
        }
    }

    [Fact]
    public void HardLinksAreCopiesOfTheirFile()
    {
        Extract("tar.gz", ExtractionLimits.None, LinkPolicy.Keep, false, Text("a.txt", "a", (UnixFileMode)0x1ED), HardLink("bin/b.txt", "a.txt"));

        Assert.Equal("a", ReadOut("bin/b.txt"));
        Assert.Null(new FileInfo(Path.Combine(Destination, "bin", "b.txt")).LinkTarget);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(File.GetUnixFileMode(Path.Combine(Destination, "a.txt")), File.GetUnixFileMode(Path.Combine(Destination, "bin", "b.txt")));
        }

        Directory.Delete(Destination, true);
        var refusal = Refused("tar.gz", ExtractionLimits.None, LinkPolicy.Keep, false, HardLink("b.txt", "a.txt"), Text("a.txt", "a"));
        Assert.Equal(ExtractionRefusal.BrokenLink, refusal.Reason);
        refusal = Refused("tar.gz", ExtractionLimits.None, LinkPolicy.Keep, false, Text("a.txt", "a"), HardLink("b.txt", "../a.txt"));
        Assert.Equal(ExtractionRefusal.LinkLeavesFolder, refusal.Reason);
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void TheEntriesAreLimited(string format)
    {
        Entry[] entries = [Text("a.txt", "a"), Text("b.txt", "b"), Text("c.txt", "c")];

        var refusal = Refused(format, new ExtractionLimits(2, long.MaxValue, int.MaxValue), LinkPolicy.Refuse, false, entries);
        Assert.Equal(ExtractionRefusal.TooManyEntries, refusal.Reason);
        AssertNothingLeft();

        Extract(format, new ExtractionLimits(3, long.MaxValue, int.MaxValue), LinkPolicy.Refuse, false, entries);
        Assert.Equal("c", ReadOut("c.txt"));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void TheBytesAreLimited(string format)
    {
        Entry[] entries = [Text("a.txt", new string('a', 100)), Text("b.txt", new string('b', 100)), Text("c.txt", new string('c', 100))];

        var refusal = Refused(format, new ExtractionLimits(int.MaxValue, 299, int.MaxValue), LinkPolicy.Refuse, false, entries);
        Assert.Equal(ExtractionRefusal.TooLarge, refusal.Reason);
        AssertNothingLeft();

        Extract(format, new ExtractionLimits(int.MaxValue, 300, int.MaxValue), LinkPolicy.Refuse, false, entries);
        Assert.Equal(new string('c', 100), ReadOut("c.txt"));
    }

    // The copies a link makes count too: a file of the archive copied over and over would fill a disk all the same
    [Fact]
    public void CopiesOfLinksCountTowardsTheBytes()
    {
        var archive = Archive("tar.gz", Text("a.txt", new string('a', 100)), HardLink("b.txt", "a.txt"), HardLink("c.txt", "a.txt"));
        var refusal = Assert.Throws<ExtractionRefusedException>(() =>
            SafeExtraction.ExtractTarGz(archive, Destination, new ExtractionLimits(int.MaxValue, 250, int.MaxValue), LinkPolicy.Keep));

        Assert.Equal(ExtractionRefusal.TooLarge, refusal.Reason);
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void TheRatioIsLimited(string format)
    {
        var bomb = Zeros("bomb.bin", 4 << 20);

        var refusal = Refused(format, ModLimits, LinkPolicy.Refuse, false, Text("fine.txt", "fine"), bomb);
        Assert.Equal(ExtractionRefusal.RatioTooHigh, refusal.Reason);
        AssertNothingLeft();

        // Small files compress past any ratio and can't fill a disk
        Extract(format, ModLimits, LinkPolicy.Refuse, false, Zeros("small.bin", 64 << 10));
        Assert.Equal(64 << 10, new FileInfo(Path.Combine(Destination, "small.bin")).Length);
        Directory.Delete(Destination, true);

        Extract(format, ExtractionLimits.None, LinkPolicy.Refuse, false, bomb);
        Assert.Equal(4 << 20, new FileInfo(Path.Combine(Destination, "bomb.bin")).Length);
    }

    // No file is held to the ratio up to RatioFloorBytes, the archive is: files of zeros just that long would fill a disk all the same
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void ManySmallFilesAreHeldToTheRatioTogether(string format)
    {
        var bombs = Enumerable.Range(0, 16).Select(i => Zeros($"bomb{i}.bin", SafeExtraction.RatioFloorBytes)).ToArray();

        var refusal = Refused(format, ModLimits, LinkPolicy.Refuse, false, bombs);
        Assert.Equal(ExtractionRefusal.RatioTooHigh, refusal.Reason);
        AssertNothingLeft();

        // What hardly compresses keeps the archive's ratio down (a tar.gz is held to it as it's read: before the files of zeros here)
        var noise = new byte[2 << 20];
        new Random(1).NextBytes(noise);
        Extract(format, ModLimits, LinkPolicy.Refuse, false, [Bytes("noise.bin", noise), .. bombs[..2]]);
        Assert.Equal(SafeExtraction.RatioFloorBytes, new FileInfo(Path.Combine(Destination, "bomb1.bin")).Length);
    }

    // The copies links make are written too, held to the archive's ratio like what it inflates to
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void CopiesOfLinksAreHeldToTheRatio(string format)
    {
        Entry[] entries =
        [
            Zeros("d/zeros.bin", 512 << 10),
            .. Enumerable.Range(0, 20).Select(i => format == "zip" ? Link($"l{i}", "d/zeros.bin") : HardLink($"l{i}", "d/zeros.bin"))
        ];

        var refusal = Assert.Throws<ExtractionRefusedException>(() => SafeExtraction.Extract(FormatOf(format), Archive(format, entries), Destination, ModLimits,
            LinkPolicy.Keep, false, true, CancellationToken.None));
        Assert.Equal(ExtractionRefusal.RatioTooHigh, refusal.Reason);
        AssertNothingLeft();

        SafeExtraction.Extract(FormatOf(format), Archive(format, entries), Destination, ExtractionLimits.None, LinkPolicy.Keep, false, true,
            CancellationToken.None);
        Assert.Equal(512 << 10, new FileInfo(Path.Combine(Destination, "l19")).Length);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void LimitsArentNegative(string format)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Extract(format, default, LinkPolicy.Refuse, false, Text("a.txt", "a")));
        Assert.Throws<ArgumentOutOfRangeException>(() => Extract(format, new ExtractionLimits(-1, 1, 1), LinkPolicy.Refuse, false, Text("a.txt", "a")));
        AssertNothingLeft();
    }

    // As far as the umask lets them, like an archive tool run by the user
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void UnixModesAreKept(string format)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var probe = Path.Combine(_root, "probe");
        Directory.CreateDirectory(probe);
        var allowed = File.GetUnixFileMode(probe);
        const UnixFileMode executable = (UnixFileMode)0x1ED;
        const UnixFileMode plain = (UnixFileMode)0x1A4;
        const UnixFileMode own = (UnixFileMode)0x180;
        const UnixFileMode readOnlyFolder = (UnixFileMode)0x16D;

        Extract(format, ExtractionLimits.None, LinkPolicy.Refuse, false,
            Text("run.sh", "#!/bin/sh", executable), Text("data.txt", "data", plain), Text("secret.txt", "secret", own),
            Folder("locked/", readOnlyFolder), Text("locked/inside.txt", "inside", plain));

        Assert.Equal(executable & allowed, File.GetUnixFileMode(Path.Combine(Destination, "run.sh")));
        Assert.Equal(plain & allowed, File.GetUnixFileMode(Path.Combine(Destination, "data.txt")));
        Assert.Equal(own & allowed, File.GetUnixFileMode(Path.Combine(Destination, "secret.txt")));
        Assert.Equal(readOnlyFolder & allowed, File.GetUnixFileMode(Path.Combine(Destination, "locked")));
        Assert.Equal("inside", ReadOut("locked/inside.txt"));
    }

    // A zip made on Windows has no modes: its files get the system's defaults
    [Fact]
    public void FilesWithoutModesGetTheDefaults()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var probe = Path.Combine(_root, "probe.txt");
        File.WriteAllText(probe, "");
        Extract("zip", ExtractionLimits.None, LinkPolicy.Refuse, false, Text("plain.txt", "plain"));

        Assert.Equal(File.GetUnixFileMode(probe), File.GetUnixFileMode(Path.Combine(Destination, "plain.txt")));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void TheSingleTopFolderIsStripped(string format)
    {
        Extract(format, ExtractionLimits.None, LinkPolicy.Keep, true,
            Folder("top/"), Text("top/a.txt", "a"), Text("top/sub/b.txt", "b"), Link("top/c.txt", "sub/b.txt"));

        Assert.Equal("a", ReadOut("a.txt"));
        Assert.Equal("b", ReadOut("sub/b.txt"));
        Assert.Equal("b", ReadOut("c.txt"));
        Assert.False(Directory.Exists(Path.Combine(Destination, "top")));
    }

    // GitHub's archives of a commit: a global header of the commit, then everything in a folder named after the repository and commit
    [Fact]
    public void AGitHubArchiveIsExtractedWithoutItsTopFolder()
    {
        var archive = GitHubTarGz("497a36c8e11fd4d62fddb2c12714a9f2d908e7d8",
            Folder("twinsanity-reversed-497a36c/"), Text("twinsanity-reversed-497a36c/README.md", "readme", (UnixFileMode)0x1A4),
            Text("twinsanity-reversed-497a36c/tools/build.py", "print()", (UnixFileMode)0x1ED),
            HardLink("twinsanity-reversed-497a36c/tools/copy.py", "twinsanity-reversed-497a36c/tools/build.py"));
        SafeExtraction.ExtractTarGz(archive, Destination, ExtractionLimits.None, LinkPolicy.Keep, stripSingleTopFolder: true);

        Assert.Equal("readme", ReadOut("README.md"));
        Assert.Equal("print()", ReadOut("tools/build.py"));
        Assert.Equal("print()", ReadOut("tools/copy.py"));
        Assert.Equal(["README.md", "tools"], Directory.GetFileSystemEntries(Destination).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    // What `tar czf` writes, the way toolchains come: GNU entries, "./" before every name, names and link targets past 100 characters in
    // entries of their own, hard links between a program's names
    [Fact]
    public void GnuTarsAreExtracted()
    {
        var name = string.Concat(Enumerable.Repeat("long-folder-name/", 8)) + "mips64r5900el-ps2-elf-gcc-15.2.0";
        using var archive = GnuTarGz(Folder("./"), Folder("./ps2dev/"), Text($"./ps2dev/{name}", "gcc", (UnixFileMode)0x1ED),
            HardLink("./ps2dev/bin/mips64r5900el-ps2-elf-gcc", $"./ps2dev/{name}"), Folder("./ps2dev/lib/"), Text("./ps2dev/lib/libc.a", "libc"),
            Link("./ps2dev/lib64", "lib"));
        SafeExtraction.ExtractTarGz(archive, Destination, ExtractionLimits.None, LinkPolicy.Keep, stripSingleTopFolder: true);

        Assert.Equal("gcc", ReadOut(name));
        Assert.Equal("gcc", ReadOut("bin/mips64r5900el-ps2-elf-gcc"));
        Assert.Equal("libc", ReadOut("lib64/libc.a"));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(Path.Combine(Destination, name)).HasFlag(UnixFileMode.UserExecute));
        }
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void AnArchiveWithoutOneTopFolderIsRefusedWhenItsStripped(string format)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Refuse, true, Text("top/a.txt", "a"), Text("other/b.txt", "b"));
        Assert.Equal(ExtractionRefusal.NoSingleTopFolder, refusal.Reason);
        Assert.Equal("other/b.txt", refusal.Entry);
        AssertNothingLeft();

        refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Refuse, true, Text("top/a.txt", "a"), Text("readme.txt", "b"));
        Assert.Equal(ExtractionRefusal.NoSingleTopFolder, refusal.Reason);
        AssertNothingLeft();

        refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Refuse, true, Text("readme.txt", "b"));
        Assert.Equal(ExtractionRefusal.NoSingleTopFolder, refusal.Reason);
        AssertNothingLeft();
    }

    // The tar's entries are written as they come: what came before the refused one goes with the folder they went into
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void AFailedExtractionLeavesNeitherTheDestinationNorThePartial(string format)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false,
            Text("a.txt", "a"), Folder("sub/"), Text("sub/b.txt", "b"), Link("sub/out", "../../out"));

        Assert.Equal(ExtractionRefusal.LinkLeavesFolder, refusal.Reason);
        AssertNothingLeft();
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    // What an extraction that never finished left
    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void ALeftoverPartialIsReplaced(string format)
    {
        Directory.CreateDirectory(Path.Combine(Partial, "old"));
        File.WriteAllText(Path.Combine(Partial, "old", "junk.txt"), "junk");

        Extract(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Text("a.txt", "a"));

        Assert.Equal(["a.txt"], Directory.GetFileSystemEntries(Destination).Select(Path.GetFileName));
        Assert.False(Directory.Exists(Partial));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void ADestinationThatsThereIsLeftAlone(string format)
    {
        Directory.CreateDirectory(Destination);
        File.WriteAllText(Path.Combine(Destination, "mine.txt"), "mine");

        Assert.Throws<IOException>(() => Extract(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Text("mine.txt", "theirs")));

        Assert.Equal("mine", ReadOut("mine.txt"));
        Assert.False(Directory.Exists(Partial));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void PipesAndDevicesAreRefused(string format)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Keep, false, Fifo("pipe"));

        Assert.Equal(ExtractionRefusal.SpecialFile, refusal.Reason);
        AssertNothingLeft();
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void EntriesOfOnePathAreRefused(string format)
    {
        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Text("a.txt", "a"), Text("a.txt", "b"));
        Assert.Equal(ExtractionRefusal.SamePath, refusal.Reason);
        AssertNothingLeft();

        refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Text("a", "a"), Text("a/b.txt", "b"));
        Assert.Equal(ExtractionRefusal.SamePath, refusal.Reason);
        AssertNothingLeft();

        // A folder named again is the same folder
        Extract(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Folder("a/"), Text("a/b.txt", "b"), Folder("a/"));
        Assert.Equal("b", ReadOut("a/b.txt"));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar.gz")]
    public void ACancelledExtractionLeavesNothing(string format)
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var archive = Archive(format, Text("a.txt", "a"));

        Assert.ThrowsAny<OperationCanceledException>(() => SafeExtraction.Extract(FormatOf(format), archive, Destination, ExtractionLimits.None, LinkPolicy.Refuse,
            false, false, cancelled.Token));

        AssertNothingLeft();
    }

    // ZipArchive would read it all into memory
    [Fact]
    public void AZipOfAStreamThatCantSeekIsExtracted()
    {
        using var archive = new ForwardOnlyStream(Archive("zip", Text("a.txt", "a"), Text("b/c.txt", "c")));
        SafeExtraction.ExtractZip(archive, Destination, ModLimits);

        Assert.Equal("a", ReadOut("a.txt"));
        Assert.Equal("c", ReadOut("b/c.txt"));
        Assert.Equal(["out"], Directory.GetFileSystemEntries(_root).Select(Path.GetFileName));
    }

    // Windows refuses them or takes them for a device or a stream of a file, other systems take them as they are
    [Theory]
    [InlineData("zip", "name:stream.txt")]
    [InlineData("zip", "dots./a.txt")]
    [InlineData("zip", "nul.txt")]
    [InlineData("tar.gz", "name:stream.txt")]
    [InlineData("tar.gz", "space /a.txt")]
    [InlineData("tar.gz", "folder/COM1")]
    public void NamesWindowsCantHaveAreRefusedThere(string format, string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            Extract(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Text(name, "a"));
            Assert.Equal("a", ReadOut(name));
            return;
        }

        var refusal = Refused(format, ExtractionLimits.None, LinkPolicy.Refuse, false, Text(name, "a"));
        Assert.Equal(ExtractionRefusal.InvalidName, refusal.Reason);
        AssertNothingLeft();
    }

    private static Stream Archive(string format, params Entry[] entries)
    {
        return format == "zip" ? Zip(entries) : TarGz(entries);
    }

    private static ArchiveFormat FormatOf(string format)
    {
        return format == "zip" ? ArchiveFormat.Zip : ArchiveFormat.TarGz;
    }

    private void Extract(string format, ExtractionLimits limits, LinkPolicy links, bool strip, params Entry[] entries)
    {
        using var archive = Archive(format, entries);
        if (format == "zip")
        {
            SafeExtraction.ExtractZip(archive, Destination, limits, links, strip);
        }
        else
        {
            SafeExtraction.ExtractTarGz(archive, Destination, limits, links, strip);
        }
    }

    private ExtractionRefusedException Refused(string format, ExtractionLimits limits, LinkPolicy links, bool strip, params Entry[] entries)
    {
        return Assert.Throws<ExtractionRefusedException>(() => Extract(format, limits, links, strip, entries));
    }

    private string ReadOut(string path)
    {
        return File.ReadAllText(Path.Combine(Destination, path), Encoding.UTF8);
    }

    private void AssertNothingLeft()
    {
        Assert.False(Directory.Exists(Destination));
        Assert.False(File.Exists(Destination));
        Assert.False(Directory.Exists(Partial));
        Assert.False(File.Exists(Partial + ".zip"));
    }

    [UnsupportedOSPlatform("windows")]
    private static void MakeWritable(DirectoryInfo folder)
    {
        folder.UnixFileMode |= UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        foreach (var subfolder in folder.EnumerateDirectories())
        {
            if (subfolder.LinkTarget == null)
            {
                MakeWritable(subfolder);
            }
        }
    }

    private sealed class ForwardOnlyStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return inner.Read(buffer, offset, count);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
