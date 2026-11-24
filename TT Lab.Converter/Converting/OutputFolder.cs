using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Tools.Install;
using TT_Lab.Util;

namespace TT_Lab.Converter.Converting;

// The folder the PC files go into. A URI is its path: res://PS2/levels/earth/hub/beach/beach is PS2/levels/earth/hub/beach/beach and an
// extension. Files are written from content made before they're opened, JSON indented with LF endings on every system so two conversions
// compare. A conversion marks the folder as it starts and takes the mark away with manifest.json as its last file, both with the record of the
// names at the top of the folder it wrote (OutputState): every write comes through Claim, which puts a name in the mark before anything of it is
// made, and only what's recorded is ever taken out. A folder with a record is one a conversion may write again, one with anything else is refused
internal sealed class OutputFolder(string root)
{
    public const string ManifestFile = "manifest.json";
    public const string IndexFile = "index.json";
    public const string AudioFolder = "Audio";
    public const string VideoFolder = "FMV";
    // The mark of a conversion that didn't end: its files are the converter's, the next one takes them over
    public const string InProgressFile = ".tt-lab-converter";

    private const string ReplacingFile = ".tt-lab-converter.tmp";
    private const string UriScheme = "res://";

    private readonly object _markLock = new();
    private readonly ConcurrentDictionary<string, byte> _claimed = new(StringComparer.Ordinal);
    private OutputState _state = new();

    public string Root { get; } = Path.GetFullPath(root);

    // Why the folder can't take a conversion running these steps, none when it can: a file, a folder of other files than a conversion's or whose
    // record can't be trusted, or a conversion that didn't finish what's left out
    public static string? WhyNot(string folder, IReadOnlyCollection<string>? running = null)
    {
        if (File.Exists(folder))
        {
            return $"{folder} is a file, the output is a folder";
        }

        if (!Directory.Exists(folder))
        {
            return null;
        }

        try
        {
            if (OutputState.Read(folder) is { } state)
            {
                return running == null ? null : state.WhyNotLeaveOut(running);
            }
        }
        catch (ConvertException exception)
        {
            return exception.Message;
        }

        return Directory.EnumerateFileSystemEntries(folder).All(entry => Path.GetFileName(entry) == ReplacingFile)
            ? null
            : $"{folder} has other files in it: give an empty folder or one a conversion wrote";
    }

    // Why the output can't be where it's asked for, none when it can: inside what it's made of (the input is only read) or around it, wherever
    // links lead them
    public static string? WhyNotOver(string input, string output)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var source = Path.TrimEndingDirectorySeparator(RealPaths.Of(input));
        var target = Path.TrimEndingDirectorySeparator(RealPaths.Of(output));
        if (string.Equals(source, target, comparison) || target.StartsWith(source + Path.DirectorySeparatorChar, comparison))
        {
            return "The output can't be inside the game's files or the project it's made of";
        }

