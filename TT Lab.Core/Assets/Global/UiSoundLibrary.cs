using System;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Global;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Global;

internal class UiSoundLibrary : GlobalAsset
{
    public override UInt32 Section => throw new NotImplementedException();
    public override String IconPath => "UI_Sound_Library.png";

    public UiSoundLibrary() { }

    public UiSoundLibrary(LabURI package, Boolean needVariant, String variant, String name, ITwinSection frontend) : base(0, name, package, needVariant, variant)
    {
        AssetData = new UiSoundLibraryData(this, frontend);
    }

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded)
        {
            AssetData = new UiSoundLibraryData(this);
            AssetData.Load(DataLoadPath);
        }
            
        return AssetData;
    }
}