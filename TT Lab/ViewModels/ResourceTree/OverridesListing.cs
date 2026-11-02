using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;

namespace TT_Lab.ViewModels.ResourceTree;

/// <summary>
/// The project's own package's listing of what it changed of the game's packages and its mods': under the package's row a group per package
/// named after it, like the folder its overrides are in (assets/&lt;project&gt;/&lt;package&gt;), with the package's folders down to every
/// asset the project's override has something of its own of (<see cref="OverrideMarks"/>) and to every chunk the project changed anything in
/// (its own values, the overrides of what it owns, what the project added to it or took out of it), the chunk's row listing those. Where the
/// project's package has a folder of its own of a group's or a folder's name, that folder's row is it, the listed rows among its children
/// </summary>
/// <remarks>
/// The rows are the listing's own (<see cref="ResourceTreeElementViewModel.IsOverrideListing"/>): the tree's row of an asset is under one
/// parent. Built once the tree is, then changed by what changes (<see cref="Changed"/>), on the thread changing the tree; it reads no data but small data files,
/// big ones it can't tell from the game's by their length the controller compares off the UI thread (<see cref="TakeUnread"/>)
/// </remarks>
internal sealed class OverridesListing
{
    // The listed assets outside chunks, and the listed chunks
    private readonly Dictionary<IAsset, ListedAssetViewModel> _assets = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LevelChunk, ListedChunkViewModel> _chunks = new(ReferenceEqualityComparer.Instance);
    // The assets of each chunk whose project override has something of its own
    private readonly Dictionary<LevelChunk, HashSet<IAsset>> _overridden = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ListedFolderViewModel> _folders = [];
    // The assets whose data files were taken for the data below without being read (OverrideMarks.IsUnread), for the controller to compare
    private readonly HashSet<IAsset> _unread = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Every listed asset and chunk worked out again, the rows that stay kept: once the tree is built and synced
    /// </summary>
    /// <param name="takenOut">What's taken out of the chunks when it's known, worked out otherwise</param>
    internal void Rebuild(IReadOnlyDictionary<LevelChunk, IReadOnlyList<IAsset>>? takenOut = null)
    {
        if (Start() is not { } pass)
        {
            Clear();
            return;
        }

        _overridden.Clear();
        var listed = new HashSet<IAsset>(ReferenceEqualityComparer.Instance);
        var assets = pass.Project.AssetManager;
        foreach (var uri in pass.Project.Overrides.LayeredAssets)
        {
            if (!assets.DoesAssetExist(uri) || assets.GetAsset(uri) is not { } asset || asset is LevelChunk || !IsOverridden(asset))
            {
                continue;
            }

            if (pass.OwnerOf(asset) is not { } owner)
            {
                listed.Add(asset);
            }
            else if (PackageAccess.IsLayered(owner))
            {
                Owned(owner).Add(asset);
            }
        }

        foreach (var gone in _assets.Keys.Where(asset => !listed.Contains(asset)).ToList())
        {
            RemoveAsset(gone);
        }

        foreach (var asset in listed)
        {
            ShowAsset(asset, pass);
        }

        var chunks = new HashSet<LevelChunk>(assets.GetAllAssetsOf<LevelChunk>().Where(PackageAccess.IsLayered), ReferenceEqualityComparer.Instance);
        foreach (var gone in _chunks.Keys.Where(chunk => !chunks.Contains(chunk)).ToList())
        {
            RemoveChunk(gone);
        }

        ShowChunks(chunks, takenOut, pass);
        Tidy();
    }

    /// <summary>
    /// What the project's layers changed of the assets, or the project's additions to chunks made and deleted: their rows and their chunks'
    /// worked out again
    /// </summary>
    /// <param name="takenOut">What's taken out of the chunks when it's known, worked out otherwise</param>
    internal void Changed(IReadOnlyCollection<IAsset> assets, IReadOnlyDictionary<LevelChunk, IReadOnlyList<IAsset>>? takenOut = null)
    {
        if (Start() is not { } pass)
        {
            return;
        }

        var chunks = new HashSet<LevelChunk>(ReferenceEqualityComparer.Instance);
        foreach (var asset in assets)
        {
            if (asset is LevelChunk chunk)
            {
                if (PackageAccess.IsLayered(chunk))
                {
                    chunks.Add(chunk);
                }

                continue;
            }

            var listed = pass.IsInProject(asset) && IsOverridden(asset);
            if (pass.OwnerOf(asset) is { } owner)
            {
                if (!PackageAccess.IsLayered(owner))
                {
                    continue;
                }

                chunks.Add(owner);
                if (listed)
                {
                    Owned(owner).Add(asset);
                }
                else if (_overridden.TryGetValue(owner, out var owned))
                {
                    owned.Remove(asset);
                }

                continue;
            }

            if (listed)
            {
                ShowAsset(asset, pass);
                _assets[asset].RefreshMarks();
            }
            else
            {
                RemoveAsset(asset);
            }
        }

        ShowChunks(chunks, takenOut, pass);
        Tidy();
    }