        return source.StartsWith(target + Path.DirectorySeparatorChar, comparison) ? "The output can't be a folder the game's files or the project are in" : null;
    }

    // What a package can't be called: it would share a step's folder, or be a file of the conversion's
    public static bool IsReserved(string name)
    {
        return new[] { AudioFolder, VideoFolder, ManifestFile, IndexFile, InProgressFile, ReplacingFile }.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    // One name in a folder, not a way to somewhere else. Windows takes the dots and spaces off the end of a name
    public static bool IsPlainName(string name)
    {
        return name.TrimEnd('.', ' ').Length > 0 && name.IndexOfAny(['/', '\\', '\0']) < 0 && !Path.IsPathRooted(name);
    }

    // What a cancelled conversion leaves: nothing's touched until it starts on the folder
    public static string AfterCancelling(string folder)
    {
        return File.Exists(Path.Combine(folder, ManifestFile)) || !File.Exists(Path.Combine(folder, InProgressFile))
            ? "Cancelled, the folder is as it was"
            : "Cancelled: the folder has no manifest, it isn't a complete conversion";
    }

    // A conversion starts here: there's no complete output until its manifest is written again
    public void Begin(OutputState state)
    {
        lock (_markLock)
        {
            _state = state;
            _claimed.Clear();
            foreach (var name in state.Folders)
            {
                _claimed[name] = 0;
            }

            WriteMark();
        }

        File.Delete(Path.Combine(Root, ManifestFile));
    }

    public void Finish(OutputState state)
    {
        ReplaceFile(ManifestFile, ToText((state with { Folders = Claimed() }).ToJson()));
        File.Delete(Path.Combine(Root, InProgressFile));
    }

    // Takes out what's recorded of the steps running: the steps left out keep their files, and what isn't recorded isn't a conversion's. Stopped
    // halfway the mark still has what's left to take out
    public void ClearForRun(IReadOnlyCollection<string> running)
    {
        foreach (var name in _claimed.Keys.Where(name => running.Contains(OutputState.StepOf(name))).ToList())
        {
            Delete(Path.Combine(Root, name));
            _claimed.TryRemove(name, out _);
        }

        lock (_markLock)
        {
            WriteMark();
        }
    }

    // A link goes itself: what it leads to was never written here
    private static void Delete(string path)
    {
        var entry = new FileInfo(path);
        if (entry.LinkTarget != null)
        {
            if (OperatingSystem.IsWindows() && entry.Attributes.HasFlag(FileAttributes.Directory))
            {
                Directory.Delete(path);
            }
            else
            {
                File.Delete(path);
            }
        }
        else if (Directory.Exists(path))
        {
            ToolFolders.DeleteTree(path);
        }
        else
        {
            File.Delete(path);
        }
    }

    private IReadOnlyList<string> Claimed(string? adding = null)
    {
        return (adding == null ? _claimed.Keys : _claimed.Keys.Append(adding)).Order(StringComparer.Ordinal).ToList();
    }

    private void WriteMark(string? adding = null)
    {
        ReplaceFile(InProgressFile, ToText((_state with { Folders = Claimed(adding) }).ToJson(true)));
    }

    // Written next to it and moved over it, so it's never half written. One at a time: the mark's under its lock, the manifest comes after every write
    private void ReplaceFile(string name, string text)
    {
        Directory.CreateDirectory(Root);
        var replacing = Path.Combine(Root, ReplacingFile);
        File.WriteAllBytes(replacing, Encoding.UTF8.GetBytes(text));
        File.Move(replacing, Path.Combine(Root, name), true);
    }

    // Every write comes here first, on many threads at once: a name is in the mark before anything of it is made. Something of the name that's
    // there and no conversion's would be the next run's to delete once it's recorded
    private void Claim(string relative)
    {
        var separator = relative.IndexOf('/');
        var name = separator < 0 ? relative : relative[..separator];
        if (_claimed.ContainsKey(name) || name == ManifestFile)
        {
            return;
        }

        lock (_markLock)
        {
            if (_claimed.ContainsKey(name))
            {
                return;
            }

            if (Path.Exists(Path.Combine(Root, name)))
            {
                throw new IOException($"{name} is in the folder and no conversion wrote it: move it away or give another folder");
            }

            WriteMark(name);
            _claimed[name] = 0;
        }
    }

    // The file of a URI, relative to the output with '/' between its folders. An empty folder in a URI leads nowhere, and nothing leads out of the folder
    public static string PathOf(LabURI uri, string extension) => $"{FolderPath(uri.ToString())}{extension}";

    public static string FolderPath(string uri)
    {
        var path = uri.StartsWith(UriScheme, StringComparison.Ordinal) ? uri[UriScheme.Length..] : uri;
        var folders = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return folders.All(IsPlainName) ? string.Join('/', folders) : throw new ConvertException($"{uri} leads out of the output folder");
    }

    public string FullPath(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public void WriteJson(string relative, JToken json) => WriteText(relative, ToText(json));

    public void WriteText(string relative, string text) => WriteBytes(relative, Encoding.UTF8.GetBytes(text));

    public void WriteBytes(string relative, byte[] bytes) => File.WriteAllBytes(PathToWrite(relative), bytes);

    public void CopyFile(string source, string relative) => File.Copy(source, PathToWrite(relative), true);

    // For content too big to make whole first, what it's made of read by then. What fails partway leaves no part of the file
    public void WriteStream(string relative, Action<Stream> write)
    {
        var path = PathToWrite(relative);
        var stream = File.Create(path);
        try
        {
            using (stream)
            {
                write(stream);
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    // Where a file goes, its folders made
    public string PathToWrite(string relative)
    {
        Claim(relative);
        var path = FullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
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
}
