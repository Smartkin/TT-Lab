using System.Diagnostics;
using TT_Lab.Libraries;

namespace TT_Lab.Tests.Build;

// A staging folder links the disc's files instead of copying them: a link is the same file under another name. Where the file system can't
// link (another volume, FAT) the file is copied with its write time, which tells a copy that's up to date
public sealed class HardLinksTests : IDisposable
{
    private static readonly DateTime Written = new(2004, 9, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Directory.CreateTempSubdirectory("TTLabLinks_").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Make(string name, params byte[] content)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, Written);
        return path;
    }

    // The device and inode stat gives, the file system's own word on it
    private static string Inode(string path)
    {
        var info = new ProcessStartInfo("stat") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in new[] { "-c", "%d:%i", path })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }

    [Fact]
    public void ALinkIsTheSameFile()
    {
        var disc = Make("SLES_525.68", 1, 2, 3);
        var link = Path.Combine(_root, "staged");

        Assert.True(HardLinks.TryLink(disc, link));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(link));
        Assert.True(HardLinks.AreSameFile(disc, link));
        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(Inode(disc), Inode(link));
        }

        // What's written into one name is in the other's: why nothing writes into a staged file
        using (var stream = new FileStream(link, FileMode.Append))
        {
            stream.WriteByte(4);
        }

        Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(disc));
    }

    [Fact]
    public void ACopyMadeWhereLinkingFailsHasTheWriteTime()
    {
        var disc = Make("Crash.BD", 5, 6);
        var copy = Path.Combine(_root, "copied");
        using (HardLinks.RefuseLinks())
        {
            Assert.False(HardLinks.TryLink(disc, copy));
            Assert.False(File.Exists(copy));
            Assert.False(HardLinks.LinkOrCopy(disc, copy));
        }

        Assert.Equal([5, 6], File.ReadAllBytes(copy));
        Assert.Equal(Written, File.GetLastWriteTimeUtc(copy));
        Assert.False(HardLinks.AreSameFile(disc, copy));
        if (OperatingSystem.IsLinux())
        {
            Assert.NotEqual(Inode(disc), Inode(copy));
        }

        var link = Path.Combine(_root, "linked");
        Assert.True(HardLinks.LinkOrCopy(disc, link));
        Assert.True(HardLinks.AreSameFile(disc, link));
    }

    [Fact]
    public void NothingIsWrittenIntoANameThatsThere()
    {
        var disc = Make("Music.mb", 1);
        var other = Make("Other", 2);
        var link = Path.Combine(_root, "staged");
        Assert.True(HardLinks.TryLink(disc, link));

        Assert.False(HardLinks.TryLink(other, link));
        Assert.Throws<IOException>(() => HardLinks.LinkOrCopy(other, link));
        using (HardLinks.RefuseLinks())
        {
            Assert.Throws<IOException>(() => HardLinks.LinkOrCopy(other, link));
        }

        Assert.Equal([1], File.ReadAllBytes(disc));
        Assert.True(HardLinks.AreSameFile(disc, link));
    }

    // A symbolic link of the disc pointing elsewhere from its own folder: its target is what's linked
    [Fact]
    public void ASymbolicLinksTargetIsLinked()
    {
        if (OperatingSystem.IsWindows())
        {
            // Making symbolic links takes the developer mode or an administrator there
            return;
        }

        var target = Make("Intro.pss", 7);
        Directory.CreateDirectory(Path.Combine(_root, "Videos"));
        var symbolic = Path.Combine(_root, "Videos", "Intro.pss");
        File.CreateSymbolicLink(symbolic, Path.Combine("..", "Intro.pss"));
        var link = Path.Combine(_root, "staged");

        Assert.True(HardLinks.TryLink(symbolic, link));

        Assert.Null(new FileInfo(link).LinkTarget);
        Assert.True(HardLinks.AreSameFile(target, link));
        Assert.Equal([7], File.ReadAllBytes(link));
    }

    // Files copied off a disc can be read-only, an attribute of the file and every name of it: Windows deletes no name of such a file, and
    // clearing it to take a staged name away took it off the disc's file for good
    [Fact]
    public void TakingANameAwayLeavesTheFileAsItIs()
    {
        var disc = Make("SLES_525.68", 1, 2);
        var link = Path.Combine(_root, "staged");
        Assert.True(HardLinks.TryLink(disc, link));
        File.SetAttributes(disc, File.GetAttributes(disc) | FileAttributes.ReadOnly);
        try
        {
            HardLinks.Unlink(link);

            Assert.False(File.Exists(link));
            Assert.True(File.GetAttributes(disc).HasFlag(FileAttributes.ReadOnly));
            Assert.Equal([1, 2], File.ReadAllBytes(disc));
            Assert.Equal(Written, File.GetLastWriteTimeUtc(disc));
            // Nothing there, nothing to do
            HardLinks.Unlink(link);
        }
        finally
        {
            File.SetAttributes(disc, File.GetAttributes(disc) & ~FileAttributes.ReadOnly);
        }
    }

    [Fact]
    public void FilesOfAnotherNameAreNotTheSame()
    {
        var first = Make("first", 1);
        var second = Make("second", 1);

        Assert.False(HardLinks.AreSameFile(first, second));
        Assert.True(HardLinks.AreSameFile(first, Path.Combine(_root, ".", "first")));
        Assert.Null(HardLinks.AreSameFile(first, Path.Combine(_root, "missing")));
    }
}
