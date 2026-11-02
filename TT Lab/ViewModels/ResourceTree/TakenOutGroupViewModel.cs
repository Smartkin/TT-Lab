using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;

namespace TT_Lab.ViewModels.ResourceTree;

/// <summary>
/// A chunk's row's group of the instances it owns and doesn't list (taken out of it, <see cref="ChunkTakeOut"/>), the only rows of a chunk's
/// resources the tree has: Put back puts them among the chunk's resources again
/// </summary>
internal sealed class TakenOutGroupViewModel : ResourceTreeElementViewModel
{
    /// <param name="rowOf">The row of an instance under the group, its own row (<see cref="ResourceTreeRows"/>) unless given: the project's
    /// package's listing of its changes has rows of its own (<see cref="OverridesListing"/>)</param>
    internal TakenOutGroupViewModel(LevelChunk chunk, Folder chunkFolder, IReadOnlyList<IAsset> takenOut, ResourceTreeElementViewModel parent,
        Func<IAsset, ResourceTreeElementViewModel, ResourceTreeElementViewModel>? rowOf = null)
        : base(GroupOf(chunk, chunkFolder, takenOut), parent)
    {
        Chunk = chunk;
        SetChildren(takenOut.Select(instance => rowOf?.Invoke(instance, this) ?? instance.GetResourceTreeElement(this)).ToList());
    }

    public LevelChunk Chunk { get; }

    // Not an asset of the project: a folder of its own the rows' menus offer nothing for
    private static Folder GroupOf(LevelChunk chunk, Folder chunkFolder, IReadOnlyList<IAsset> takenOut)
    {
        return new Folder("Taken out")
        {
            URI = new LabURI($"{chunkFolder.URI}/Taken out"),
            Package = chunk.Package,
            Mark = FolderMark.Locked,
            Children = takenOut.Select(instance => instance.URI).ToList(),
        };
    }
}