    /// <summary>
    /// The listed rows put where they go again once the project's folders changed: a folder of the project's package of a group's or a
    /// folder's name takes the listing's, one gone leaves its listed rows to folders of the listing
    /// </summary>
    internal void Replace()
    {
        if (Start() is not { } pass)
        {
            return;
        }

        foreach (var (asset, row) in _assets)
        {
            Place(row, pass.FoldersOf(asset), pass);
        }

        foreach (var (chunk, row) in _chunks)
        {
            Place(row, pass.FoldersOf((Folder)row.Asset, chunk), pass);
        }

        Tidy();
    }

    /// <summary>
    /// Forgets the rows, the tree they were in is gone
    /// </summary>
    internal void Clear()
    {
        _assets.Clear();
        _chunks.Clear();
        _overridden.Clear();
        _folders.Clear();
        _unread.Clear();
    }

    /// <summary>
    /// The assets the last passes took for the data below without reading their data files (big ones as long as it), to be compared off the
    /// UI thread and followed as changed: an edit keeping a big file's length (a sound's samples) went unlisted until something compared it
    /// </summary>
    internal IReadOnlyList<IAsset> TakeUnread()
    {
        var unread = _unread.ToList();
        _unread.Clear();
        return unread;
    }

    // A pass over the open project, none without its package's row: a composed project has no package of its own
    private static Pass? Start()
    {
        if (ProjectContext.Current is not { IsComposed: false } project)
        {
            return null;
        }

        var folder = new LabURI(project.BasePackage.GetFolderUri());
        if (!project.AssetManager.DoesAssetExist(folder) || ResourceTreeRows.Existing(project.AssetManager.GetAsset(folder)) is not { } packageRow)
        {
            return null;
        }

        return new Pass(project, packageRow);
    }

    // What the project's override has something of its own of, a data file compared without reading big ones (OverrideMarks.Of); a big one
    // taken for the data below unread is kept for the controller to compare
    private bool IsOverridden(IAsset asset)
    {
        if (!PackageAccess.IsLayered(asset))
        {
            return false;
        }

        if (OverrideMarks.Of(asset, readsBigFiles: false) != OverrideKinds.None)
        {
            return true;
        }

        if (OverrideMarks.IsUnread(asset))
        {
            _unread.Add(asset);
        }

        return false;
    }

    private HashSet<IAsset> Owned(LevelChunk chunk)
    {
        if (!_overridden.TryGetValue(chunk, out var owned))
        {
            owned = new HashSet<IAsset>(ReferenceEqualityComparer.Instance);
            _overridden[chunk] = owned;
        }

        return owned;
    }

    private void ShowAsset(IAsset asset, Pass pass)
    {
        if (!_assets.TryGetValue(asset, out var row))
        {
            row = new ListedAssetViewModel(asset, null);
            _assets[asset] = row;
        }

        Place(row, pass.FoldersOf(asset), pass);
    }

    private void RemoveAsset(IAsset asset)
    {
        if (_assets.Remove(asset, out var row))
        {
            row.Parent?.RemoveChild(row);
        }
    }

    // The chunks the project changed anything in get their rows with what it changed, the others lose theirs
    private void ShowChunks(IReadOnlyCollection<LevelChunk> chunks, IReadOnlyDictionary<LevelChunk, IReadOnlyList<IAsset>>? takenOut, Pass pass)
    {
        var unknown = chunks.Where(chunk => takenOut?.ContainsKey(chunk) != true).ToList();
        var workedOut = unknown.Count > 0 ? ChunkTakeOut.TakenOutOf(unknown) : null;
        foreach (var chunk in chunks)
        {
            if (!pass.IsInProject(chunk))
            {
                RemoveChunk(chunk);
                continue;
            }

            var taken = takenOut != null && takenOut.TryGetValue(chunk, out var known) ? known : workedOut![chunk];
            var changed = ChangedIn(chunk, taken, pass);
            if (changed.Count == 0 && taken.Count == 0 && !IsOverridden(chunk))
            {
                RemoveChunk(chunk);
                continue;
            }

            ShowChunk(chunk, changed, taken, pass);
        }
    }

