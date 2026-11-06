using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Discs;
using TT_Lab.Project;
using TT_Lab.Tools.Install;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Install;

/// <summary>
/// A release's cache in the ModManager's data folder (<c>releases/&lt;release id&gt;-&lt;fingerprint[..12]&gt;</c>): the disc's files copied,
/// the game's packages unpacked of them, the composed project's build folder, an install's output tree, and the lock its installs hold
/// </summary>
internal sealed record CachedRelease(string Folder, ReleaseRecord Record)
{
    public GamePlatform Platform => Enum.Parse<GamePlatform>(Record.Platform);

    /// <summary>
    /// The disc's files, extracted or copied, read-only: never linked to the player's input
    /// </summary>
    public string DiscFolder => Path.Combine(Folder, "disc");

    /// <summary>
    /// The unpack's destination, its assets folder of the version's game packages
    /// </summary>
    public string RetailRoot => Path.Combine(Folder, "retail");

    /// <summary>
    /// The composed project's own folder: its build, the build cache kept between installs
    /// </summary>
    public string InstallFolder => Path.Combine(Folder, "install");

    /// <summary>
    /// One install's output tree, hard links of the disc's files and the built ones
    /// </summary>
    public string StageFolder => Path.Combine(Folder, "stage");
}

/// <summary>
/// A release's cache as the data folder has it (the settings' list of them): its record and unpack format, none when its record doesn't read,
/// and the bytes it takes
/// </summary>
internal sealed record CachedReleaseInfo(string Folder, ReleaseRecord? Record, int? UnpackFormat, long Bytes);

/// <summary>
/// The releases' caches: the disc's game files and the game's packages unpacked of them, made once per release and made again when TT Lab
/// unpacks the game otherwise (<see cref="RetailUnpack.FormatVersion"/>) or the unpack's files aren't what its manifests list. An install holds
/// its release's lock for as long as it runs (two ModManagers wait for each other)
/// </summary>
internal sealed class RetailCache(string dataFolder)
{
    private const int Format = 1;
    private const string RecordFile = "release.json";
    private const string LockFile = ".lock";

    public string ReleasesFolder { get; } = Path.Combine(dataFolder, "releases");

    public string FolderOf(ReleaseRecord record) => Path.Combine(ReleasesFolder, $"{record.Id}-{record.DiscSha256[..12]}");

    /// <summary>
    /// Whether the data folder has a cache of the release, whatever state it's in
    /// </summary>
    public bool Has(ReleaseRecord record) => File.Exists(Path.Combine(FolderOf(record), RecordFile));

    /// <summary>
    /// Holds the release's cache until disposed, waiting while another install has it
    /// </summary>
    public async Task<IDisposable> LockAsync(ReleaseRecord record, IProgress<InstallProgress>? progress = null, CancellationToken cancel = default)
    {
        var lockFile = Path.Combine(FolderOf(record), LockFile);
        if (FileLock.TryAcquire(lockFile) is { } held)
        {
            return held;
        }

        progress?.Report(new InstallProgress(InstallPhase.Release, $"Waiting for another install using the game's files of {record.Name}"));
        return await FileLock.AcquireAsync(lockFile, Timeout.InfiniteTimeSpan, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// The release's cache, made of the disc when it's missing, of another unpack format or its files aren't the unpack's: the disc's files
    /// copied (or extracted from its image) and the game's packages unpacked of them. Hold its lock (<see cref="LockAsync"/>). A failed unpack
    /// leaves no cache
    /// </summary>
    public CachedRelease Ensure(IDiscSource disc, ReleaseRecord record, ProjectManager manager, IProgress<InstallProgress>? progress = null,
        CancellationToken cancel = default)
    {
        var cached = new CachedRelease(FolderOf(record), record);
        if (WhyNotUsable(cached) is not { } why)
        {
            progress?.Report(new InstallProgress(InstallPhase.Release, $"The game's files of {record.Name} are ready", 1));
            return cached;
        }

        Log.WriteLine($"Preparing the game's files of {record.Name} in {cached.Folder}: {why}");
        foreach (var folder in new[] { cached.DiscFolder, cached.RetailRoot, cached.InstallFolder, cached.StageFolder })
        {
            DeleteFolder(folder);
        }

        File.Delete(Path.Combine(cached.Folder, RecordFile));
        progress?.Report(new InstallProgress(InstallPhase.Release, $"Copying the game's files of {record.Name}", 0));
        disc.ExtractTo(cached.DiscFolder, new InlineProgress<double>(fraction => progress?.Report(new InstallProgress(InstallPhase.Release, $"Copying the game's files of {record.Name}", fraction))),
            cancel);
        MakeReadOnly(cached.DiscFolder);
        try
        {
            progress?.Report(new InstallProgress(InstallPhase.Release, "Unpacking the game's assets"));
            manager.UnpackRetail(new RetailUnpack
            {
                Destination = cached.RetailRoot,
                Versions = [cached.Platform],
                DiscFolders = new Dictionary<GamePlatform, string> { [cached.Platform] = cached.DiscFolder },
                Releases = [record]
            }, new InlineProgress<string>(step => progress?.Report(new InstallProgress(InstallPhase.Release, step))), cancel);
        }
        catch
        {
            DeleteFolder(cached.RetailRoot);
            throw;
        }

        WriteRecord(cached);
        return cached;
    }

    /// <summary>
    /// The caches the data folder has
    /// </summary>
    public IReadOnlyList<CachedReleaseInfo> List()
    {
        if (!Directory.Exists(ReleasesFolder))
        {
            return [];
        }

        return Directory.GetDirectories(ReleasesFolder).Order(StringComparer.Ordinal).Where(folder => File.Exists(Path.Combine(folder, RecordFile))).Select(folder =>
        {
            var (record, format) = ReadRecord(folder);
            return new CachedReleaseInfo(folder, record, format, SizeOf(folder));
        }).ToList();
    }

    /// <summary>
    /// Deletes what a release's cache has, waiting while an install has it. Its folder and lock file stay: deleting a lock file another
    /// process waits on would let it and a third process both hold the lock
    /// </summary>
    public async Task ClearAsync(string folder, CancellationToken cancel = default)
    {
        var full = Path.GetFullPath(folder);
        if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(ReleasesFolder), StringComparison.Ordinal))
        {
            throw new ArgumentException($"{folder} isn't a release's cache of {ReleasesFolder}", nameof(folder));
        }

        using (await FileLock.AcquireAsync(Path.Combine(full, LockFile), Timeout.InfiniteTimeSpan, cancel).ConfigureAwait(false))
        {
            DeleteContents(full);
        }
    }

