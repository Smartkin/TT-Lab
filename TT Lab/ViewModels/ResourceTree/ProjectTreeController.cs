using System;
using System.Collections.Generic;
using System.Linq;
using Caliburn.Micro;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Messages;

namespace TT_Lab.ViewModels.ResourceTree;

// The project tree's rows: the top ones (FullProjectTree) and what the tree shows of them (ProjectTree, the folders holding a search's
// matches), following the core's folder model (ProjectFolders) on the thread changing it. TT Lab has one, the Project Tree panel's; it
// listens to the folder model until it's disposed, so a test disposes its own
internal sealed class ProjectTreeController : IDisposable
{
    private readonly IEventAggregator _eventAggregator;
    private readonly object _treeLock = new();

    private BindableCollection<ResourceTreeElementViewModel> _projectTree = new();
    private readonly BindableCollection<ResourceTreeElementViewModel> _internalTree = new();
    private string _searchAsset = "";
    // The folder model's root, what it lists are the top rows
    private Folder? _root;

    public ProjectTreeController(IEventAggregator eventAggregator)
    {
        _eventAggregator = eventAggregator;
        ProjectFolders.Built += OnBuilt;
        ProjectFolders.Added += OnAdded;
        ProjectFolders.Removed += OnRemoved;
        ProjectFolders.Forgotten += OnForgotten;
        ProjectFolders.Moved += OnMoved;
        ProjectFolders.Changed += RefreshTreeSearch;
        ProjectFolders.Synced += DoSearch;
        ProjectFolders.Synced += RefreshTakenOut;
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
        if (asset.GetInternalChildren() == null)
        {
            if (!asset.Alias.ToUpper().Contains(filter.ToUpper()))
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
            // If subsequent folders don't contain the search we don't need that hierarchy
            if (!foundChild) return null;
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
    }

    private void OnRemoved(Folder folder, IAsset asset)
    {
        if (ReferenceEquals(folder, _root))
        {
            _internalTree.Remove(asset.GetResourceTreeElement());
            return;
        }

        folder.GetResourceTreeElement().RemoveChild(asset.GetResourceTreeElement());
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

        RefreshTreeSearch();
    }

    // The rows of what the project's overrides changed show their marks again, the chunks' taken out groups are made again, on the UI thread
    // and without making rows
    private void OnLayerChanged(OverrideStore store, IReadOnlyCollection<IAsset> assets)
    {
        MainThread.Current.Post(() =>
        {
            if (_root == null || ProjectContext.Current?.Overrides != store)
            {
                return;
            }

            var chunks = new HashSet<LevelChunk>();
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

            RefreshTakenOut(chunks);
            RefreshTreeSearch();
        }, background: true);
    }

    // A sync read what changed outside the overrides too (a chunk saved in legacy mode)
    private void RefreshTakenOut()
    {
        if (_root != null && ProjectContext.Current is { } project)
        {
            RefreshTakenOut(project.AssetManager.GetAllAssetsOf<LevelChunk>());
        }
    }

    private static void RefreshTakenOut(IReadOnlyCollection<LevelChunk> chunks)
    {
        var rows = new Dictionary<LevelChunk, FolderElementViewModel>();
        foreach (var chunk in chunks)
        {
            try
            {
                if (ResourceTreeRows.Existing(chunk.GetChunkFolder()) is FolderElementViewModel row)
                {
                    rows[chunk] = row;
                }
            }
            catch (KeyNotFoundException)
            {
                // A chunk whose folder the tree doesn't have
            }
        }

        if (rows.Count == 0)
        {
            return;
        }

        var takenOut = ChunkTakeOut.TakenOutOf(rows.Keys);
        foreach (var (chunk, row) in rows)
        {
            row.RefreshTakenOut(takenOut[chunk]);
            row.RefreshMarks();
        }
    }

    private void OnCleared()
    {
        _root = null;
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
        ProjectFolders.Changed -= RefreshTreeSearch;
        ProjectFolders.Synced -= DoSearch;
        ProjectFolders.Synced -= RefreshTakenOut;
        ProjectFolders.Cleared -= OnCleared;
        OverrideStore.AnyLayerChanged -= OnLayerChanged;
    }
}
