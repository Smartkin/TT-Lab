using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Project;
using TT_Lab.Util;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// The game's assets TT Lab changed in place while the project was in legacy mode (<see cref="IProject.LegacyMode"/>), written over or
/// deleted: what switching legacy mode off turns into overrides or puts back. Kept in the project's <c>legacy.json</c>
/// (<c>{"Written": [URIs]}</c>), written once the recording stops for a moment and when the process ends
/// </summary>
/// <remarks>
/// An asset is recorded once its files are other bytes than before a write, so saving what's unchanged (a chunk saving all its instances)
/// records nothing. Unpacking the game writes its packages without being recorded (<see cref="RetailWrites"/>)
/// </remarks>
internal static class LegacyWrites
{
    public const string FileName = "legacy.json";

    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly object Lock = new();
    // By the project's folder, what got recorded on the way
    private static readonly Dictionary<string, Recorded> Projects = new(AssetFileStamps.PathComparer);
    private static readonly Timer Writer = new(_ => Flush());
    // The files the watches on the flow look at, what writes them within a watch (a model's file written by its asset's save) is part of it
    private static readonly AsyncLocal<ImmutableHashSet<string>?> Watching = new();

    static LegacyWrites()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
    }

    private sealed class Recorded(HashSet<string> written)
    {
        public HashSet<string> Written { get; } = written;
        public bool Changed { get; set; }
    }

    public static string PathOf(IProject project) => Path.Combine(FolderOf(project), FileName);

    private static string FolderOf(IProject project) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(project.ProjectPath));

    /// <summary>
    /// Records an asset of the game's packages the open project wrote in place
    /// </summary>
    public static void Record(LabURI asset)
    {
        if (ProjectContext.Current is { } project)
        {
            Record(project, asset);
        }
    }

    internal static void Record(IProject project, LabURI asset)
    {
        lock (Lock)
        {
            var recorded = RecordedOf(project);
            if (!recorded.Written.Add(asset.ToString()))
            {
                return;
            }

            recorded.Changed = true;
            Writer.Change(Delay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Records the game's asset whose file another program wrote in place while the project is in legacy mode (the project's watcher)
    /// </summary>
    internal static void RecordPath(IProject project, string path)
    {
        if (project.LegacyMode && WriteGuard.AssetAt(project, path) is { } asset && PackageAccess.IsLayered(asset))
        {
            Record(project, asset.URI);
        }
    }

    /// <summary>
    /// What the project wrote in place of the game's assets, recorded so far
    /// </summary>
    public static IReadOnlyList<LabURI> Of(IProject project)
    {
        lock (Lock)
        {
            return RecordedOf(project).Written.Order(StringComparer.Ordinal).Select(uri => new LabURI(uri)).ToList();
        }
    }

    /// <summary>
    /// Forgets what the project wrote in place and deletes its file, once its changes are overrides or put back
    /// </summary>
    internal static void Clear(IProject project)
    {
        lock (Lock)
        {
            Projects.Remove(FolderOf(project));
            File.Delete(PathOf(project));
        }
    }

    /// <summary>
    /// Forgets what's recorded of the project of the folder, read from its file again when it's asked about: switching legacy mode off
    /// changed the file past the recording
    /// </summary>
    internal static void Forget(string projectFolder)
    {
        lock (Lock)
        {
            Projects.Remove(Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectFolder)));
        }
    }

    /// <summary>
    /// Writes what's recorded and not written yet
    /// </summary>
    public static void Flush()
    {
        lock (Lock)
        {
            foreach (var (folder, recorded) in Projects.Where(project => project.Value.Changed).ToList())
            {
                try
                {
                    Write(folder, recorded.Written);
                    recorded.Changed = false;
                }
                catch (DirectoryNotFoundException)
                {
                    // The project's folder went (a test's, a project deleted meanwhile)
                    Projects.Remove(folder);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Log.WriteLine($"What legacy mode wrote of the game's assets couldn't be kept in {Path.Combine(folder, FileName)}: {exception.Message}",
                        Log.LogType.Warning);
                }
            }
        }
    }

    /// <summary>
    /// Records an asset of the game's packages that's written in place whose element of a chunk's file changed: the file is every asset's of
    /// the chunk, and it's written once for all of them. Nothing while it's no write to record
    /// </summary>
    internal static void RecordSave(IAsset asset)
    {
        if (!RetailWrites.AreAllowed && ProjectContext.Current is { LegacyMode: true } project && PackageAccess.IsLayered(asset))
        {
            Record(project, asset.URI);
        }
    }

    /// <summary>
    /// Watches the files of an asset of the game's packages the open project writes in place, recording the asset once it's disposed when
    /// they changed: none when the write isn't one to record (another package's asset, not in legacy mode, unpacking) or the asset is
    /// recorded already
    /// </summary>
    internal static IDisposable? Watch(IAsset asset, params string[] files)
    {
        if (RetailWrites.AreAllowed || ProjectContext.Current is not { LegacyMode: true } project || !PackageAccess.IsLayered(asset))
        {
            return null;
        }

        lock (Lock)
        {
            if (RecordedOf(project).Written.Contains(asset.URI.ToString()))
            {
                return null;
            }
        }

        var previous = Watching.Value;
        Watching.Value = (previous ?? ImmutableHashSet.Create<string>(AssetFileStamps.PathComparer)).Union(files.Select(Path.GetFullPath));
        return new Watched(project, asset.URI, files, files.Select(Fingerprint).ToArray(), previous);
    }

    /// <summary>
    /// Whether a watch on the flow looks at the file already
    /// </summary>
    internal static bool IsWatched(string path) => Watching.Value?.Contains(Path.GetFullPath(path)) == true;

    private sealed class Watched(IProject project, LabURI asset, string[] files, string?[] before, ImmutableHashSet<string>? watching) : IDisposable
    {
        public void Dispose()
        {
            Watching.Value = watching;
            if (files.Select(Fingerprint).Where((after, i) => after != before[i]).Any())
            {
                Record(project, asset);
            }
        }
    }

    // A file's length and SHA-256, none when it isn't there
    private static string? Fingerprint(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return $"{stream.Length}:{FileListing.Sha256Of(stream)}";
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    // Read from the project's file the first time it's asked about
    private static Recorded RecordedOf(IProject project)
    {
        var folder = FolderOf(project);
        if (!Projects.TryGetValue(folder, out var recorded))
        {
            recorded = new Recorded(Read(Path.Combine(folder, FileName)));
            Projects[folder] = recorded;
        }

        return recorded;
    }

    private static HashSet<string> Read(string path)
    {
        var written = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return written;
        }

        try
        {
            if (JObject.Parse(File.ReadAllText(path, Utf8))["Written"] is JArray list)
            {
                written.UnionWith(list.OfType<JValue>().Select(uri => uri.Value).OfType<string>());
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{path} couldn't be read, what legacy mode wrote of the game's assets before is recorded anew: {exception.Message}", Log.LogType.Warning);
        }

        return written;
    }

    private static void Write(string folder, IEnumerable<string> written)
    {
        var path = Path.Combine(folder, FileName);
        var json = new JObject { ["Written"] = new JArray(written.Order(StringComparer.Ordinal)) };
        var temporary = $"{path}.tmp";
        File.WriteAllText(temporary, json.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n", Utf8);
        File.Move(temporary, path, true);
    }
}
