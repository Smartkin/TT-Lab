using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Project;

namespace TT_Lab.ViewModels.ResourceTree;

/// <summary>
/// A chunk's row of the project's package's listing of what it changed of the other packages (<see cref="OverridesListing"/>): the row of the
/// chunk's folder (its scene opened, the chunk folder's menu) with what the project changed in the chunk under it, the resources it overrides
/// or added and a Taken out group of what's taken out of it
/// </summary>
internal sealed class ListedChunkViewModel : FolderElementViewModel
{
    // The rows of the changed resources and of what's taken out, by their assets
    private readonly Dictionary<IAsset, ListedAssetViewModel> _rows = new(ReferenceEqualityComparer.Instance);

    internal ListedChunkViewModel(Folder chunkFolder) : base(chunkFolder.URI)
    {
    }

    internal override bool IsOverrideListing => true;

    internal IEnumerable<ListedAssetViewModel> Rows => _rows.Values;

    // The changed resources in the order of their names after the group of what's taken out, which is made again when that changed and stays
    // open as it was
    internal void Show(IReadOnlyCollection<IAsset> changed, IReadOnlyList<IAsset> takenOut)
    {
        if (Chunk is not { } chunk)
        {
            return;
        }

        if (takenOut.Count == 0)
        {
            TakenOut = null;
        }
        else if (TakenOut?.GetInternalChildren()?.Select(row => row.Asset).SequenceEqual(takenOut) != true)
        {
            var wasExpanded = TakenOut?.IsExpanded == true;
            TakenOut = new TakenOutGroupViewModel(chunk, (Folder)Asset, takenOut, this, RowOf);
            TakenOut.RestoreExpanded(wasExpanded);
        }

        var shown = new HashSet<IAsset>(changed.Concat(takenOut), ReferenceEqualityComparer.Instance);
        foreach (var gone in _rows.Keys.Where(asset => !shown.Contains(asset)).ToList())
        {
            _rows.Remove(gone);
        }

        var rows = changed.Select(asset => RowOf(asset, this)).OrderBy(row => row.Alias, ProjectManager.TreeOrder).ToList<ResourceTreeElementViewModel>();
        if (TakenOut != null)
        {
            rows.Insert(0, TakenOut);
        }

        if (!rows.SequenceEqual(GetInternalChildren() ?? []))
        {
            SetChildren(rows.Count == 0 ? null : rows);
        }
    }

    private ListedAssetViewModel RowOf(IAsset asset, ResourceTreeElementViewModel parent)
    {
        if (!_rows.TryGetValue(asset, out var row))
        {
            row = new ListedAssetViewModel(asset, parent);
            _rows[asset] = row;
        }

        return row;
    }
}
