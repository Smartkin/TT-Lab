using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;

namespace TT_Lab.Converter.Converting;

// The folder the PC files go into. A URI is its path: res://PS2/levels/earth/hub/beach/beach is PS2/levels/earth/hub/beach/beach and an
// extension. Files are written from content made before they're opened, JSON indented with LF endings on every system so two conversions
// compare. A conversion marks the folder as it starts and takes the mark away with manifest.json as its last file: a folder with either is
// one it may write again, one with anything else is refused
internal sealed class OutputFolder(string root)
{
    public const string ManifestFile = "manifest.json";
    public const string IndexFile = "index.json";
    public const string AudioFolder = "Audio";
    public const string VideoFolder = "FMV";
    // The mark of a conversion that didn't end: its files are the converter's, the next one takes them over
    public const string InProgressFile = ".tt-lab-converter";

    private const string UriScheme = "res://";

    public string Root { get; } = Path.GetFullPath(root);

    // Why the folder can't take a conversion, none when it can: a file, or a folder of other files than a conversion's
    public static string? WhyNot(string folder)
    {
        if (File.Exists(folder))
        {
            return $"{folder} is a file, the output is a folder";
        }

        if (!Directory.Exists(folder))
        {
            return null;
        }

        return File.Exists(Path.Combine(folder, InProgressFile)) || HasManifest(folder) || !Directory.EnumerateFileSystemEntries(folder).Any()
            ? null
            : $"{folder} has other files in it: give an empty folder or one a conversion wrote";
    }

    // Other programs' folders have files of the name too
    private static bool HasManifest(string folder)
    {
        var file = Path.Combine(folder, ManifestFile);
        if (!File.Exists(file))
        {
            return false;
        }

        try
        {
            return JObject.Parse(File.ReadAllText(file)) is { } manifest && manifest["Converter"] != null && manifest["Steps"] != null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Why the output can't be where it's asked for, none when it can: inside what it's made of (the input is only read) or around it
    public static string? WhyNotOver(string input, string output)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        if (string.Equals(source, target, comparison) || target.StartsWith(source + Path.DirectorySeparatorChar, comparison))
        {
            return "The output can't be inside the game's files or the project it's made of";
        }

        return source.StartsWith(target + Path.DirectorySeparatorChar, comparison) ? "The output can't be a folder the game's files or the project are in" : null;
    }

    // A conversion starts here: there's no complete output until its manifest is written again
    public void Begin()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, InProgressFile), string.Empty);
        File.Delete(Path.Combine(Root, ManifestFile));
    }

    public void Finish()
    {
        File.Delete(Path.Combine(Root, InProgressFile));
    }

    // Takes out what a conversion before wrote that the steps running now write: the steps left out keep their files
    public void ClearForRun(bool assets, bool music, bool videos)
    {
        foreach (var directory in Directory.GetDirectories(Root))
        {
            var name = Path.GetFileName(directory);
            var owner = name switch
            {
                AudioFolder => music,
                VideoFolder => videos,
                _ => assets
            };
            if (owner)
            {
                Directory.Delete(directory, true);
            }
        }

        if (assets)
        {
            File.Delete(Path.Combine(Root, IndexFile));
        }
    }

    // The file of a URI, relative to the output with '/' between its folders. An empty folder in a URI leads nowhere
    public static string PathOf(LabURI uri, string extension) => $"{FolderPath(uri.ToString())}{extension}";

    public static string FolderPath(string uri)
    {
        var path = uri.StartsWith(UriScheme, StringComparison.Ordinal) ? uri[UriScheme.Length..] : uri;
        return string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries));
    }

    public string FullPath(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public void WriteJson(string relative, JToken json) => WriteText(relative, ToText(json));

    public void WriteText(string relative, string text) => WriteBytes(relative, Encoding.UTF8.GetBytes(text));

    public void WriteBytes(string relative, byte[] bytes)
    {
        var path = FullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public void CopyFile(string source, string relative)
    {
        var path = FullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(source, path, true);
    }

    // Indented, the same bytes on every system
    public static string ToText(JToken json)
    {
        using var text = new StringWriter { NewLine = "\n" };
        using (var writer = new JsonTextWriter(text) { Formatting = Formatting.Indented, Indentation = 2 })
        {
            json.WriteTo(writer);
        }

        return text.ToString() + "\n";
    }

    public IEnumerable<string> FilesIn(string relativeFolder)
    {
        var folder = FullPath(relativeFolder);
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories) : [];
    }
}
