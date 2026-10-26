using System;
using System.Collections.Generic;
using System.IO;

namespace TT_Lab.Discs;

// A disc's files copied into a folder: every file under it, a link to a file as the file it leads to, links to folders not followed (they
// can lead back up)
internal sealed class FolderDisc : DiscSource
{
    private readonly Dictionary<DiscEntry, string> _paths = new();

    private FolderDisc(string folder) : base(folder)
    {
    }

    public override string Kind => "folder";

    public static new FolderDisc Open(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (!Directory.Exists(full))
        {
            throw new DirectoryNotFoundException($"{folder} isn't a folder");
        }

        var disc = new FolderDisc(full);
        var files = new List<DiscEntry>();
        disc.AddFiles(new DirectoryInfo(full), string.Empty, files);
        disc.SetFiles(files);
        return disc;
    }

    public override Stream Open(DiscEntry file)
    {
        if (!_paths.TryGetValue(file, out var path))
        {
            throw new ArgumentException($"{file.Path} isn't a file of {Location}", nameof(file));
        }

        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
    }

    private void AddFiles(DirectoryInfo directory, string prefix, List<DiscEntry> files)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            var path = prefix + entry.Name;
            if (entry is DirectoryInfo subdirectory)
            {
                if (subdirectory.LinkTarget == null)
                {
                    AddFiles(subdirectory, path + "/", files);
                }

                continue;
            }

            long length;
            if (entry.LinkTarget == null)
            {
                length = ((FileInfo)entry).Length;
            }
            else
            {
                // FileInfo's length is a link's own
                try
                {
                    using var file = File.OpenRead(entry.FullName);
                    length = file.Length;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
            }

            var disc = new DiscEntry(path, length);
            _paths[disc] = entry.FullName;
            files.Add(disc);
        }
    }
}
