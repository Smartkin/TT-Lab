using TT_Lab.Assets;
using TT_Lab.Util;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// A file is written whole or not at all: a chunk's JSON cut short by a crash or a full disk keeps the project from opening. What fails leaves the
// file as it was and nothing next to it, and a journal puts back what it wrote the same way
public sealed class AtomicFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", $"atomic_{Guid.NewGuid():N}");

    public AtomicFileTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void AFileIsReplacedWhole()
    {
        var path = Path.Combine(_folder, "chunk.json");
        File.WriteAllText(path, "before");

        AtomicFile.WriteAllBytes(path, [1, 2, 3]);

        Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    [Fact]
    public void AWriteThatFailsLeavesWhatWasThereAndNothingNextToIt()
    {
        // Nothing can be moved over a folder: the last step fails with the file written
        var folder = Path.Combine(_folder, "chunk.json");
        Directory.CreateDirectory(folder);

        Assert.ThrowsAny<Exception>(() => AtomicFile.WriteAllText(folder, "after", System.Text.Encoding.UTF8));

        Assert.True(Directory.Exists(folder));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void AJournalPutsBackWhatItWroteAndDeletesWhatItMade()
    {
        var written = Path.Combine(_folder, "chunk.json");
        var made = Path.Combine(_folder, "made.json");
        File.WriteAllText(written, "before");
        var journal = new FileJournal();

        journal.WriteText(written, "after", false);
        journal.WriteText(made, "made", false);
        Assert.Equal("after", File.ReadAllText(written));

        journal.Rollback();

        Assert.Equal("before", File.ReadAllText(written));
        Assert.False(File.Exists(made));
        Assert.Equal([written], Directory.GetFiles(_folder));
    }
}
