using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Project;

/// <summary>
/// What unpacking wrote of each of the game's packages: every file of the package's folder with its length and SHA-256, kept in the folder as
/// gzip JSON (<see cref="FileName"/>). Unpacking a disc again gives the same files, so they tell whether the package is still the disc's
/// </summary>
internal static class RetailManifest
{
    public const string FileName = "retail.manifest";

    // The manifest's own format, RetailUnpack.FormatVersion is what the unpack wrote
    private const int Format = 1;
    private const string TemporaryName = FileName + ".tmp";

    /// <summary>
    /// A file of the package as unpacking wrote it
    /// </summary>
    internal sealed record Entry(long Length, string Sha256);

    /// <summary>
    /// How the package's files differ from what unpacking wrote, each by its path in the package's folder ('/' between the folders)
    /// </summary>
    /// <param name="HasManifest">Whether the package has a manifest to tell, without one nothing is listed</param>
    internal sealed record Differences(bool HasManifest, IReadOnlyList<string> Changed, IReadOnlyList<string> Extra, IReadOnlyList<string> Missing)
    {
        public bool IsUnchanged => HasManifest && Changed.Count == 0 && Extra.Count == 0 && Missing.Count == 0;
    }

    public static string PathOf(IProject project, string package) => Path.Combine(FolderOf(project, package), FileName);

    private static string FolderOf(IProject project, string package) => Path.Combine(project.ProjectPath, "assets", package);

    /// <summary>
    /// Records every file the packages' folders have now, after the last write of an unpack
    /// </summary>
    public static void Write(IProject project, IEnumerable<string> packages)
    {
        foreach (var package in packages)
        {
            var folder = FolderOf(project, package);
            if (!Directory.Exists(folder))
            {
                continue;
            }

            var entries = new ConcurrentDictionary<string, Entry>(StringComparer.Ordinal);
            Parallel.ForEach(FilesOf(folder), file => entries[file.Path] = EntryOf(file.FullPath));
            WriteFile(Path.Combine(folder, FileName), package, entries);
        }
    }

    /// <summary>
    /// The files the package's folder has that differ from what unpacking wrote, are extra or are missing
    /// </summary>
    /// <param name="progress">The share of the files checked</param>
    public static Task<Differences> VerifyAsync(IProject project, string package, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var folder = FolderOf(project, package);
        return VerifyAsync(folder, Path.Combine(folder, FileName), progress, cancel);
    }

    /// <summary>
    /// The files a package's folder has that differ from what a manifest lists (its own, or another unpack's of the package), are extra or
    /// are missing
    /// </summary>
    public static async Task<Differences> VerifyAsync(string folder, string manifest, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var recorded = Read(manifest);
        if (recorded == null)
        {
            return new Differences(false, [], [], []);
        }

        var files = Directory.Exists(folder) ? FilesOf(folder).ToList() : [];
        var changed = new ConcurrentBag<string>();
        var checkedFiles = 0;
        // Read and hashed synchronously on the pool's threads: hashing every file through async reads told an attached debugger of a
        // cross-thread dependency at every step of every file (each a stop of the process netcoredbg answers), and the check of a project's
        // game's files after it opened kept the whole of TT Lab crawling under one for minutes
        var options = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Environment.ProcessorCount };
        await Task.Run(() => Parallel.ForEach(files, options, file =>
        {
            if (recorded.TryGetValue(file.Path, out var entry) && !IsSame(file.FullPath, entry))
            {
                changed.Add(file.Path);
            }

            progress?.Report((double)Interlocked.Increment(ref checkedFiles) / files.Count);
        }), cancel);

        var present = files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        return new Differences(true, Sorted(changed), Sorted(present.Where(path => !recorded.ContainsKey(path))),
            Sorted(recorded.Keys.Where(path => !present.Contains(path))));
    }

    /// <summary>
    /// The files a manifest lists by their paths in the package's folder, null without a manifest or one of another format
    /// </summary>
    public static IReadOnlyDictionary<string, Entry>? Read(string manifest)
    {
        if (!File.Exists(manifest))
        {
            return null;
        }

        try
        {
            using var stream = new GZipStream(File.OpenRead(manifest), CompressionMode.Decompress);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.GetProperty("Format").GetInt32() != Format)
            {
                return null;
            }

            var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var file in root.GetProperty("Files").EnumerateObject())
            {
                entries[file.Name] = new Entry(file.Value[0].GetInt64(), file.Value[1].GetString()!);
            }

            return entries;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or KeyNotFoundException
                                              or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            Log.WriteLine($"{manifest} couldn't be read: {exception.Message}", Log.LogType.Warning);
            return null;
        }
    }

    private static IReadOnlyList<string> Sorted(IEnumerable<string> paths) => paths.Order(StringComparer.Ordinal).ToList();

    // Every file but the manifest, by its path in the package's folder
    private static IEnumerable<(string Path, string FullPath)> FilesOf(string folder)
    {
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'), FullPath: file))
            .Where(file => file.Path is not (FileName or TemporaryName));
    }

    private static Entry EntryOf(string file)
    {
        using var stream = File.OpenRead(file);
        return new Entry(stream.Length, Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant());
    }

    private static bool IsSame(string file, Entry entry)
    {
        using var stream = File.OpenRead(file);
        return stream.Length == entry.Length && Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant() == entry.Sha256;
    }

    // The same bytes for the same files: the paths in ordinal order, no time in the gzip header (.NET writes none). Written next to the
    // manifest first and moved over it
    private static void WriteFile(string manifest, string package, IReadOnlyDictionary<string, Entry> entries)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(manifest)!, TemporaryName);
        using (var stream = new GZipStream(File.Create(temporary), CompressionLevel.Optimal))
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("Format", Format);
            writer.WriteNumber("Unpack", RetailUnpack.FormatVersion);
            writer.WriteString("Package", package);
            writer.WriteStartObject("Files");
            foreach (var (path, entry) in entries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                writer.WriteStartArray(path);
                writer.WriteNumberValue(entry.Length);
                writer.WriteStringValue(entry.Sha256);
                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        File.Move(temporary, manifest, true);
    }
}
