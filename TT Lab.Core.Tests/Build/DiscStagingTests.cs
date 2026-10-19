using TT_Lab.Discs;
using TT_Lab.Libraries;
using SyncResult = TT_Lab.Discs.DiscStaging.SyncResult;

namespace TT_Lab.Tests.Build;

// Images are made of a staging folder of the disc's files linked: a sync links what the disc has and takes away what it doesn't, and what's
// put in place of a staged file never goes into the disc's through its link
public sealed class DiscStagingTests : IDisposable
{
    private static readonly DateTime Written = new(2004, 9, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Directory.CreateTempSubdirectory("TTLabStaging_").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Disc => Path.Combine(_root, "disc", "ps2");

    private string Staging => Path.Combine(_root, "build", "ps2", "disc");

    private string AddToDisc(string path, params byte[] content) => Write(Path.Combine(Disc, path), content);

    private string MakeFile(string name, params byte[] content) => Write(Path.Combine(_root, "made", name), content);

    private static string Write(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, Written);
        return path;
    }

    private string DiscFile(string path) => Path.Combine(Disc, path);

    private string StagedFile(string path) => Path.Combine(Staging, path);

    // Every file of the disc, its bytes and time: the disc is never written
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

    private List<string> Staged()
    {
        return Directory.EnumerateFiles(Staging, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Staging, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void EveryFileOfTheDiscIsLinkedAndASecondSyncChangesNothing()
    {
        AddToDisc("SYSTEM.CNF", 1);
        AddToDisc("SLES_525.68", 2, 3);
        AddToDisc(Path.Combine("Crash6", "Music.mb"), 4);
        AddToDisc(Path.Combine("Crash6", "Music.mh"), 5);
        AddToDisc(Path.Combine("Videos", "Deeper", "Intro.pss"), 6);
        Directory.CreateDirectory(DiscFile("Empty"));
        var before = DiscFiles();

        Assert.Equal(new SyncResult(5, 0, 0, 0), DiscStaging.Sync(Disc, Staging));

        Assert.Equal(["Crash6/Music.mb", "Crash6/Music.mh", "SLES_525.68", "SYSTEM.CNF", "Videos/Deeper/Intro.pss"], Staged());
        foreach (var path in before.Keys)
        {
            Assert.True(HardLinks.AreSameFile(DiscFile(path), StagedFile(path)), path);
        }

        Assert.True(Directory.Exists(StagedFile("Empty")));
        Assert.Equal(new SyncResult(0, 0, 0, 5), DiscStaging.Sync(Disc, Staging));
        AssertSame(before, DiscFiles());
    }

    [Fact]
    public void WhereLinkingFailsFilesAreCopiedWhenTheirSizeOrTimeDiffer()
    {
        AddToDisc("SLES_525.68", 1, 2);
        var music = AddToDisc(Path.Combine("Crash6", "Music.mb"), 3);
        using (HardLinks.RefuseLinks())
        {
            Assert.Equal(new SyncResult(0, 2, 0, 0), DiscStaging.Sync(Disc, Staging));
            Assert.False(HardLinks.AreSameFile(music, StagedFile(Path.Combine("Crash6", "Music.mb"))));
            Assert.Equal(Written, File.GetLastWriteTimeUtc(StagedFile(Path.Combine("Crash6", "Music.mb"))));
            Assert.Equal(new SyncResult(0, 0, 0, 2), DiscStaging.Sync(Disc, Staging));

            // twinmusic wrote the music bank anew
            File.WriteAllBytes(music, [4, 5]);
            Assert.Equal(new SyncResult(0, 1, 0, 1), DiscStaging.Sync(Disc, Staging));
            Assert.Equal([4, 5], File.ReadAllBytes(StagedFile(Path.Combine("Crash6", "Music.mb"))));
        }

        // Linking works again, the copies make way for links
        Assert.Equal(new SyncResult(2, 0, 0, 0), DiscStaging.Sync(Disc, Staging));
        Assert.True(HardLinks.AreSameFile(music, StagedFile(Path.Combine("Crash6", "Music.mb"))));
    }

    [Fact]
    public void WhatTheDiscNoLongerHasIsRemoved()
    {
        AddToDisc("SYSTEM.CNF", 1);
        AddToDisc(Path.Combine("Videos", "Intro.pss"), 2);
        AddToDisc(Path.Combine("Videos", "Deeper", "Outro.pss"), 3);
        DiscStaging.Sync(Disc, Staging);
        // What a stopped write left, and a file nothing staged
        File.WriteAllBytes(StagedFile($".SYSTEM.CNF.{Guid.NewGuid():N}.tmp"), [4]);
        File.WriteAllBytes(StagedFile("Stray.bin"), [5]);
        Directory.Delete(DiscFile("Videos"), true);

        Assert.Equal(new SyncResult(0, 0, 4, 1), DiscStaging.Sync(Disc, Staging));

        Assert.Equal(["SYSTEM.CNF"], Staged());
        Assert.False(Directory.Exists(StagedFile("Videos")));
    }

    [Fact]
    public void NamesAreMatchedWithoutCase()
    {
        // An NTSC disc's archive asked for the way the PAL extract names it
        var archive = AddToDisc(Path.Combine("CRASH6", "CRASH.BD"), 1);
        DiscStaging.Sync(Disc, Staging);

        Assert.Equal(StagedFile(Path.Combine("CRASH6", "CRASH.BD")), DiscStaging.PathFor(Staging, "Crash6/Crash.BD"));
        Assert.Equal(StagedFile(Path.Combine("CRASH6", "New.bin")), DiscStaging.PathFor(Staging, "crash6\\New.bin"));
        Assert.Equal(StagedFile(Path.Combine("Missing", "File")), DiscStaging.PathFor(Staging + Path.DirectorySeparatorChar, "Missing/File"));

        // What's put in place of a staged file takes its name: one more in another case would be another file on the disc
        Assert.True(DiscStaging.Replace(Staging, "crash6/crash.bd", MakeFile("built.bd", 2)));
        Assert.Equal(["CRASH6/CRASH.BD"], Staged());
        Assert.Equal([2], File.ReadAllBytes(StagedFile(Path.Combine("CRASH6", "CRASH.BD"))));
        Assert.Equal([1], File.ReadAllBytes(archive));

        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // Where names of two cases are two files, a staged name of another case than the disc's is the disc's file, a second one goes
        Write(StagedFile(Path.Combine("crash6", "crash.bd")), [3]);
        Assert.Equal(new SyncResult(1, 0, 1, 0), DiscStaging.Sync(Disc, Staging));
        Assert.Equal(["CRASH6/CRASH.BD"], Staged());
        Assert.True(HardLinks.AreSameFile(archive, StagedFile(Path.Combine("CRASH6", "CRASH.BD"))));
    }

    [Fact]
    public void WhatsReplacedOrWrittenNeverGoesIntoTheDisc()
    {
        AddToDisc("SLES_525.68", 1, 2);
        AddToDisc(Path.Combine("Crash6", "Crash.BD"), 3, 4);
        var header = AddToDisc(Path.Combine("Crash6", "Crash.BH"), 5);
        var before = DiscFiles();
        DiscStaging.Sync(Disc, Staging);
        var elf = MakeFile("SLES_525.68", 7, 7, 7);

        Assert.True(DiscStaging.Replace(Staging, "SLES_525.68", elf));
        Assert.False(DiscStaging.Replace(Staging, "SLES_525.68", elf));
        DiscStaging.Write(Staging, "Crash6/Crash.BD", stream => stream.Write([8, 8]));
        // A write that throws leaves the staged file as it was, and nothing next to it
        Assert.Throws<InvalidOperationException>(() => DiscStaging.Write(Staging, "Crash6/Crash.BH", stream =>
        {
            stream.WriteByte(9);
            throw new InvalidOperationException("Stopped");
        }));

        AssertSame(before, DiscFiles());
        Assert.Equal(["Crash6/Crash.BD", "Crash6/Crash.BH", "SLES_525.68"], Staged());
        Assert.Equal([7, 7, 7], File.ReadAllBytes(StagedFile("SLES_525.68")));
        Assert.Equal([8, 8], File.ReadAllBytes(StagedFile(Path.Combine("Crash6", "Crash.BD"))));
        Assert.True(HardLinks.AreSameFile(header, StagedFile(Path.Combine("Crash6", "Crash.BH"))));

        // Copied where linking fails, a replaced file is a file of its own all the same
        using (HardLinks.RefuseLinks())
        {
            Assert.True(DiscStaging.Replace(Staging, "Crash6/Crash.BH", MakeFile("Crash.BH", 6, 6)));
        }

        AssertSame(before, DiscFiles());
        Assert.Equal([6, 6], File.ReadAllBytes(StagedFile(Path.Combine("Crash6", "Crash.BH"))));

        // A sync leaves what's about to be replaced alone, else it takes the disc's back
        Assert.Equal(new SyncResult(0, 0, 0, 0), DiscStaging.Sync(Disc, Staging, ["sles_525.68", "Crash6\\Crash.BD", "Crash6/Crash.BH"]));
        Assert.Equal([7, 7, 7], File.ReadAllBytes(StagedFile("SLES_525.68")));
        Assert.Equal(new SyncResult(3, 0, 0, 0), DiscStaging.Sync(Disc, Staging));
        Assert.True(HardLinks.AreSameFile(DiscFile("SLES_525.68"), StagedFile("SLES_525.68")));
        AssertSame(before, DiscFiles());
    }

    // Files copied off a disc can be read-only, every name of them: the staged names go, replaced, written over or no longer on the disc,
    // and the disc's files keep it
    [Fact]
    public void TheDiscsReadOnlyFilesStayReadOnly()
    {
        AddToDisc("SLES_525.68", 1, 2);
        AddToDisc(Path.Combine("Crash6", "Crash.BH"), 3);
        var video = AddToDisc(Path.Combine("Videos", "Intro.pss"), 4);
        foreach (var file in Directory.EnumerateFiles(Disc, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        }

        try
        {
            DiscStaging.Sync(Disc, Staging);
            Assert.True(DiscStaging.Replace(Staging, "SLES_525.68", MakeFile("built", 5)));
            DiscStaging.Write(Staging, "Crash6/Crash.BH", stream => stream.Write([6]));
            File.Move(video, DiscFile(Path.Combine("Videos", "Outro.pss")));
            Assert.Equal(new SyncResult(1, 0, 1, 0), DiscStaging.Sync(Disc, Staging, ["SLES_525.68", "Crash6/Crash.BH"]));

            Assert.Equal(["Crash6/Crash.BH", "SLES_525.68", "Videos/Outro.pss"], Staged());
            Assert.Equal([5], File.ReadAllBytes(StagedFile("SLES_525.68")));
            Assert.Equal([6], File.ReadAllBytes(StagedFile(Path.Combine("Crash6", "Crash.BH"))));
            var disc = DiscFiles();
            Assert.Equal([1, 2], disc["SLES_525.68"].Bytes);
            Assert.Equal([3], disc[Path.Combine("Crash6", "Crash.BH")].Bytes);
            Assert.Equal([4], disc[Path.Combine("Videos", "Outro.pss")].Bytes);
            Assert.All(disc, file =>
            {
                Assert.True(File.GetAttributes(DiscFile(file.Key)).HasFlag(FileAttributes.ReadOnly), file.Key);
                Assert.Equal(Written, file.Value.Written);
            });
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }
        }
    }

    [Fact]
    public void TheStagingFolderIsNeitherTheDiscsNorInItNorAroundIt()
    {
        AddToDisc("SYSTEM.CNF", 1);

        Assert.Throws<ArgumentException>(() => DiscStaging.Sync(Disc, Disc));
        Assert.Throws<ArgumentException>(() => DiscStaging.Sync(Disc, Path.Combine(Disc, "staging")));
        Assert.Throws<ArgumentException>(() => DiscStaging.Sync(Disc, _root));
        Assert.Throws<ArgumentException>(() => DiscStaging.PathFor(Staging, "../outside"));
        Assert.Throws<ArgumentException>(() => DiscStaging.Replace(Staging, Path.Combine(_root, "elsewhere"), DiscFile("SYSTEM.CNF")));
        Assert.Throws<OperationCanceledException>(() => DiscStaging.Sync(Disc, Staging, new CancellationToken(true)));
        Assert.Equal([1], File.ReadAllBytes(DiscFile("SYSTEM.CNF")));
        Assert.Single(Directory.EnumerateFileSystemEntries(Disc));
    }
}
