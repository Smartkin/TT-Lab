using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Caliburn.Micro;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Messages;

namespace TT_Lab.ViewModels.ResourceTree;

// The project tree's rows: the top ones (FullProjectTree) and what the tree shows of them (ProjectTree, the folders holding a search's
// matches), following the core's folder model (ProjectFolders) on the thread changing it, and the project's package's listing of what it
// changed of the other packages (OverridesListing). TT Lab has one, the Project Tree panel's; it listens to the folder model until it's
// disposed, so a test disposes its own
internal sealed class ProjectTreeController : IDisposable
{
    private readonly IEventAggregator _eventAggregator;
    private readonly object _treeLock = new();
    private readonly OverridesListing _listing = new();
    // What changed of the assets (the project's layers, its additions to the chunks made and deleted) since the rows last followed, followed
    // at once on the UI thread: a document's saved assets together
    private readonly object _changesLock = new();
    private readonly HashSet<IAsset> _changes = new(ReferenceEqualityComparer.Instance);
    private bool _followPosted;
    // The assets whose data files are being compared off the UI thread (OverridesListing.TakeUnread), on the UI thread
    private readonly HashSet<IAsset> _comparing = new(ReferenceEqualityComparer.Instance);

    private BindableCollection<ResourceTreeElementViewModel> _projectTree = new();
    private readonly BindableCollection<ResourceTreeElementViewModel> _internalTree = new();
    private string _searchAsset = "";
    // The folder model's root, what it lists are the top rows
    private Folder? _root;
    // The open project's assets, whose additions to the chunks the listing follows
    private AssetManager? _assets;

    public ProjectTreeController(IEventAggregator eventAggregator)
    {
        _eventAggregator = eventAggregator;
        ProjectFolders.Built += OnBuilt;
        ProjectFolders.Added += OnAdded;
        ProjectFolders.Removed += OnRemoved;
        ProjectFolders.Forgotten += OnForgotten;
        ProjectFolders.Moved += OnMoved;
        ProjectFolders.Changed += OnChanged;
        ProjectFolders.Synced += OnSynced;
        ProjectFolders.Cleared += OnCleared;
        OverrideStore.AnyLayerChanged += OnLayerChanged;
    }

    public string SearchAsset
    {
        get => _searchAsset;
        set
        {
            if (value != _searchAsset)
            {
                _searchAsset = value;
                DoSearch();
                _eventAggregator.PublishOnUIThreadAsync(new ProjectManagerMessage());
            }
        }
    }

    private void DoSearch()
    {
        lock (_treeLock)
        {
            ProjectTree = new BindableCollection<ResourceTreeElementViewModel>();
        }

        foreach (var item in _internalTree)
        {
            item.ClearChildren();
        }

        if (_searchAsset == string.Empty)
        {
            // The folders stay open the way they were: the tree's view gets new items, which open by their rows (every sync of the file
            // system closed the whole tree)
            foreach (var item in _internalTree)
            {
                item.LoadChildrenBack();
            }
            lock (_treeLock)
            {
                ProjectTree.AddRange(_internalTree);
            }
        }
        else
        {
            // The matches stay in closed folders: the tree's view makes a row for everything in an open folder, and a few letters
            // opening every folder holding a match made thousands of them on every keystroke
            foreach (var e in _internalTree)
            {
                if (e.Asset.Type == typeof(Folder) || e.Asset.Type == typeof(Package))
                {
                    lock (_treeLock)
                    {
                        ProjectTree.Add(e);
                    }
                }
                FilterAsset(e, _searchAsset);
            }
        }
        _eventAggregator.PublishOnUIThreadAsync(new ProjectManagerMessage(nameof(ProjectTree)));
    }

    private ResourceTreeElementViewModel? FilterAsset(ResourceTreeElementViewModel asset, string filter)
    {
        var matches = asset.Alias.ToUpper().Contains(filter.ToUpper());
        if (asset.GetInternalChildren() == null)
        {
            if (!matches)
            {
                return null;
            }
        }
        else
        {
            var foundChild = false;
            foreach (var c in asset.GetInternalChildren()!)
            {
                var child = FilterAsset(c, filter);
                if (child != null)
                {
                    foundChild = true;
                    asset.AddChild(child);
                }
            }
            // If subsequent folders don't contain the search we don't need that hierarchy. A chunk's row is found by its name whatever it
            // lists (what's taken out of it, what the project changed in it)
            if (!foundChild && !(matches && asset is FolderElementViewModel { IsChunkFolder: true })) return null;
        }
        return asset;
    }