    // What the project's overrides have something of their own of among the chunk's assets and what the project added to its resources, but
    // what's taken out of it
    private List<IAsset> ChangedIn(LevelChunk chunk, IReadOnlyList<IAsset> taken, Pass pass)
    {
        var changed = new HashSet<IAsset>(ReferenceEqualityComparer.Instance);
        if (_overridden.TryGetValue(chunk, out var overridden))
        {
            overridden.RemoveWhere(asset => !pass.IsInProject(asset));
            changed.UnionWith(overridden);
        }

        var assets = pass.Project.AssetManager;
        foreach (var uri in chunk.ChunkResources)
        {
            if (assets.DoesAssetExist(uri) && assets.GetAsset(uri) is var resource && pass.IsAddition(resource) && pass.OwnerOf(resource) == chunk)
            {
                changed.Add(resource);
            }
        }

        changed.ExceptWith(taken);
        return changed.ToList();
    }

    private void ShowChunk(LevelChunk chunk, IReadOnlyCollection<IAsset> changed, IReadOnlyList<IAsset> taken, Pass pass)
    {
        Folder folder;
        try
        {
            folder = chunk.GetChunkFolder();
        }
        catch (KeyNotFoundException)
        {
            // A chunk whose folder the tree doesn't have
            RemoveChunk(chunk);
            return;
        }

        if (!_chunks.TryGetValue(chunk, out var row) || row.Asset != folder)
        {
            RemoveChunk(chunk);
            row = new ListedChunkViewModel(folder);
            _chunks[chunk] = row;
        }

        Place(row, pass.FoldersOf(folder, chunk), pass);
        row.Show(changed, taken);
        row.RefreshMarks();
        foreach (var listed in row.Rows)
        {
            listed.RefreshMarks();
        }
    }

    private void RemoveChunk(LevelChunk chunk)
    {
        if (_chunks.Remove(chunk, out var row))
        {
            row.Parent?.RemoveChild(row);
        }
    }

    // The row under the folder rows of the names, in the tree's order among their children
    private void Place(ResourceTreeElementViewModel row, IReadOnlyList<string> folders, Pass pass)
    {
        var parent = pass.PackageRow;
        foreach (var name in folders)
        {
            parent = FolderRow(parent, name, pass);
        }

        if (row.Parent == parent)
        {
            return;
        }

        row.Parent?.RemoveChild(row);
        parent.AddNewChild(row);
    }

    // The row of the folder of the name under the row: the project's package's own folder's, named as the package names it or else in
    // another case, else the listing's, made when there's none
    private ResourceTreeElementViewModel FolderRow(ResourceTreeElementViewModel parent, string name, Pass pass)
    {
        if (pass.RowOf(parent, name) is { } known)
        {
            return known;
        }

        ResourceTreeElementViewModel? exact = null;
        ResourceTreeElementViewModel? otherCase = null;
        ResourceTreeElementViewModel? listed = null;
        foreach (var child in parent.GetInternalChildren() ?? [])
        {
            if (!ProjectManager.TreeOrder.Equals(child.Alias, name))
            {
                continue;
            }

            switch (child)
            {
                case ListedFolderViewModel:
                    listed ??= child;
                    break;
                case FolderElementViewModel { IsChunkFolder: false, IsOverrideListing: false } when child.Alias == name:
                    exact ??= child;
                    break;
                case FolderElementViewModel { IsChunkFolder: false, IsOverrideListing: false }:
                    otherCase ??= child;
                    break;
            }
        }

        var row = exact ?? otherCase ?? listed;
        if (row == null)
        {
            var folder = new ListedFolderViewModel(name, parent);
            _folders.Add(folder);
            parent.AddNewChild(folder);
            row = folder;
        }

        pass.KeepRow(parent, name, row);
        return row;
    }

    // The listing's folders left without rows go, the ones above them with them
    private void Tidy()
    {
        bool removed;
        do
        {
            removed = false;
            foreach (var folder in _folders.Where(folder => folder.GetInternalChildren() is not { Count: > 0 }).ToList())
            {
                folder.Parent?.RemoveChild(folder);
                _folders.Remove(folder);
                removed = true;
            }
        } while (removed);
    }

