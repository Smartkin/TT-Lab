using TT_Lab.Assets;

namespace TT_Lab.ViewModels.ResourceTree;

public class PackageElementViewModel : ResourceTreeElementViewModel
{
    public PackageElementViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : base(asset, parent)
    {
    }

    public override bool IsEnabled => IsPackageEnabled;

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