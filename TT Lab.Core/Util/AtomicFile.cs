using System;
using System.IO;
using System.Text;

namespace TT_Lab.Util;

/// <summary>
/// Files written whole or not at all: to a file next to the target, then moved over it. A crash or a full disk on the way leaves the target as
/// it was, a chunk's JSON or an override cut short keeps the project from opening
/// </summary>
internal static class AtomicFile
{
    /// <summary>
    /// Told of every file written, by its path: tests count the writes of a file
    /// </summary>
    internal static Action<string>? Written { get; set; }

    public static void WriteAllBytes(string path, byte[] bytes) => Write(path, temporary => File.WriteAllBytes(temporary, bytes));

    public static void WriteAllText(string path, string text, Encoding encoding) => Write(path, temporary => File.WriteAllText(temporary, text, encoding));

    private static void Write(string path, Action<string> write)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            write(temporary);
            File.Move(temporary, path, true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }

        Written?.Invoke(path);
    }

    // What's thrown is why the write failed, not that what it left couldn't go
    private static void TryDelete(string temporary)
    {
        try
        {
            File.Delete(temporary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"Couldn't delete {temporary}: {exception.Message}", Log.LogType.Warning);
        }
    }
}
