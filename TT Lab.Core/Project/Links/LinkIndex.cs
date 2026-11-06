using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;

namespace TT_Lab.Project.Links;

/// <summary>
/// How far the index's first build is: the holders checked or read of every holder
/// </summary>
internal readonly record struct LinkIndexProgress(int Done, int Total, bool IsReady);

/// <summary>
/// A link of the index: the holder keeping it, what it links to (none for a name nothing finds), how it's read and written, and the alias or
/// name it's written as when it isn't the target's URI
/// </summary>
internal sealed record IndexedLink(string Holder, LabURI? Target, string Kind, LinkFlags Flags, string? Via);

/// <summary>
/// Where a holder keeps a link to one of the targets asked about
/// </summary>
internal sealed record LinkUsage(string Holder, LabURI Target, LinkFlags Flags, LinkLocation Location);

internal sealed record LinkIndexOptions
{
    public static LinkIndexOptions Default { get; } = new();

    // Changes coming in a burst (a save of many assets, a folder copied in) are taken together once they stop
    public TimeSpan Debounce { get; init; } = TimeSpan.FromMilliseconds(300);
    public TimeSpan MostDelay { get; init; } = TimeSpan.FromSeconds(3);
    // The file is written once the index has been quiet for a while: what changed after it is read again at the next opening anyway
    public TimeSpan PersistDelay { get; init; } = TimeSpan.FromSeconds(10);
    // The first build's threads, below the normal priority
    public int Threads { get; init; } = 2;
    // How many holders the first build goes through between telling how far it is
    public int ProgressStep { get; init; } = 256;
    public bool Persist { get; init; } = true;
    // Run on the worker before the first build, tests hold the build with it
    public Action<CancellationToken>? BeforeBuild { get; init; }
}

/// <summary>
/// Which holders (assets, prefabs and build profiles) link to which assets, for finding an asset's usages, replacing it everywhere and
/// moving it. It's built after the project is ready on a thread of its own below the normal priority, from the index kept in the project's
/// build cache (<see cref="LinkIndexFile"/>) where the holders' files are as they were then, and kept up to date from what TT Lab saves and
/// writes, the assets the project gets and loses, the files another program writes and the packages' dependencies. Queries wait until
/// it's built (<see cref="Ready"/>, <see cref="Progress"/>), take what's changed first and read the files of the holders they answer with
/// again when those changed. Where a holder has a link is read from it when it's asked for
/// </summary>
internal sealed class LinkIndex
{
    private static LinkIndex? _current;

    /// <summary>
    /// The index of the open project, none until the project is ready
    /// </summary>
    public static LinkIndex? Current => Volatile.Read(ref _current);

