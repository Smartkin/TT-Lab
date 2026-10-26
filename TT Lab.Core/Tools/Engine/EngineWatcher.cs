using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace TT_Lab.Tools.Engine;

// What changed in a project's engine sources: what the builds compile and the split reads, or the engine's AgentLab additions
[Flags]
internal enum EngineChanges
{
    None = 0,
    Sources = 1,
    AgentLab = 2
}

// Watches a project's engine sources for what Play's development build and the engine's AgentLab definitions read (the decomp design's 4.2):
// engine/src and engine/include with everything in them, agentlab.json and the split's, configure.py's and the link's inputs at the folder's
// root and in tools/, never build/ or asm/, where the split and the builds write tens of thousands of files. The project's folder is watched without its
// subfolders for the engine folder made (Add Engine Sources moves it into place), taken away or renamed, which counts as both changing. What
// changed is told once the changes stop for the settle time, on a thread of the pool
internal sealed class EngineWatcher : IDisposable
{
    public static readonly TimeSpan DefaultSettle = TimeSpan.FromSeconds(1);

    // What the split (EngineStamps.SplitStamp), configure.py (ConfigureStamp) and the link read at the folder's root and in tools/: ninja links
    // again for the retired functions, the fragments and the SDK's list (make_ld.py's inputs) and ps2_crc.py
    private static readonly HashSet<string> RootInputs = new(StringComparer.Ordinal)
    {
        "symbol_addrs.txt", "splat.yaml", "configure.py", "requirements.txt", "retired.txt", "fragments.txt", "ps2sdk.txt"
    };
    private static readonly HashSet<string> ToolInputs = new(StringComparer.Ordinal)
    {
        "split.py", "make_splat.py", "fix_asm.py", "local_config.py", "toolchain_dlls.py", "build.py", "make_ld.py", "ps2_crc.py"
    };

    private readonly string _projectPath;
    private readonly EngineChanges _watched;
    private readonly TimeSpan _settle;
    private readonly object _lock = new();
    private readonly FileSystemWatcher _projectWatcher;
    private readonly List<FileSystemWatcher> _engineWatchers = [];
    private readonly Timer _timer;
    private EngineChanges _pending;
    private bool _disposed;

    public EngineWatcher(string projectPath, EngineChanges watched, TimeSpan? settle = null)
    {
        _projectPath = Path.GetFullPath(projectPath);
        _watched = watched;
        _settle = settle ?? DefaultSettle;
        _timer = new Timer(_ => Tell());
        _projectWatcher = new FileSystemWatcher(_projectPath)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.DirectoryName
        };
        _projectWatcher.Created += OnProjectEntry;
        _projectWatcher.Deleted += OnProjectEntry;
        _projectWatcher.Renamed += OnProjectRenamed;
        _projectWatcher.Error += (_, _) => FolderChanged();
        _projectWatcher.EnableRaisingEvents = true;
        lock (_lock)
        {
            WatchEngineFolder();
        }
    }

    public string EnginePath => Path.Combine(_projectPath, EngineFolder.FolderName);

    // Raised with what changed, the kinds this watcher watches
    public event Action<EngineChanges>? Changed;

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _projectWatcher.Dispose();
            StopWatchingEngineFolder();
        }

        _timer.Dispose();
    }

    // What a path under the engine folder (relative, either separator) changes of what's watched: sources under src/ and include/ but the
    // editors' own files, the split's and configure's inputs, agentlab.json
    internal static EngineChanges ChangeOf(string relativePath)
    {
        var parts = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return EngineChanges.None;
        }

        var name = parts[^1];
        if (parts.Length == 1)
        {
            if (name == EngineFolder.AgentLabFile)
            {
                return EngineChanges.AgentLab;
            }

            return RootInputs.Contains(name) ? EngineChanges.Sources : EngineChanges.None;
        }

        switch (parts[0])
        {
            case "tools":
                return parts.Length == 2 && ToolInputs.Contains(name) ? EngineChanges.Sources : EngineChanges.None;
            case "src":
            case "include":
                return IsEditorsOwn(name) ? EngineChanges.None : EngineChanges.Sources;
            default:
                return EngineChanges.None;
        }
    }

    // Swap files, backups and the temporary files editors save through (vim's 4913 test file among them), which no build reads
    private static bool IsEditorsOwn(string name)
    {
        return name.StartsWith('.') || name.StartsWith('#') || name.EndsWith('~') || name.EndsWith(".swp", StringComparison.Ordinal) ||
               name.EndsWith(".swo", StringComparison.Ordinal) || name.EndsWith(".swx", StringComparison.Ordinal) ||
               name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.All(char.IsAsciiDigit);
    }

    private bool IsEngineFolderName(string? name)
    {
        return name != null && string.Equals(name, EngineFolder.FolderName, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private void OnProjectEntry(object sender, FileSystemEventArgs e)
    {
        if (IsEngineFolderName(e.Name))
        {
            FolderChanged();
        }
    }

    private void OnProjectRenamed(object sender, RenamedEventArgs e)
    {
        if (IsEngineFolderName(e.Name) || IsEngineFolderName(e.OldName))
        {
            FolderChanged();
        }
    }

    // The engine folder came, went or the watcher lost track: watched again as it is now, and everything counts as changed
    private void FolderChanged()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            StopWatchingEngineFolder();
            WatchEngineFolder();
        }

        Note(EngineChanges.Sources | EngineChanges.AgentLab);
    }

    private void WatchEngineFolder()
    {
        var engine = EnginePath;
        if (!Directory.Exists(engine))
        {
            return;
        }

        Watch(engine, false);
        if (_watched.HasFlag(EngineChanges.Sources))
        {
            Watch(Path.Combine(engine, "tools"), false);
            Watch(Path.Combine(engine, "src"), true);
            Watch(Path.Combine(engine, "include"), true);
        }
    }

    private void Watch(string folder, bool withSubfolders)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = withSubfolders,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += OnEngineEntry;
            watcher.Changed += OnEngineEntry;
            watcher.Deleted += OnEngineEntry;
            watcher.Renamed += OnEngineRenamed;
            watcher.Error += (_, _) => Note(EngineChanges.Sources | EngineChanges.AgentLab);
            watcher.EnableRaisingEvents = true;
            _engineWatchers.Add(watcher);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{folder} can't be watched for changes of the engine's sources: {exception.Message}", Log.LogType.Warning);
        }
    }

    private void StopWatchingEngineFolder()
    {
        foreach (var watcher in _engineWatchers)
        {
            watcher.Dispose();
        }

        _engineWatchers.Clear();
    }

    private void OnEngineEntry(object sender, FileSystemEventArgs e)
    {
        Note(ChangeOf(Path.GetRelativePath(EnginePath, e.FullPath)));
    }

    private void OnEngineRenamed(object sender, RenamedEventArgs e)
    {
        Note(ChangeOf(Path.GetRelativePath(EnginePath, e.FullPath)) | ChangeOf(Path.GetRelativePath(EnginePath, e.OldFullPath)));
    }

    private void Note(EngineChanges changes)
    {
        changes &= _watched;
        if (changes == EngineChanges.None)
        {
            return;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _pending |= changes;
            _timer.Change(_settle, Timeout.InfiniteTimeSpan);
        }
    }

    private void Tell()
    {
        EngineChanges changes;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            changes = _pending;
            _pending = EngineChanges.None;
        }

        if (changes == EngineChanges.None)
        {
            return;
        }

        try
        {
            Changed?.Invoke(changes);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"Following a change of the engine's sources failed: {exception.Message}", Log.LogType.Error);
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
        }
    }
}
