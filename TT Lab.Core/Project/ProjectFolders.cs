using System;
using System.Collections.Generic;
using TT_Lab.Assets;

namespace TT_Lab.Project;

// What changes in the model of the project's folders (the folders and what each lists), raised on the thread changing it right after the
// model changed, where the project tree's rows changed with it before: TT Lab's ProjectTreeController keeps the rows, a program without a
// tree has the folders alone
internal static class ProjectFolders
{
    // The folders of the project opened or made, under a root that isn't one of its assets: the root's folders are the tree's top
    public static event Action<Folder>? Built;

    // The asset or folder the folder lists now (the root for a top folder)
    public static event Action<Folder, IAsset>? Added;

    // The asset or folder the folder doesn't list any more (the root for a top folder)
    public static event Action<Folder, IAsset>? Removed;

    // An asset never saved left the project, out of every folder that listed it
    public static event Action<IAsset>? Forgotten;

    // Assets and folders moved, each into the folder given with it
    public static event Action<IReadOnlyList<(IAsset Item, Folder Target)>>? Moved;

    // The folders changed outside a sync (copies read in): a search looks again
    public static event Action? Changed;

    // A sync with the file system changed the folders
    public static event Action? Synced;

    // The project closed, its folders with it
    public static event Action? Cleared;

    internal static void TellBuilt(Folder root) => Built?.Invoke(root);

    internal static void TellAdded(Folder folder, IAsset asset) => Added?.Invoke(folder, asset);

    internal static void TellRemoved(Folder folder, IAsset asset) => Removed?.Invoke(folder, asset);

    internal static void TellForgotten(IAsset asset) => Forgotten?.Invoke(asset);

    internal static void TellMoved(IReadOnlyList<(IAsset Item, Folder Target)> moves) => Moved?.Invoke(moves);

    internal static void TellChanged() => Changed?.Invoke();

    internal static void TellSynced() => Synced?.Invoke();

    internal static void TellCleared() => Cleared?.Invoke();
}
