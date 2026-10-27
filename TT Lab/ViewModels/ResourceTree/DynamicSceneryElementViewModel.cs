using TT_Lab.Assets;

namespace TT_Lab.ViewModels.ResourceTree;

internal class DynamicSceneryElementViewModel : ResourceTreeElementViewModel
{
    public DynamicSceneryElementViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : base(asset, parent)
    {
    }
}