    public BindableCollection<ResourceTreeElementViewModel> ProjectTree
    {
        get => _projectTree;
        private set => _projectTree = value;
    }

    public BindableCollection<ResourceTreeElementViewModel> FullProjectTree => _internalTree;

    // Filters the tree again when it's searched, after its rows changed
    private void RefreshTreeSearch()
    {
        if (!string.IsNullOrEmpty(_searchAsset))
        {
            DoSearch();
        }
    }

    private void OnBuilt(Folder root)
    {
        _root = root;
        ProjectTree = new BindableCollection<ResourceTreeElementViewModel>(root.Children.Select(uri => AssetManager.Get().GetAsset(uri).GetResourceTreeElement()));
        _internalTree.Clear();
        _internalTree.AddRange(ProjectTree);
        ForgetChanges();
        _listing.Clear();
        Listing(listing => listing.Rebuild());
        CompareUnread();
        Follow(ProjectContext.Current?.AssetManager);
        _eventAggregator.PublishOnUIThreadAsync(new ProjectManagerMessage(nameof(ProjectTree)));
    }

    // A top folder goes among the top rows in the order of their names, anything else under its folder's row
    private void OnAdded(Folder folder, IAsset asset)
    {
        if (ReferenceEquals(folder, _root))
        {
            var element = asset.GetResourceTreeElement();
            var index = _internalTree.TakeWhile(existing => ProjectManager.TreeOrder.Compare(existing.Alias, element.Alias) < 0).Count();
            _internalTree.Insert(index, element);
            return;
        }

        var row = folder.GetResourceTreeElement();
        row.AddNewChild(asset.GetResourceTreeElement(row));
        // A folder of the project's package of the listing's group's or folder's name takes its listed rows
        if (asset is Folder && IsInProjectsPackage(folder))
        {
            Listing(listing => listing.Replace());
        }
    }

    private void OnRemoved(Folder folder, IAsset asset)
    {
        if (ReferenceEquals(folder, _root))
        {
            _internalTree.Remove(asset.GetResourceTreeElement());
            return;
        }

        folder.GetResourceTreeElement().RemoveChild(asset.GetResourceTreeElement());
        // The listed rows it had go to the listing's folders
        if (asset is Folder && IsInProjectsPackage(folder))
        {
            Listing(listing => listing.Replace());
        }
    }

    private static bool IsInProjectsPackage(Folder folder) => ProjectContext.Current is { } project && folder.Package == project.BasePackage.URI;

    // What fails of the listing is logged, it never keeps the tree from following the project (opening it builds the tree)
    private void Listing(Action<OverridesListing> work)
    {
        try
        {
            work(_listing);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            Log.WriteLine($"The project's package's listing of what it changed didn't follow: {exception.Message}", Log.LogType.Warning);
        }
    }

    private static void OnForgotten(IAsset asset)
    {
        ResourceTreeRows.RemoveFromTree(asset);
    }

    private void OnMoved(IReadOnlyList<(IAsset Item, Folder Target)> moves)
    {
        foreach (var (item, target) in moves)
        {
            var row = item.GetResourceTreeElement();
            var targetRow = target.GetResourceTreeElement();
            row.Parent?.RemoveChild(row);
            targetRow.AddNewChild(row);
            row.NotifyOfPropertyChange(nameof(row.Alias));
        }

        Listing(listing => listing.Replace());
        RefreshTreeSearch();
    }

    private void OnChanged()
    {
        Listing(listing => listing.Replace());
        RefreshTreeSearch();
    }

    private void OnLayerChanged(OverrideStore store, IReadOnlyCollection<IAsset> assets)
    {
        if (ProjectContext.Current?.Overrides == store)
        {
            FollowLater(assets);
        }
    }

    // The additions to the game's chunks made and deleted that change no override: a copy of an instance the tree made, one taken out deleted
    private void OnAssetAddedOrRemoved(LabURI uri, IAsset asset)
    {
        if (!asset.IsInternal && asset.Extends != null && uri == asset.URI)
        {
            FollowLater([asset]);
        }
    }

    private void Follow(AssetManager? assets)
    {
        if (_assets != null)
        {
            _assets.Added -= OnAssetAddedOrRemoved;
            _assets.Removed -= OnAssetAddedOrRemoved;
        }

        _assets = assets;
        if (_assets != null)
        {
            _assets.Added += OnAssetAddedOrRemoved;
            _assets.Removed += OnAssetAddedOrRemoved;
        }
    }

