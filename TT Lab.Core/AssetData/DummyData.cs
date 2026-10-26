using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.AssetData;

internal class DummyData(IAsset owner) : AbstractAssetData(owner)
{
    protected override void Dispose(bool disposing)
    {
    }

    public override void Import(LabURI package, string? variant, int? layoutId)
    {
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        throw new System.NotSupportedException();
    }
}