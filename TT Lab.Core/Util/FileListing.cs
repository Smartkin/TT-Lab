using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TT_Lab.Util;

// What a set of files is, in one hash: a line of each file's path, length and SHA-256 (lowercase hex) separated by tabs, the lines in the
// ordinal order of the paths, and the SHA-256 of that text (UTF-8). Whoever lists the files decides their paths (a disc's in upper case,
// separated by '/'), the listing only refuses what would make two listings read alike
internal static class FileListing
{
    public static string Sha256(IEnumerable<(string Path, long Length, string Sha256)> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var line in Lines(files))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(line));
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    public static string Text(IEnumerable<(string Path, long Length, string Sha256)> files)
    {
        return string.Concat(Lines(files));
    }

    public static string Sha256Of(Stream stream)
    {
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static string Sha256OfFile(string path)
    {
        using var file = File.OpenRead(path);
        return Sha256Of(file);
    }

    // Every file under the folder, its path from the folder separated by '/'. A link to a file is listed as the file it leads to, a link to a
    // folder isn't followed (it can lead back up) and a link leading nowhere isn't a file
    public static List<(string Path, long Length, string Sha256)> OfFolder(string folder)
    {
        var files = new List<(string Path, long Length, string Sha256)>();
        AddFiles(new DirectoryInfo(folder), "", files);
        return files;
    }

    private static void AddFiles(DirectoryInfo directory, string prefix, List<(string Path, long Length, string Sha256)> files)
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

            FileStream file;
            try
            {
                file = File.OpenRead(entry.FullName);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && entry.LinkTarget != null)
            {
                // Leading nowhere, round in a loop or to a folder
                continue;
            }

            using (file)
            {
                files.Add((path, file.Length, Sha256Of(file)));
            }
        }
    }

    private static IEnumerable<string> Lines(IEnumerable<(string Path, long Length, string Sha256)> files)
    {
        var listed = files.Select(Checked).OrderBy(file => file.Path, StringComparer.Ordinal).ToList();
        for (var i = 1; i < listed.Count; i++)
        {
            if (string.Equals(listed[i].Path, listed[i - 1].Path, StringComparison.Ordinal))
            {
                throw new ArgumentException($"{listed[i].Path} is listed twice", nameof(files));
            }
        }

        return listed.Select(file => $"{file.Path}\t{file.Length.ToString(CultureInfo.InvariantCulture)}\t{file.Sha256}\n");
    }

    private static (string Path, long Length, string Sha256) Checked((string Path, long Length, string Sha256) file)
    {
        if (string.IsNullOrEmpty(file.Path) || file.Path.IndexOfAny(['\t', '\n']) >= 0)
        {
            throw new ArgumentException($"'{file.Path}' can't be a path of a listing: it's empty or has a tab or a line break", "files");
        }

        if (file.Length < 0)
        {
            throw new ArgumentException($"{file.Path} has a negative length", "files");
        }

        if (file.Sha256 is not { Length: 64 } || !file.Sha256.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException($"{file.Path}'s SHA-256 isn't 64 hex digits: '{file.Sha256}'", "files");
        }

        return (file.Path, file.Length, file.Sha256.ToLowerInvariant());
    }
}
