using System.Collections.Generic;
using System.IO;
using Avalonia.Media.Imaging;

namespace TT_Lab.Util;

/// <summary>
/// Reads the files embedded in TT Lab (shaders, icons, pictures) by their path in the project, the core's (boat guy) where TT Lab has none
/// </summary>
internal static class LabResources
{
    private static readonly EmbeddedFiles Files = new(typeof(LabResources).Assembly);

    public static Stream Open(string path) => Files.Contains(path) ? Files.Open(path) : ManifestResourceLoader.Open(path);

    public static string LoadTextFile(string path) => Files.Contains(path) ? Files.LoadTextFile(path) : ManifestResourceLoader.LoadTextFile(path);

    public static IEnumerable<string> GetFilesIn(string directory) => Files.GetFilesIn(directory);

    public static Bitmap LoadBitmap(string path)
    {
        using var stream = Open(path);
        return new Bitmap(stream);
    }
}
