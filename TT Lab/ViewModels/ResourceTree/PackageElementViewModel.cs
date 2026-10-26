using TT_Lab.Assets;

namespace TT_Lab.ViewModels.ResourceTree;

internal class PackageElementViewModel : ResourceTreeElementViewModel
{
    public PackageElementViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : base(asset, parent)
    {
    }

    internal override bool IsEnabled => IsPackageEnabled;

    public bool IsPackageEnabled
    {
        get => ((Package)Asset).Enabled;
        set
        {
            if (value != ((Package)Asset).Enabled)
            {
                ((Package)Asset).Enabled = value;
                Asset.Serialize(SerializationFlags.SetDirectoryToAssets);
                NotifyOfPropertyChange(nameof(IsEnabled));
            }
        }
    }
}