    /// <summary>
    /// Deletes what a release's cache has for the one holding its lock (<see cref="LockAsync"/>), who gives it up after: there's no second wait
    /// for the lock, and whoever waits on it finds the cache gone instead of finding it and then losing it
    /// </summary>
    public void ClearHeld(ReleaseRecord record) => DeleteContents(FolderOf(record));

    private static void DeleteContents(string folder)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder).Where(entry => Path.GetFileName(entry) != LockFile).ToList())
        {
            if (Directory.Exists(entry))
            {
                DeleteFolder(entry);
            }
            else
            {
                File.Delete(entry);
            }
        }
    }

    /// <summary>
    /// Whether the unpack's files are what its manifests list, by their contents (the quick check every install makes goes by their lengths)
    /// </summary>
    public static async Task<bool> VerifyAsync(CachedRelease release, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        foreach (var package in PackagesOf(release))
        {
            var folder = Path.Combine(release.RetailRoot, "assets", package);
            var differences = await RetailManifest.VerifyAsync(folder, Path.Combine(folder, RetailManifest.FileName), progress, cancel).ConfigureAwait(false);
            if (!differences.IsUnchanged)
            {
                return false;
            }
        }

        return true;
    }

    // Why the cache has to be made again, none when it's whole: its record of the release and this unpack format, the disc's files, and the
    // files of the game's packages each with the length its manifest lists
    private static string? WhyNotUsable(CachedRelease cached)
    {
        var (record, format) = ReadRecord(cached.Folder);
        if (record == null)
        {
            return "there's no cache of the release yet";
        }

        if (!record.Matches(cached.Record))
        {
            return "the cache is of other game files";
        }

        if (format != RetailUnpack.FormatVersion)
        {
            return "this ModManager unpacks the game otherwise";
        }

        if (!Directory.Exists(cached.DiscFolder))
        {
            return "the game's files are missing";
        }

        foreach (var package in PackagesOf(cached))
        {
            var folder = Path.Combine(cached.RetailRoot, "assets", package);
            if (RetailManifest.Read(Path.Combine(folder, RetailManifest.FileName)) is not { } entries)
            {
                return $"the game's package {package} is missing";
            }

            foreach (var (path, entry) in entries)
            {
                var file = new FileInfo(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
                if (!file.Exists || file.Length != entry.Length)
                {
                    return $"{path} of the game's package {package} changed";
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> PackagesOf(CachedRelease release) => [RetailPackages.NameOf(release.Platform, true), RetailPackages.NameOf(release.Platform, false)];

    private static (ReleaseRecord? Record, int? Format) ReadRecord(string folder)
    {
        var file = Path.Combine(folder, RecordFile);
        if (!File.Exists(file))
        {
            return (null, null);
        }

        try
        {
            var json = JObject.Parse(File.ReadAllText(file));
            if ((int?)json["Format"] != Format || json["Record"] is not JObject record)
            {
                return (null, null);
            }

            return (new ReleaseRecord((string)record["Platform"]!, (string)record["Id"]!, (string)record["Name"]!, (string)record["Executable"]!,
                (string)record["ExecutableSha256"]!, (string)record["DiscSha256"]!), (int?)json["Unpack"]);
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidCastException or ArgumentException)
        {
            return (null, null);
        }
    }

    private static void WriteRecord(CachedRelease cached)
    {
        var record = cached.Record;
        var json = new JObject
        {
            ["Format"] = Format,
            ["Record"] = new JObject
            {
                ["Platform"] = record.Platform,
                ["Id"] = record.Id,
                ["Name"] = record.Name,
                ["Executable"] = record.Executable,
                ["ExecutableSha256"] = record.ExecutableSha256,
                ["DiscSha256"] = record.DiscSha256
            },
            ["Unpack"] = RetailUnpack.FormatVersion,
            ["DiscBytes"] = SizeOf(cached.DiscFolder),
            ["RetailBytes"] = SizeOf(cached.RetailRoot)
        };
        File.WriteAllText(Path.Combine(cached.Folder, RecordFile), json.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n");
    }

    // The cache's own copy of the disc is never written: the output tree links its files, and a write through a link would change the cache
    private static void MakeReadOnly(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }
    }

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            ToolFolders.DeleteTree(folder);
        }
    }

    private static long SizeOf(string folder)
    {
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) : 0;
    }
}
