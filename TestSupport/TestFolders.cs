using TT_Lab.Util;

namespace TT_Lab.Tests.Support;

/// <summary>
/// A folder's files by their paths from it, each with its SHA-256: what a test compares to tell nothing in the folder was written
/// </summary>
public static class TestFolders
{
    public static SortedDictionary<string, string> Files(string folder)
    {
        return new SortedDictionary<string, string>(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(folder, file), FileListing.Sha256OfFile), StringComparer.Ordinal);
    }
}
