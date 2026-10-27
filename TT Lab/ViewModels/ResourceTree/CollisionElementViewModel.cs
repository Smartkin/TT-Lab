using TT_Lab.Assets;

namespace TT_Lab.ViewModels.ResourceTree;

internal class CollisionElementViewModel : ResourceTreeElementViewModel
{
    public CollisionElementViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : base(asset, parent)
    {
    }
}