    private readonly IProject _project;
    private readonly ProjectManager? _manager;
    private readonly LinkIndexOptions _options;
    private readonly string _projectPath;
    // Only the worker thread touches the model
    private readonly LinkModel _model = new();
    private readonly ConcurrentQueue<object> _queue = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, string[]> _dependencies = new(StringComparer.Ordinal);
    private readonly string _coreFingerprint;
    private readonly string _extractorsFingerprint = LinkExtractors.Fingerprint();
    private Thread? _thread;
    private int _stopped;
    private int _urgent;
    private long _lastEnqueued;
    private int _done;
    private int _total;
    private bool _dirty;
    private long _lastChange;
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);

    private abstract record Item;
    private sealed record Recheck(string Key, bool Force) : Item;
    private sealed record PathsWritten(IReadOnlyCollection<string> Paths, bool Force) : Item;
    private sealed record NamesChanged(IReadOnlyCollection<string> Names) : Item;
    private sealed record AliasChanged(string Alias, string? Sequence) : Item;
    private sealed record PackageChanged(string Package, string[]? Dependencies) : Item;
    private sealed record RescanFiles : Item;
    private sealed record DefinitionsChanged : Item;

    // A query looks at the prefabs' and profiles' folders first: nothing tells the index of what another program changes there
    private sealed record Request(Func<object?> Work, TaskCompletionSource<object?> Done, bool LooksAtFiles) : Item;

    private LinkIndex(IProject project, ProjectManager? manager, LinkIndexOptions options)
    {
        _project = project;
        _manager = manager;
        _options = options;
        _projectPath = project.ProjectPath;
        _coreFingerprint = LinkIndexFile.CoreFingerprint(project.Mods);
    }

    public IProject Project => _project;

    /// <summary>
    /// Done once the first build is, queries wait for it
    /// </summary>
    public Task Ready => _ready.Task;

    public LinkIndexProgress Progress => new(Volatile.Read(ref _done), Volatile.Read(ref _total), _ready.Task.IsCompletedSuccessfully);

    /// <summary>
    /// The first build went on: raised on the index's own thread alone, one call at a time and in order
    /// </summary>
    public event Action<LinkIndexProgress>? ProgressChanged;

    // How many holders were read from their files by the first build and since: the ones the kept index had as they are now weren't
    internal int Extracted => Volatile.Read(ref _extracted);

    private int _extracted;

    // Builds the project's index in the background, the index another project had stops
    internal static LinkIndex Start(ProjectManager? manager, IProject project, LinkIndexOptions? options = null)
    {
        Current?.Stop();
        var index = new LinkIndex(project, manager, options ?? LinkIndexOptions.Default);
        Volatile.Write(ref _current, index);
        index.Begin();
        return index;
    }

    private void Begin()
    {
        _project.AssetManager.Added += OnAssetAdded;
        _project.AssetManager.Removed += OnAssetRemoved;
        if (_manager != null)
        {
            _manager.AssetFilesChanged += OnFilesChanged;
            _manager.ProjectClosing += Stop;
        }

        if (_project is TT_Lab.Project.Project own)
        {
            own.AgentLab.DefinitionsChanged += OnDefinitionsChanged;
        }

        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Link index" };
        // What the starting flow carries (a build's recording, creation's lookups, a data scope) isn't the index's
        _thread.UnsafeStart();
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        _project.AssetManager.Added -= OnAssetAdded;
        _project.AssetManager.Removed -= OnAssetRemoved;
        if (_manager != null)
        {
            _manager.AssetFilesChanged -= OnFilesChanged;
            _manager.ProjectClosing -= Stop;
        }

        if (_project is TT_Lab.Project.Project own)
        {
            own.AgentLab.DefinitionsChanged -= OnDefinitionsChanged;
        }

        Interlocked.CompareExchange(ref _current, null, this);
        _stop.Cancel();
        Wake();
    }

    private bool IsStopped => Volatile.Read(ref _stopped) != 0;

    // The project closed or another one opened without telling (tests reset the context)
    private bool IsCurrentProject => ProjectContext.Current == _project;

    // A project closed under the index has nothing left to read: what an extractor throws then is no failure of its own
    private bool IsAbandoned() => IsStopped || !IsCurrentProject;

    #region What changes

    // The asset got saved: its holder is read again, its names found again. What reads an asset's metadata from its files again in place (an
    // editor discarding its changes) doesn't call it yet: the metadata the index read while it had unsaved changes stays until it's saved
    internal static void Saved(IAsset asset)
    {
        if (Current is not { } index || !index.IsCurrentProject)
        {
            return;
        }

        if (asset is Package package)
        {
            index.Enqueue(new PackageChanged(package.URI.ToString(), DependenciesOf(package)));
            return;
        }

        index.Enqueue(new Recheck(LinkHolder.KeyOf(asset), true));
        index.EnqueueNamesOf(asset);
    }

    // The project's overrides of the game's assets changed (the store read their files again) or another program wrote the chunk's file that
    // keeps them: the assets are read again
    internal static void AssetsChanged(IEnumerable<LabURI> assets)
    {
        if (Current is not { } index || !index.IsCurrentProject)
        {
            return;
        }

        foreach (var asset in assets)
        {
            index.Enqueue(new Recheck(asset.ToString(), true));
        }
    }

    // TT Lab wrote the file, its holder is read again
    internal static void Written(string path)
    {
        if (Current is { } index && index.IsCurrentProject)
        {
            // A path relative to the working directory is the one written to now, the index reads it later
            index.Enqueue(new PathsWritten([Path.GetFullPath(path)], true));
        }
    }

    // Prefabs or build profiles got saved, moved or deleted: their folders are looked at again
    internal static void FilesChanged()
    {
        if (Current is { } index && index.IsCurrentProject)
        {
            index.Enqueue(new RescanFiles());
        }
    }

    // The project's tree took what the file system has, what that added and took out is taken right away
    internal static void Synced()
    {
        if (Current is { } index && index.IsCurrentProject)
        {
            Interlocked.Exchange(ref index._urgent, 1);
            index.Wake();
        }
    }

    private void OnFilesChanged(IReadOnlyCollection<string> paths)
    {
        Enqueue(new PathsWritten(paths.ToList(), false));
    }

    // The project's definitions are others (its engine's additions changed): the holders read with them are read again when they changed
    private void OnDefinitionsChanged()
    {
        Enqueue(new DefinitionsChanged());
    }

    private void OnAssetAdded(LabURI uri, IAsset asset) => OnAssetChanged(uri, asset, true);

    private void OnAssetRemoved(LabURI uri, IAsset asset) => OnAssetChanged(uri, asset, false);

    // Raised by the asset manager as it adds and takes out, nothing of the index may fail that
    private void OnAssetChanged(LabURI uri, IAsset asset, bool added)
    {
        try
        {
            Follow(uri, asset, added);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"The link index couldn't follow {uri}: {exception.Message}", Log.LogType.Debug);
        }
    }

    private void Follow(LabURI uri, IAsset asset, bool added)
    {
        if (asset.IsInternal || asset is Folder or DiscFile)
        {
            return;
        }

        var key = uri.ToString();
        // An asset being made has no URI yet
        if (asset.URI?.ToString() is not { } own)
        {
            return;
        }

        if (key != own)
        {
            // Another URI the asset is known by, a pack alias of a command sequence
            if (asset is BehaviourCommandsSequence)
            {
                Enqueue(new AliasChanged(key, added ? own : null));
            }

            return;
        }

        if (asset is Package package)
        {
            Enqueue(new PackageChanged(key, added ? DependenciesOf(package) : null));
            return;
        }

        if (added && asset is BehaviourCommandsSequence sequence)
        {
            foreach (var alias in AliasesOf(sequence))
            {
                Enqueue(new AliasChanged(alias, key));
            }
        }

        Enqueue(new Recheck(key, true));
        EnqueueNamesOf(asset);
    }

    private void EnqueueNamesOf(IAsset asset)
    {
        var names = new List<string>();
        foreach (var (_, extractor) in LinkExtractors.All)
        {
            try
            {
                names.AddRange(extractor.NamesOf(asset));
            }
            catch (Exception exception)
            {
                Log.WriteLine($"Couldn't tell which names {asset.Alias} is found by: {exception.Message}", Log.LogType.Debug);
            }
        }

        if (names.Count > 0)
        {
            Enqueue(new NamesChanged(names));
        }
    }

    private bool Enqueue(Item item)
    {
        if (IsStopped)
        {
            return false;
        }

        _queue.Enqueue(item);
        Volatile.Write(ref _lastEnqueued, Stopwatch.GetTimestamp());
        if (item is Request)
        {
            Interlocked.Exchange(ref _urgent, 1);
        }

        Wake();
        return true;
    }

    private void Wake()
    {
        try
        {
            _wake.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static string[] DependenciesOf(Package package) => Snapshot(() => package.Dependencies.Select(dependency => dependency.ToString()).ToArray()) ?? [];

    private static IEnumerable<string> AliasesOf(BehaviourCommandsSequence sequence) => Snapshot(() => sequence.BehaviourGraphLinks.Values.Select(alias => alias.ToString()).ToArray()) ?? [];

    // What an editor may change on the UI thread meanwhile is read again when it changed under the read
    private static T? Snapshot<T>(Func<T> read) where T : class
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return read();
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IndexOutOfRangeException or NullReferenceException)
            {
            }
        }

        return null;
    }

    #endregion

    #region The worker

    private void Run()
    {
        try
        {
            _options.BeforeBuild?.Invoke(_stop.Token);
            Build();
            while (!IsStopped && IsCurrentProject)
            {
                if (_queue.IsEmpty && !WaitForWork())
                {
                    continue;
                }

                Debounce();
                var items = new List<object>();
                while (_queue.TryDequeue(out var item))
                {
                    items.Add(item);
                }

                Process(items);
            }
        }
        catch (OperationCanceledException) when (IsStopped || !IsCurrentProject)
        {
        }
        catch (Exception exception)
        {
            Log.WriteLine($"The project's link index stopped: {exception.Message}", Log.LogType.Error);
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            _ready.TrySetException(exception);
        }
        finally
        {
            Stop();
            _ready.TrySetCanceled();
            while (_queue.TryDequeue(out var item))
            {
                if (item is Request request)
                {
                    request.Done.TrySetCanceled();
                }
            }

            _wake.Dispose();
        }
    }

    // Waits for something to do, writing the index's file once it's been quiet long enough: false when it only woke to look around
    private bool WaitForWork()
    {
        var timeout = TimeSpan.FromSeconds(5);
        if (_dirty)
        {
            var quiet = Stopwatch.GetElapsedTime(_lastChange);
            var due = _persistWhenIdle || quiet >= _options.PersistDelay;
            if (due && _writing.IsCompleted)
            {
                Persist();
                return false;
            }

            // The file being written still has to be written again once it's done
            timeout = due ? TimeSpan.FromMilliseconds(100) : _options.PersistDelay - quiet;
        }

        WaitHandle.WaitAny([_wake, _stop.Token.WaitHandle], timeout);
        return !_queue.IsEmpty;
    }

    // Changes come in bursts, they're taken once they stop for a moment, a query takes them right away
    private void Debounce()
    {
        var started = Stopwatch.GetTimestamp();
        while (Interlocked.Exchange(ref _urgent, 0) == 0 && !IsStopped)
        {
            var quiet = Stopwatch.GetElapsedTime(Volatile.Read(ref _lastEnqueued));
            var waited = Stopwatch.GetElapsedTime(started);
            if (quiet >= _options.Debounce || waited >= _options.MostDelay)
            {
                return;
            }

            var timeout = _options.Debounce - quiet;
            WaitHandle.WaitAny([_wake, _stop.Token.WaitHandle], timeout < _options.MostDelay - waited ? timeout : _options.MostDelay - waited);
        }
    }

    private void Process(List<object> items)
    {
        try
        {
            Take(items);
        }
        catch (Exception exception)
        {
            // The queries waiting on what couldn't be taken don't wait for good
            foreach (var request in items.OfType<Request>())
            {
                request.Done.TrySetException(exception);
            }

            throw;
        }
    }

    private void Take(List<object> items)
    {
        _keysIgnoringCase = null;
        var rechecks = new Dictionary<string, bool>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var allNames = false;
        var rescan = false;
        var requests = new List<Request>();
        foreach (var item in items)
        {
            switch (item)
            {
                case Recheck recheck:
                    rechecks[recheck.Key] = rechecks.GetValueOrDefault(recheck.Key) || recheck.Force;
                    break;
                case PathsWritten written:
                    foreach (var key in written.Paths.Select(HolderKeyOfPath).OfType<string>())
                    {
                        rechecks[key] = rechecks.GetValueOrDefault(key) || written.Force;
                    }

                    break;
                case NamesChanged changed:
                    names.UnionWith(changed.Names);
                    break;
                case AliasChanged alias:
                    if (_model.SetAlias(alias.Alias, alias.Sequence).Count > 0)
                    {
                        MarkChanged();
                    }

                    break;
                case PackageChanged package:
                    allNames |= SetDependencies(package.Package, package.Dependencies);
                    break;
                case RescanFiles:
                    rescan = true;
                    break;
                case DefinitionsChanged:
                    foreach (var holder in _model.Holders.Where(holder => holder.Stamps.Any(stamp => stamp.IsValue)).ToList())
                    {
                        rechecks.TryAdd(_model.Text(holder.Key), false);
                    }

                    break;
                case Request request:
                    requests.Add(request);
                    break;
            }
        }

        if (rescan || requests.Exists(request => request.LooksAtFiles))
        {
            RescanFileHolders(rechecks);
        }

        var cache = new LinkNameCache();
        var renamed = new List<LinkModel.Holder>();
        foreach (var (key, force) in rechecks)
        {
            // What names a holder read again finds it again: its names can be others now (a default chunk's particles saved with fewer
            // systems, an index past them finding none)
            if (CheckHolder(key, force, cache) && _model.Find(key) is { } target)
            {
                renamed.AddRange(_model.NamingTarget(target));
            }
        }

        if (renamed.Count > 0)
        {
            ResolveNames(renamed.Distinct().ToList(), cache);
        }

        if (allNames)
        {
            ResolveNames(_model.WithNames.ToList(), cache);
        }
        else if (names.Count > 0)
        {
            ResolveNames(names.Select(name => _model.Find(name)).OfType<int>().SelectMany(_model.Naming).Distinct().ToList(), cache);
        }

        foreach (var request in requests)
        {
            if (request.Done.Task.IsCompleted)
            {
                continue;
            }

            try
            {
                request.Done.TrySetResult(request.Work());
            }
            catch (Exception exception)
            {
                request.Done.TrySetException(exception);
            }
        }
    }

    private void MarkChanged()
    {
        _dirty = true;
        _lastChange = Stopwatch.GetTimestamp();
    }

    // Whether the package's dependencies changed, which changes what the scripts find by names
    private bool SetDependencies(string package, string[]? dependencies)
    {
        if (dependencies == null)
        {
            return _dependencies.Remove(package);
        }

        if (_dependencies.TryGetValue(package, out var known) && known.SequenceEqual(dependencies))
        {
            return false;
        }

        _dependencies[package] = dependencies;
        return true;
    }

    // The holder read again when it's forced to be or its files changed, taken out when it's gone
    private bool CheckHolder(string key, bool force, LinkNameCache cache)
    {
        _stop.Token.ThrowIfCancellationRequested();
        var holder = HolderOf(key);
        if (holder == null)
        {
            if (_model.Remove(key))
            {
                MarkChanged();
                return true;
            }

            return false;
        }

        var known = _model.Get(key);
        if (!force && known is { Failed: false } && known.Stamps.All(stamp => stamp.Holds(holder)))
        {
            return false;
        }

        var applied = _model.Apply(Extract(holder));
        ResolveNames([applied], cache);
        MarkChanged();
        return true;
    }

    private void ResolveNames(IReadOnlyCollection<LinkModel.Holder> holders, LinkNameCache cache)
    {
        foreach (var holder in holders)
        {
            if (holder.Names.Length == 0 || HolderOf(_model.Text(holder.Key)) is not { } linkHolder)
            {
                continue;
            }

            _model.Resolve(holder, (name, kind) =>
            {
                try
                {
                    return LinkExtractors.ResolverOf(kind)?.ResolveName(linkHolder, name, kind, cache);
                }
                catch (Exception exception)
                {
                    Log.WriteLine($"Couldn't find what {name} in {linkHolder.Key} is: {exception.Message}", Log.LogType.Debug);
                    return null;
                }
            });
        }
    }

    // The holders the extractors' folders have now, the ones they lost included
    private void RescanFileHolders(Dictionary<string, bool> rechecks)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, extractor) in LinkExtractors.All)
        {
            try
            {
                found.UnionWith(extractor.FileHolders(_projectPath).Select(LinkHolder.KeyOfFile));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.WriteLine($"Couldn't look for the project's files that link to assets: {exception.Message}", Log.LogType.Debug);
            }
        }

        foreach (var key in found.Concat(_model.Holders.Select(holder => _model.Text(holder.Key)).Where(LinkHolder.IsFileKey)))
        {
            rechecks.TryAdd(key, false);
        }
    }

    // What the key holds now: an asset the project has (not one of its aliases, an internal asset or one never saved), or a file an
    // extractor reads
    private LinkHolder? HolderOf(string key)
    {
        if (LinkHolder.IsFileKey(key))
        {
            var holder = LinkHolder.OfFile(key[LinkHolder.FilePrefix.Length..], _projectPath);
            return File.Exists(holder.PrimaryFile) && LinkExtractors.All.Any(entry => Reads(entry.Key, entry.Value, holder)) ? holder : null;
        }

        var assets = _project.AssetManager;
        var uri = new LabURI(key);
        if (!assets.DoesAssetExist(uri))
        {
            return null;
        }

        var asset = assets.GetAsset(uri);
        return asset.URI.ToString() == key && IsHolder(asset) ? LinkHolder.Of(asset, _projectPath, _project.Overrides) : null;
    }

    private static bool IsHolder(IAsset asset) => !asset.IsInternal && asset is not (Folder or DiscFile or Package) && asset is not SerializableAsset { IsUnsaved: true };

    // What a plugin's extractor throws is told once naming the plugin (PluginLinks.Call), what TT Lab's own throw once per holder
    private bool Reads(string kind, ILinkExtractor extractor, LinkHolder holder)
    {
        try
        {
            return PluginLinks.Call(kind, nameof(ILinkExtractor.Reads), () => extractor.Reads(holder), () => false, IsAbandoned);
        }
        catch (Exception exception)
        {
            Warn(holder, exception);
            return false;
        }
    }

    private Extraction Extract(LinkHolder holder)
    {
        var sink = new LinkSink(holder);
        var failed = false;
        foreach (var (kind, extractor) in LinkExtractors.All)
        {
            if (!Reads(kind, extractor, holder))
            {
                continue;
            }

            sink.Kind = kind;
            try
            {
                // A failed holder is read again at the next opening
                failed |= !PluginLinks.Call(kind, nameof(ILinkExtractor.Extract), () =>
                {
                    extractor.Extract(holder, sink);
                    return true;
                }, () => false, IsAbandoned);
            }
            catch (Exception exception)
            {
                failed = true;
                Warn(holder, exception);
            }
        }

        Interlocked.Increment(ref _extracted);
        return new Extraction(holder.Key, sink.Stamps.ToArray(), sink.Links, sink.Names, failed, sink.IsPartial);
    }

    private void Warn(LinkHolder holder, Exception exception)
    {
        // A project closed under the index has nothing left to read
        if (IsStopped || !IsCurrentProject)
        {
            _stop.Token.ThrowIfCancellationRequested();
            throw new OperationCanceledException();
        }

        lock (_warned)
        {
            if (!_warned.Add(holder.Key))
            {
                return;
            }
        }

        Log.WriteLine($"Couldn't read the links of {holder.Key}: {exception.Message}", Log.LogType.Warning);
    }

    // The holder whose file it is: an asset's metadata or data file by its URI (a folder named in another case found too), a prefab by
    // its file or the files next to it, a build profile
    private string? HolderKeyOfPath(string path)
    {
        var relative = LinkHolder.RelativeTo(_projectPath, path);
        if (relative == null)
        {
            return null;
        }

        var separator = relative.IndexOf('/');
        var folder = separator < 0 ? string.Empty : relative[..separator];
        if (folder == TT_Lab.Project.Prefabs.PrefabLibrary.FolderName)
        {
            return LinkHolder.KeyOfFile(Path.ChangeExtension(relative, ".json"));
        }

        if (folder == TT_Lab.Project.Build.BuildProfileLibrary.FolderName)
        {
            return LinkHolder.KeyOfFile(relative);
        }

        if (!folder.Equals("assets", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var inAssets = relative[(separator + 1)..];
        var extension = Path.GetExtension(inAssets);
        var key = AssetLinks.UriPrefix + inAssets[..^extension.Length];
        if (_model.Get(key) != null || _project.AssetManager.DoesAssetExist(new LabURI(key)))
        {
            return key;
        }

        // Kept for the batch, a batch of files only lists the holders once
        _keysIgnoringCase ??= _model.Holders.Select(holder => _model.Text(holder.Key)).Where(known => !LinkHolder.IsFileKey(known))
            .GroupBy(known => known, StringComparer.OrdinalIgnoreCase).ToDictionary(keys => keys.Key, keys => keys.First(), StringComparer.OrdinalIgnoreCase);
        return _keysIgnoringCase.GetValueOrDefault(key, key);
    }

    private Dictionary<string, string>? _keysIgnoringCase;

    #endregion

    #region The first build

    private void Build()
    {
        var started = Stopwatch.GetTimestamp();
        var path = LinkIndexFile.PathOf(_projectPath);
        var kept = _options.Persist ? LinkIndexFile.Read(path, _coreFingerprint, _extractorsFingerprint) : null;
        var assets = _project.AssetManager.GetAssets();
        foreach (var asset in assets)
        {
            switch (asset)
            {
                case BehaviourCommandsSequence sequence:
                    foreach (var alias in AliasesOf(sequence))
                    {
                        _model.SetAlias(alias, sequence.URI.ToString());
                    }

                    break;
                case Package package:
                    _dependencies[package.URI.ToString()] = DependenciesOf(package);
                    break;
            }
        }

        var holders = assets.Where(IsHolder).Select(asset => LinkHolder.Of(asset, _projectPath, _project.Overrides)).ToList();
        var files = new Dictionary<string, bool>(StringComparer.Ordinal);
        RescanFileHolders(files);
        holders.AddRange(files.Keys.Select(HolderOf).OfType<LinkHolder>());
        Volatile.Write(ref _total, holders.Count);
        ReportProgress();

        var results = new Extraction?[holders.Count];
        var read = 0;
        var reported = 0;
        ForEach(holders.Count, i =>
        {
            var holder = holders[i];
            if (kept != null && kept.TryGetValue(holder.Key, out var known) && !known.Failed && known.Stamps.All(stamp => stamp.Holds(holder)))
            {
                results[i] = known;
            }
            else
            {
                results[i] = Extract(holder);
                Interlocked.Increment(ref read);
            }

            // Told by the index's own thread alone, the helpers' would come at once and out of order
            var done = Interlocked.Increment(ref _done);
            if (Thread.CurrentThread == _thread && done - reported >= _options.ProgressStep)
            {
                reported = done;
                ReportProgress();
            }
        });

        foreach (var result in results.OfType<Extraction>())
        {
            _model.Apply(result);
        }

        ResolveNames(_model.WithNames.ToList(), new LinkNameCache());
        // Written once the queries waiting for the index are answered
        _dirty = kept == null || read > 0 || kept.Count != holders.Count;
        _persistWhenIdle = _dirty;
        _lastChange = Stopwatch.GetTimestamp();
        _ready.TrySetResult();
        ReportProgress();
        Log.WriteLine($"Indexed the links of {holders.Count} holders in {Stopwatch.GetElapsedTime(started).TotalSeconds:0.00} s, {read} read from their files", Log.LogType.Debug);
    }

    private bool _persistWhenIdle;

    // On threads below the normal priority, the ones of the pool would take the user's work's place
    private void ForEach(int count, Action<int> action)
    {
        var next = -1;
        Exception? failure = null;
        void Work()
        {
            try
            {
                for (var i = Interlocked.Increment(ref next); i < count && failure == null; i = Interlocked.Increment(ref next))
                {
                    _stop.Token.ThrowIfCancellationRequested();
                    if (!IsCurrentProject)
                    {
                        throw new OperationCanceledException();
                    }

                    action(i);
                }
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref failure, exception, null);
            }
        }

        var helpers = Enumerable.Range(1, Math.Max(0, Math.Min(_options.Threads, count) - 1))
            .Select(number => new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = $"Link index {number}" }).ToList();
        foreach (var helper in helpers)
        {
            helper.UnsafeStart();
        }

        Work();
        foreach (var helper in helpers)
        {
            helper.Join();
        }

        if (failure != null)
        {
            throw failure is OperationCanceledException ? new OperationCanceledException() : new AggregateException(failure);
        }
    }

    private void ReportProgress()
    {
        try
        {
            ProgressChanged?.Invoke(Progress);
        }
        catch (Exception exception)
        {
            Log.WriteLine($"Showing how far the link index is failed: {exception.Message}", Log.LogType.Debug);
        }
    }

    // What the index has now written on a thread of its own, the queries coming meanwhile don't wait for the file. One file at a time: what
    // changes while one is written is written after it
    private Task Persist()
    {
        if (!_writing.IsCompleted)
        {
            return _writing;
        }

        _dirty = false;
        _persistWhenIdle = false;
        if (!_options.Persist || IsStopped || !IsCurrentProject || !Directory.Exists(_projectPath))
        {
            return Task.CompletedTask;
        }

        var holders = _model.Holders.Select(holder => new Extraction(_model.Text(holder.Key), holder.Stamps,
            holder.Links.Select(link => (_model.Text(link.Raw), _model.KindText(link.Kind))).ToList(),
            holder.Names.Select(name => (_model.Text(name.Name), _model.KindText(name.Kind))).ToList(), holder.Failed, holder.Partial)).ToList();
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                if (!IsStopped && IsCurrentProject)
                {
                    LinkIndexFile.Write(LinkIndexFile.PathOf(_projectPath), _coreFingerprint, _extractorsFingerprint, holders);
                }
            }
            // Nothing may escape a thread of its own, it would end TT Lab
            catch (Exception exception)
            {
                Log.WriteLine($"The project's link index couldn't be kept: {exception.Message}", Log.LogType.Debug);
            }
            finally
            {
                written.TrySetResult();
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Link index file" };
        _writing = written.Task;
        thread.UnsafeStart();
        return _writing;
    }

    private Task _writing = Task.CompletedTask;

    #endregion

    #region Queries

    // Runs on the worker once what changed before is taken and the file holders are looked at again, after the first build
    private async Task<T> RunAsync<T>(Func<T> work, CancellationToken cancel, bool looksAtFiles = true)
    {
        if (IsStopped)
        {
            throw new OperationCanceledException("The project's link index stopped");
        }

        var done = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = cancel.Register(() => done.TrySetCanceled(cancel));
        if (!Enqueue(new Request(() => work(), done, looksAtFiles)))
        {
            throw new OperationCanceledException("The project's link index stopped");
        }

        // Stopped meanwhile, the worker may have let go of its queue already
        if (IsStopped)
        {
            done.TrySetCanceled(cancel);
        }

        return (T)(await done.Task.ConfigureAwait(false))!;
    }

    /// <summary>
    /// Every link to the targets: the holders keeping one and how (a pack alias of a command sequence counts as the sequence, a name as
    /// what it finds). The holders' files are read again first where they changed
    /// </summary>
    public Task<IReadOnlyList<IndexedLink>> HoldersOf(IEnumerable<LabURI> targets, CancellationToken cancel = default)
    {
        var wanted = targets.Select(target => target.ToString()).ToList();
        return RunAsync<IReadOnlyList<IndexedLink>>(() =>
        {
            var ids = Verify(wanted, out var holders);
            return LinksTo(holders, ids);
        }, cancel);
    }

    /// <summary>
    /// Where the holders linking to the targets have each link, read from the holders again
    /// </summary>
    public Task<IReadOnlyList<LinkUsage>> UsagesOf(IEnumerable<LabURI> targets, CancellationToken cancel = default)
    {
        var wanted = targets.Select(target => target.ToString()).ToList();
        return RunAsync<IReadOnlyList<LinkUsage>>(() =>
        {
            var ids = Verify(wanted, out var holders);
            var usages = new List<LinkUsage>();
            var cache = new LinkNameCache();
            foreach (var holder in holders)
            {
                if (HolderOf(_model.Text(holder.Key)) is not { } linkHolder)
                {
                    continue;
                }

                foreach (var (kind, extractor) in LinkExtractors.All.Where(entry => Reads(entry.Key, entry.Value, linkHolder)))
                {
                    foreach (var location in Locate(kind, extractor, linkHolder))
                    {
                        var (target, flags) = TargetOf(location, linkHolder, cache);
                        if (target != null && target != linkHolder.Key && _model.Find(target) is { } id && ids.Contains(id))
                        {
                            usages.Add(new LinkUsage(linkHolder.Key, new LabURI(target), flags, location));
                        }
                    }
                }
            }

            return usages;
        }, cancel);
    }

    /// <summary>
    /// The holders writing the name, what it finds from each of them (none when nothing does), of the packages' holders when they're given
    /// </summary>
    public Task<IReadOnlyList<IndexedLink>> HoldersOfName(string name, IReadOnlySet<LabURI>? packages = null, CancellationToken cancel = default)
    {
        return RunAsync<IReadOnlyList<IndexedLink>>(() =>
        {
            if (_model.Find(name) is not { } nameId)
            {
                return [];
            }

            var cache = new LinkNameCache();
            foreach (var holder in _model.Naming(nameId))
            {
                CheckHolder(_model.Text(holder.Key), false, cache);
            }

            var links = new List<IndexedLink>();
            foreach (var holder in _model.Naming(nameId))
            {
                var key = _model.Text(holder.Key);
                if (packages != null && (HolderOf(key)?.Asset?.Package is not { } package || !packages.Contains(package)))
                {
                    continue;
                }

                links.AddRange(holder.Names.Where(link => link.Name == nameId)
                    .Select(link => new IndexedLink(key, link.Target >= 0 ? new LabURI(_model.Text(link.Target)) : null, _model.KindText(link.Kind), LinkFlags.Name, name)));
            }

            return links;
        }, cancel);
    }

    /// <summary>
    /// Every link to an asset of the package, from holders of any package
    /// </summary>
    public Task<IReadOnlyList<IndexedLink>> LinksInto(LabURI package, CancellationToken cancel = default)
    {
        var name = package.GetPackageName();
        return RunAsync<IReadOnlyList<IndexedLink>>(() =>
        {
            var targets = _model.Targets.Where(target => PackageNameOf(_model.Text(target)) == name).Select(_model.Text).ToList();
            var ids = Verify(targets, out var holders);
            return LinksTo(holders, ids);
        }, cancel);
    }

    // Every holder the index has once what's queued is taken, with what its links and names find, without looking at the prefabs' and
    // profiles' folders or reading holders again the way queries do: what the index keeps between queries, and writes into its file
    internal Task<IReadOnlyDictionary<string, string[]>> KnownLinksAsync(CancellationToken cancel = default)
    {
        return RunAsync<IReadOnlyDictionary<string, string[]>>(() => _model.Holders.ToDictionary(holder => _model.Text(holder.Key),
            holder => holder.Links.Select(link => _model.Text(link.Target))
                .Concat(holder.Names.Where(name => name.Target >= 0).Select(name => _model.Text(name.Target))).Distinct().ToArray(),
            StringComparer.Ordinal), cancel, looksAtFiles: false);
    }

    /// <summary>
    /// The holders whose links are only some of what they have (a script that doesn't parse: its commands' references aren't known), of the
    /// packages' holders when they're given
    /// </summary>
    public Task<IReadOnlyList<string>> PartialHoldersAsync(IReadOnlySet<LabURI>? packages = null, CancellationToken cancel = default)
    {
        return RunAsync<IReadOnlyList<string>>(() => _model.Holders.Where(holder => holder.Partial).Select(holder => _model.Text(holder.Key))
            .Where(key => packages == null || HolderOf(key)?.Asset?.Package is { } package && packages.Contains(package)).Order(StringComparer.Ordinal).ToList(), cancel, looksAtFiles: false);
    }

    // Writes the index's file once what changed before is taken, without waiting for the index to be quiet
    internal async Task SaveAsync(CancellationToken cancel = default)
    {
        // A file written already is written again with what came since
        await (await RunAsync(() => _writing, cancel)).WaitAsync(cancel);
        await (await RunAsync(Persist, cancel)).WaitAsync(cancel);
    }

    /// <summary>
    /// The chunk the holder belongs to (<see cref="HolderContext.OwnerChunk"/>), Empty for what belongs to none
    /// </summary>
    public LabURI OwnerChunkOf(string holder)
    {
        var assets = _project.AssetManager;
        if (LinkHolder.IsFileKey(holder) || !assets.DoesAssetExist(new LabURI(holder)))
        {
            return LabURI.Empty;
        }

        return HolderContext.Of(assets.GetAsset(new LabURI(holder))).OwnerChunk;
    }

    // The targets' IDs, an alias's sequence's, and the holders linking to them, whose files are read again where they changed
    private HashSet<int> Verify(IEnumerable<string> targets, out List<LinkModel.Holder> holders)
    {
        var ids = targets.Select(Canonical).Select(_model.Find).OfType<int>().ToHashSet();
        var cache = new LinkNameCache();
        foreach (var key in ids.SelectMany(_model.Linking).Select(holder => _model.Text(holder.Key)).Distinct().ToList())
        {
            CheckHolder(key, false, cache);
        }

        holders = ids.SelectMany(_model.Linking).Distinct().ToList();
        return ids;
    }

    private string Canonical(string uri) => _model.SequenceOf(uri) ?? uri;

    private List<IndexedLink> LinksTo(IEnumerable<LinkModel.Holder> holders, IReadOnlySet<int> ids)
    {
        var links = new List<IndexedLink>();
        foreach (var holder in holders)
        {
            var key = _model.Text(holder.Key);
            foreach (var link in holder.Links)
            {
                if (link.Target != holder.Key && (ids.Contains(link.Target) || ids.Contains(link.Raw)))
                {
                    links.Add(new IndexedLink(key, new LabURI(_model.Text(link.Target)), _model.KindText(link.Kind), link.Flags,
                        link.Raw != link.Target ? _model.Text(link.Raw) : null));
                }
            }

            foreach (var name in holder.Names)
            {
                if (name.Target >= 0 && name.Target != holder.Key && ids.Contains(name.Target))
                {
                    links.Add(new IndexedLink(key, new LabURI(_model.Text(name.Target)), _model.KindText(name.Kind), LinkFlags.Name, _model.Text(name.Name)));
                }
            }
        }

        return links;
    }

    // A name is found by the extractor resolving its kind, the sub-key being what the index keeps it under (a particle system's index)
    private (string? Target, LinkFlags Flags) TargetOf(LinkLocation location, LinkHolder holder, LinkNameCache cache)
    {
        if (location.IsName)
        {
            try
            {
                return (LinkExtractors.ResolverOf(location.Kind)?.ResolveName(holder, location.SubKey ?? location.Text, location.Kind, cache), LinkFlags.Name);
            }
            catch (Exception exception)
            {
                Log.WriteLine($"Couldn't find what {location.Text} in {holder.Key} is: {exception.Message}", Log.LogType.Debug);
                return (null, LinkFlags.Name);
            }
        }

        if (LinkModel.IsExcluded(location.Text))
        {
            return (null, LinkFlags.None);
        }

        var target = Canonical(location.Text);
        return (target, target != location.Text ? LinkFlags.PackAlias : LinkFlags.None);
    }

    private IEnumerable<LinkLocation> Locate(string kind, ILinkExtractor extractor, LinkHolder holder)
    {
        try
        {
            return PluginLinks.Call<IEnumerable<LinkLocation>>(kind, nameof(ILinkExtractor.Locate), () => extractor.Locate(holder).ToList(), () => [], IsAbandoned);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"Couldn't read where {holder.Key} has its links: {exception.Message}", Log.LogType.Warning);
            return [];
        }
    }

    private static string PackageNameOf(string uri)
    {
        if (!uri.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var end = uri.IndexOf('/', AssetLinks.UriPrefix.Length);
        return end < 0 ? uri[AssetLinks.UriPrefix.Length..] : uri[AssetLinks.UriPrefix.Length..end];
    }

    #endregion
}
