using System;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;

namespace TT_Lab.Assets.Graphics;

[SupportsViewport]
internal class BlendSkin : SerializableAsset
{
    private protected override bool SetIdFromDataHash => true;
    protected override String DataExt => ".tlm";
    public override UInt32 Section => Constants.GRAPHICS_BLEND_SKINS_SECTION;
    public override String IconPath => "Blend_Skin.png";

    public BlendSkin() { }

    public BlendSkin(LabURI package, Boolean needVariant, String variant, UInt32 id, String name, ITwinBlendSkin blendSkin) : base(id, name, package, needVariant, variant)
    {
        AssetData = new BlendSkinData(this, blendSkin);
    }

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData.Disposed)
        {
            AssetData = new BlendSkinData(this);
            AssetData.Load(DataLoadPath);
        }
        return AssetData;
    }
}