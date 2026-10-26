using Caliburn.Micro;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.ViewModels.ResourceTree;

internal class InstanceElementGenericViewModel<T> : InstanceElementViewModel where T : SerializableInstance, new()
{
    public InstanceElementGenericViewModel(LabURI asset, ResourceTreeElementViewModel? parent = null) : base(asset, parent)
    {
    }

    // A copy of one of the game's instances while its package is read-only is the project's addition to the instance's chunk, numbered
    // with every instance the chunk has (the ones taken out of it too). Like any copy here it isn't among the chunk's resources: Put back
    // puts it there
    protected internal override void DuplicateInstance()
    {
        var layout = MiscUtils.ConvertEnum<Enums.Layouts>(Asset.LayoutID!);
        var generator = LevelChunk.Owning(Asset) is { } chunk
            ? TwinIdGeneratorServiceProvider.GetGeneratorForChunk<T>(chunk, layout)
            : TwinIdGeneratorServiceProvider.GetGeneratorForChunk<T>(Asset.Chunk, Asset.HomePackage(), layout);
        var (package, extends) = AssetPlacement.ForReadOnlyOwner(Asset);
        var newInstance = new T
        {
            Chunk = Asset.Chunk,
            LayoutID = Asset.LayoutID,
            Variation = string.Empty,
            ID = generator.GenerateTwinId(),
            Package = package,
            Extends = extends
        };
        newInstance.InvariantName = Asset.InvariantName + newInstance.ID;
        newInstance.Alias = Asset.Name;
        newInstance.RegenerateLinks();
        if (AssetPlacement.WhyNotNamed(newInstance) is { } why)
        {
            Log.WriteLine($"{Asset.Alias} wasn't duplicated: {why}", Log.LogType.Warning);
            return;
        }

        var dataToCopy = ((SerializableInstance)Asset).GetData();
        newInstance.SetData((AbstractAssetData)CloneUtils.DeepClone(dataToCopy, dataToCopy.GetType()));

        var parent = Parent!;
        var folder = parent.GetAsset<Folder>();
        // An addition is in no folder of its package, its chunk lists what it has
        if (newInstance.Package == folder.Package)
        {
            folder.AddChild(newInstance);
        }

        AssetManager.Get().AddAsset(newInstance);
        newInstance.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData);

        parent.AddNewChild(newInstance.GetResourceTreeElement(parent));
        parent.ClearChildren();
        parent.LoadChildrenBack();
        parent.NotifyOfPropertyChange(nameof(parent.Children));

        Duplicate = newInstance.GetResourceTreeElement();

        base.DuplicateInstance();
    }
}
