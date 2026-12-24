namespace TT_Lab.Tests.Support;

public static class TestFiles
{
    // Ahead of the clock: a file is recent (AssetFileStamps) however long the test takes
    private static readonly DateTime Tick = DateTime.UtcNow.AddHours(1);

    /// <summary>
    /// Gives the file the write time of every other file given it: Windows keeps write times to its clock's tick (about 16 ms), so files
    /// written one after the other can have the same, which only happens now and then
    /// </summary>
    public static void PutInOneTick(string path) => File.SetLastWriteTimeUtc(path, Tick);

    /// <summary>
    /// The text of a file something else may be writing, empty while there's none. <see cref="File.ReadAllText(string)"/> lets nobody write
    /// meanwhile: on Windows it throws while the file is being written, and what writes it throws while a waiting test reads it
    /// </summary>
    public static string ReadShared(string path)
    {
        if (!File.Exists(path))
        {
            return "";
        }

        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }
}
