using System;
using System.Collections.Generic;
using System.IO;

namespace TT_Lab.Util;

/// <summary>
/// Reads the files embedded in TT Lab's core (boat guy) by their path in the project, and finds the files kept next to its executable
/// </summary>
internal static class ManifestResourceLoader
{
    private static readonly EmbeddedFiles Files = new(typeof(ManifestResourceLoader).Assembly);

    public static Stream Open(string path) => Files.Open(path);

    public static string LoadTextFile(string path) => Files.LoadTextFile(path);

    public static IEnumerable<string> GetFilesIn(string directory) => Files.GetFilesIn(directory);

    public static string GetPathInExe(string pathToFile) => Path.Combine(AppContext.BaseDirectory, pathToFile);
}
