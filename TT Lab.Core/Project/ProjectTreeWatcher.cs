using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;


namespace TT_Lab.Project;

/// <summary>
/// Tells the project manager when asset files or folders of the project got made, deleted or renamed outside TT Lab, so the tree
/// follows the file system, and when assets' data files got written (a script saved by a text editor, a model Blender exported over its
/// file; exporters often write elsewhere and rename over the file, which counts too), so open editors follow them. The folders the tree
/// shows are watched with everything in them (assets and disc, each a watcher for both kinds of change: starting one on a folder takes its
/// time and a watch per folder), the project's own folder without what's in its other folders: the engine sources' split writes ten thousand
/// files and a build tens of thousands, which ran over a whole project's watcher's buffer and synced the tree for nothing
/// </summary>
internal sealed class ProjectTreeWatcher : IDisposable
{
    // Files come in bursts (a copied folder, a build), the tree gets synced once they stop
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(500);

    private const string AssetsDirectory = "assets";

    private readonly FileSystemWatcher _rootWatcher;
    // The shown folders' watchers by their names, made again when the folder is made, renamed or deleted
    private readonly Dictionary<string, FileSystemWatcher> _folderWatchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _watchersLock = new();
    private bool _disposed;
    private readonly Subject<bool> _changes = new();
    private readonly IDisposable _subscription;
    private readonly string _root;
    private readonly Func<string, bool>? _isDataFile;
    private readonly HashSet<string> _written = [];
    private readonly Subject<bool> _writes = new();
    private readonly IDisposable _writesSubscription;