    // What a pass over the project works out once: the chunks by their places (LevelChunk.Owning), the folders the package's folders name, the
    // rows of folders by their names
    private sealed class Pass(IProject project, ResourceTreeElementViewModel packageRow)
    {
        private readonly Dictionary<(LabURI Home, string Path), LevelChunk> _chunks = ChunksByPlace(project.AssetManager);
        private readonly Dictionary<LabURI, Folder?> _packageFolders = new();
        private readonly Dictionary<(Folder Folder, string Name), Folder?> _children = new();
        private readonly Dictionary<(ResourceTreeElementViewModel Parent, string Name), ResourceTreeElementViewModel> _rows = new();

        public IProject Project { get; } = project;

        public ResourceTreeElementViewModel PackageRow { get; } = packageRow;

        private static Dictionary<(LabURI Home, string Path), LevelChunk> ChunksByPlace(AssetManager assets)
        {
            var chunks = new Dictionary<(LabURI Home, string Path), LevelChunk>();
            foreach (var chunk in assets.GetAllAssetsOf<LevelChunk>().Where(chunk => chunk.AdditionalPath != null))
            {
                chunks.TryAdd((chunk.HomePackage(), chunk.AdditionalPath!), chunk);
            }

            return chunks;
        }

        // The chunk the asset is one of, of its path and home package
        public LevelChunk? OwnerOf(IAsset asset)
        {
            return asset is SerializableAsset { Chunk: { } path } and not LevelChunk && _chunks.TryGetValue((asset.HomePackage(), path), out var chunk) ? chunk : null;
        }

        public bool IsInProject(IAsset asset)
        {
            return !asset.IsInternal && Project.AssetManager.DoesAssetExist(asset.URI) && ReferenceEquals(Project.AssetManager.GetAsset(asset.URI), asset);
        }

        // What the project added to a chunk of another package: its own package's, saved
        public bool IsAddition(IAsset asset)
        {
            return asset is SerializableAsset { IsInternal: false, IsUnsaved: false, Extends: not null } && asset.Package == Project.BasePackage.URI;
        }

        // An asset's: its package's group, then the folders of its URI the way its package's folders name them (the directories its files are
        // in can be named in another case), the URI's past the ones the package has
        public List<string> FoldersOf(IAsset asset)
        {
            var folders = new List<string> { asset.Package.GetPackageName() };
            var folder = PackageFolderOf(asset.Package);
            foreach (var name in asset.URI.GetFilePathInPackage().Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                folder = folder == null ? null : ChildOf(folder, name);
                folders.Add(folder?.Alias ?? name);
            }

            return folders;
        }

        // A chunk's: its package's group and the folders above its chunk's folder
        public List<string> FoldersOf(Folder chunkFolder, LevelChunk chunk)
        {
            var folders = new List<string>();
            for (var folder = ParentOf(chunkFolder); folder != null && !folder.Mark.HasFlag(FolderMark.IsPackage); folder = ParentOf(folder))
            {
                folders.Insert(0, folder.Alias);
            }

            folders.Insert(0, chunk.Package.GetPackageName());
            return folders;
        }

        public ResourceTreeElementViewModel? RowOf(ResourceTreeElementViewModel parent, string name) => _rows.GetValueOrDefault((parent, name));

        public void KeepRow(ResourceTreeElementViewModel parent, string name, ResourceTreeElementViewModel row) => _rows[(parent, name)] = row;

        private Folder? PackageFolderOf(LabURI package)
        {
            if (_packageFolders.TryGetValue(package, out var known))
            {
                return known;
            }

            var assets = Project.AssetManager;
            var folder = assets.DoesAssetExist(package) && assets.GetAsset(package) is Package { } found && assets.DoesAssetExist(new LabURI(found.GetFolderUri()))
                ? assets.GetAsset(new LabURI(found.GetFolderUri())) as Folder
                : null;
            _packageFolders[package] = folder;
            return folder;
        }

        // The folder of the name in the folder, of the name's case first
        private Folder? ChildOf(Folder folder, string name)
        {
            if (_children.TryGetValue((folder, name), out var known))
            {
                return known;
            }

            var assets = Project.AssetManager;
            var children = folder.Children.Where(assets.DoesAssetExist).Select(assets.GetAsset).OfType<Folder>().ToList();
            var child = children.FirstOrDefault(each => each.Alias == name) ?? children.FirstOrDefault(each => ProjectManager.TreeOrder.Equals(each.Alias, name));
            _children[(folder, name)] = child;
            return child;
        }

        private Folder? ParentOf(Folder folder)
        {
            var assets = Project.AssetManager;
            return folder.Parent != LabURI.Empty && assets.DoesAssetExist(folder.Parent) ? assets.GetAsset(folder.Parent) as Folder : null;
        }
    }
}
