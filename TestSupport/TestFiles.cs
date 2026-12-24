namespace TT_Lab.Tests.Support;

public static class TestFiles
{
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
