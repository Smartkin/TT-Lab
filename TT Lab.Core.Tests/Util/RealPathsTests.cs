using TT_Lab.Util;

namespace TT_Lab.Tests.Util;

// Where a path really leads: every link along it followed, its target's own folders too, and what isn't there yet kept as it is
public sealed class RealPathsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("TT Lab Tests").FullName;

    private string Real => RealPaths.Of(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    private string Folder(params string[] names)
    {
        var folder = Path.Combine([_folder, .. names]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    // Windows makes links only for administrators and developer mode
    private static bool TryLink(string path, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(path, target);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [Fact]
    public void APathWithoutLinksIsItself()
    {
        var folder = Folder("a", "b");
        Assert.Equal(Path.Combine(Real, "a", "b"), RealPaths.Of(folder));
        Assert.Equal(Path.Combine(Real, "a"), RealPaths.Of(Path.Combine(folder, "..")));
    }

    [Fact]
    public void WhatsNotThereYetStaysAsItIs()
    {
        var real = Folder("real");
        if (TryLink(Path.Combine(_folder, "link"), real))
        {
            Assert.Equal(Path.Combine(Real, "real", "not", "yet"), RealPaths.Of(Path.Combine(_folder, "link", "not", "yet")));
        }
    }

    [Fact]
    public void ALinkToALinkIsFollowedToTheEnd()
    {
        var real = Folder("real");
        if (TryLink(Path.Combine(_folder, "first"), real) && TryLink(Path.Combine(_folder, "second"), Path.Combine(_folder, "first")))
        {
            Assert.Equal(Path.Combine(Real, "real"), RealPaths.Of(Path.Combine(_folder, "second")));
        }
    }

    // A file's own link target only says where the last step goes
    [Fact]
    public void TheFoldersOfALinksTargetAreFollowedToo()
    {
        Folder("real", "inner");
        if (TryLink(Path.Combine(_folder, "folder"), Path.Combine(_folder, "real")) && TryLink(Path.Combine(_folder, "link"), Path.Combine(_folder, "folder", "inner")))
        {
            Assert.Equal(Path.Combine(Real, "real", "inner"), RealPaths.Of(Path.Combine(_folder, "link")));
        }
    }

    [Fact]
    public void ARelativeTargetStartsWhereTheLinkIs()
    {
        var folder = Folder("a", "b");
        Folder("a", "c");
        if (TryLink(Path.Combine(folder, "link"), Path.Combine("..", "c")))
        {
            Assert.Equal(Path.Combine(Real, "a", "c", "file"), RealPaths.Of(Path.Combine(folder, "link", "file")));
        }
    }

    [Fact]
    public void LinksLeadingToEachOtherEnd()
    {
        if (TryLink(Path.Combine(_folder, "one"), Path.Combine(_folder, "two")) && TryLink(Path.Combine(_folder, "two"), Path.Combine(_folder, "one")))
        {
            Assert.StartsWith(Real, RealPaths.Of(Path.Combine(_folder, "one", "file")));
        }
    }

    [Fact]
    public void AFileThroughALinkedFolderIsTheSameFile()
    {
        var real = Folder("real");
        var linked = Path.Combine(_folder, "linked");
        File.WriteAllText(Path.Combine(real, "file"), string.Empty);
        if (TryLink(linked, real))
        {
            Assert.True(RealPaths.IsSameFile(Path.Combine(linked, "file"), Path.Combine(real, "file")));
            Assert.False(RealPaths.IsSameFile(Path.Combine(linked, "other"), Path.Combine(real, "file")));
        }
    }
}