    /// <param name="projectPath">The project's folder</param>
    /// <param name="sync">What's run once changes of what the tree shows stop</param>
    /// <param name="dataWritten">What's told of the data files written once their writes stop</param>
    /// <param name="isDataFile">What says a JSON file keeps assets' data: a chunk's</param>
    public ProjectTreeWatcher(string projectPath, Action sync, Action<IReadOnlyCollection<string>>? dataWritten = null, Func<string, bool>? isDataFile = null)
    {
        _root = Path.GetFullPath(projectPath);
        _isDataFile = isDataFile;
        _rootWatcher = new FileSystemWatcher(_root)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
        };
        _rootWatcher.Created += OnRootChanged;
        _rootWatcher.Deleted += OnRootChanged;
        _rootWatcher.Renamed += OnRootChanged;
        _rootWatcher.Error += OnError;
        _subscription = _changes.Throttle(SettleTime, TaskPoolScheduler.Default)
            .Subscribe(_ => MainThread.Current.Post(() =>
            {
                try
                {
                    sync();
                }
                catch (Exception ex)
                {
                    Log.WriteLine($"Couldn't sync the project tree with the file system: {ex.Message}", Log.LogType.Warning);
                }
            }, background: true));
        _writesSubscription = _writes.Throttle(SettleTime, TaskPoolScheduler.Default)
            .Subscribe(_ =>
            {
                List<string> paths;
                lock (_written)
                {
                    paths = _written.ToList();
                    _written.Clear();
                }

                MainThread.Current.Post(() =>
                {
                    try
                    {
                        dataWritten?.Invoke(paths);
                    }
                    catch (Exception ex)
                    {
                        Log.WriteLine($"Couldn't reload what changed outside TT Lab: {ex.Message}", Log.LogType.Warning);
                    }
                }, background: true);
            });
        _rootWatcher.EnableRaisingEvents = true;
        foreach (var name in Directory.EnumerateDirectories(_root).Select(Path.GetFileName).OfType<string>().Where(IsShownFolder))
        {
            Watch(name);
        }
    }

    // A shown folder of the project with everything in it, watched anew: none while it isn't there
    private void Watch(string name)
    {
        lock (_watchersLock)
        {
            if (_disposed)
            {
                return;
            }

            if (_folderWatchers.Remove(name, out var old))
            {
                old.EnableRaisingEvents = false;
                old.Dispose();
            }

            var folder = Path.Combine(_root, name);
            if (!Directory.Exists(folder))
            {
                return;
            }

            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += OnChanged;
            watcher.Deleted += OnChanged;
            watcher.Renamed += OnRenamed;
            watcher.Changed += OnWritten;
            watcher.Error += OnError;
            try
            {
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // Gone again meanwhile: its making or renaming tells the root's watcher
                watcher.Dispose();
                return;
            }

            _folderWatchers[name] = watcher;
        }
    }

    // assets or disc made, deleted or renamed: their watchers made again and the tree synced; the project's other folders and files aren't
    // the tree's
    private void OnRootChanged(object sender, FileSystemEventArgs e)
    {
        var names = e is RenamedEventArgs renamed ? new[] { e.Name, renamed.OldName } : [e.Name];
        foreach (var name in names.OfType<string>().Where(IsShownFolder))
        {
            Watch(name);
            _changes.OnNext(true);
        }
    }

    private static bool IsShownFolder(string name) =>
        Array.Exists(ProjectManager.ShownRootDirectories, shown => string.Equals(shown, name, StringComparison.OrdinalIgnoreCase));

    private void OnError(object sender, ErrorEventArgs e)
    {
        Log.WriteLine($"The project folder watcher lost changes: {e.GetException().Message}", Log.LogType.Debug);
        _changes.OnNext(true);
    }

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (Matters(e.FullPath))
        {
            _changes.OnNext(true);
        }

        // An override deleted outside TT Lab is a change of its asset too, it's read without it
        if (e.ChangeType == WatcherChangeTypes.Created || e.ChangeType == WatcherChangeTypes.Deleted && e.FullPath.EndsWith(OverrideFile.Extension, StringComparison.OrdinalIgnoreCase))
        {
            OnWritten(sender, e);
        }
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (Matters(e.FullPath) || Matters(e.OldFullPath))
        {
            _changes.OnNext(true);
        }

        OnWritten(sender, e);
    }

    private void OnWritten(object sender, FileSystemEventArgs e)
    {
        if (!IsAssetData(e.FullPath))
        {
            return;
        }

        lock (_written)
        {
            _written.Add(e.FullPath);
        }

        _writes.OnNext(true);
    }

    // Data files in the assets folder, which builds never write to: the kinds assets keep their data in and the project's overrides
    private bool IsAssetData(string fullPath)
    {
        var relative = Path.GetRelativePath(_root, fullPath);
        var first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return string.Equals(first, AssetsDirectory, StringComparison.OrdinalIgnoreCase) && (AssetFileKinds.IsDataFile(fullPath) || _isDataFile?.Invoke(fullPath) == true);
    }

    // The files the tree shows: asset files and the disc's music archives and videos
    private static readonly string[] ShownExtensions = [".json", ".mh", ".mb", ".pss"];

    // Shown files and directories in the folders the tree shows: builds write plenty under build, and a repository's .git changes with
    // every commit, its objects' files without an extension. A deleted path can't be told from a file any more, so anything without an
    // extension counts as a directory
    private bool Matters(string fullPath)
    {
        var relative = Path.GetRelativePath(_root, fullPath);
        var first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        if (!Array.Exists(ProjectManager.ShownRootDirectories, shown => string.Equals(shown, first, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var extension = Path.GetExtension(fullPath);
        return extension.Length == 0 || Array.Exists(ShownExtensions, shown => shown.Equals(extension, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        lock (_watchersLock)
        {
            _disposed = true;
            _rootWatcher.EnableRaisingEvents = false;
            _rootWatcher.Dispose();
            foreach (var watcher in _folderWatchers.Values)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }

            _folderWatchers.Clear();
        }

        _subscription.Dispose();
        _changes.Dispose();
        _writesSubscription.Dispose();
        _writes.Dispose();
    }
}
