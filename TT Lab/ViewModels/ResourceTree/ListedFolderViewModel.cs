using TT_Lab.Assets;

namespace TT_Lab.ViewModels.ResourceTree;

/// <summary>
/// A folder of the project's package's listing of what it changed of the other packages (<see cref="OverridesListing"/>) where the package
/// has no folder of its own of the name: a package's group, or a folder of the package below it. Not an asset of the project, like a chunk's
/// Taken out group its menu has nothing
/// </summary>
internal sealed class ListedFolderViewModel : ResourceTreeElementViewModel
{
    internal ListedFolderViewModel(string name, ResourceTreeElementViewModel parent) : base(FolderOf(name, parent.Asset), parent)
    {
        SetChildren([]);
    }

    internal override bool IsOverrideListing => true;

    private static Folder FolderOf(string name, IAsset parent)
    {
        return new Folder(name)
        {
            URI = new LabURI($"{parent.URI}/{name}"),
            Package = parent.Package,
            Mark = FolderMark.Locked,
        };
    }
}