    private void FollowLater(IEnumerable<IAsset> assets)
    {
        lock (_changesLock)
        {
            _changes.UnionWith(assets);
            if (_followPosted)
            {
                return;
            }

            _followPosted = true;
        }

        MainThread.Current.Post(FollowChanges, background: true);
    }

    private void ForgetChanges()
    {
        lock (_changesLock)
        {
            _changes.Clear();
        }
    }

    // The rows of what changed show their marks again, the chunks' taken out groups are made again and the listing follows, on the UI thread
    // and without making rows
    private void FollowChanges()
    {
        List<IAsset> assets;
        lock (_changesLock)
        {
            assets = _changes.ToList();
            _changes.Clear();
            _followPosted = false;
        }

        if (_root == null || ProjectContext.Current == null || assets.Count == 0)
        {
            return;
        }

        var chunks = new HashSet<LevelChunk>(ReferenceEqualityComparer.Instance);
        foreach (var asset in assets)
        {
            ResourceTreeRows.Existing(asset)?.RefreshMarks();
            if (asset is LevelChunk chunk)
            {
                chunks.Add(chunk);
            }
            else if (LevelChunk.Owning(asset) is { } owning)
            {
                chunks.Add(owning);
            }
        }

        var takenOut = ChunkTakeOut.TakenOutOf(chunks);
        RefreshTakenOut(takenOut);
        Listing(listing => listing.Changed(assets, takenOut));
        CompareUnread();
        RefreshTreeSearch();
    }

    // The data files the listing took for the data below without reading them (big ones as long as it) are read off the UI thread, their
    // bytes kept for the marks (OverrideMarks.Of), then followed like a change of them: listed once they turn out the project's own
    private void CompareUnread()
    {
        var unread = _listing.TakeUnread().Where(_comparing.Add).ToList();
        if (unread.Count == 0 || ProjectContext.Current is not { } project)
        {
            return;
        }

        Task.Run(() =>
        {
            var compared = new List<IAsset>();
            foreach (var asset in unread)
            {
                if (ProjectContext.Current != project)
                {
                    break;
                }

                try
                {
                    OverrideMarks.Of(asset);
                    compared.Add(asset);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Being written or gone: what writes it tells the listing again
                }
            }

            MainThread.Current.Post(() =>
            {
                _comparing.ExceptWith(unread);
                if (ProjectContext.Current == project && compared.Count > 0)
                {
                    FollowLater(compared);
                }
            }, background: true);
        });
    }

    // A sync read what changed outside the overrides too: a chunk saved in legacy mode, additions and folders on the disk
    private void OnSynced()
    {
        if (_root != null && ProjectContext.Current is { } project)
        {
            var takenOut = ChunkTakeOut.TakenOutOf(project.AssetManager.GetAllAssetsOf<LevelChunk>());
            RefreshTakenOut(takenOut);
            Listing(listing => listing.Rebuild(takenOut));
            CompareUnread();
        }

        DoSearch();
    }

    private static void RefreshTakenOut(IReadOnlyDictionary<LevelChunk, IReadOnlyList<IAsset>> takenOut)
    {
        foreach (var (chunk, assets) in takenOut)
        {
            FolderElementViewModel? row;
            try
            {
                row = ResourceTreeRows.Existing(chunk.GetChunkFolder()) as FolderElementViewModel;
            }
            catch (KeyNotFoundException)
            {
                // A chunk whose folder the tree doesn't have
                continue;
            }

            row?.RefreshTakenOut(assets);
            row?.RefreshMarks();
        }
    }

    private void OnCleared()
    {
        _root = null;
        ForgetChanges();
        _listing.Clear();
        _comparing.Clear();
        Follow(null);
        ProjectTree.Clear();
        _internalTree.Clear();
        _eventAggregator.PublishOnUIThreadAsync(new ProjectManagerMessage(nameof(ProjectTree)));
    }

    public void Dispose()
    {
        ProjectFolders.Built -= OnBuilt;
        ProjectFolders.Added -= OnAdded;
        ProjectFolders.Removed -= OnRemoved;
        ProjectFolders.Forgotten -= OnForgotten;
        ProjectFolders.Moved -= OnMoved;
        ProjectFolders.Changed -= OnChanged;
        ProjectFolders.Synced -= OnSynced;
        ProjectFolders.Cleared -= OnCleared;
        OverrideStore.AnyLayerChanged -= OnLayerChanged;
        Follow(null);
    }
}
