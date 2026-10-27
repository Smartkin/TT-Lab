using System;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Graphics;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;

namespace TT_Lab.Assets.Graphics;

internal class Mesh : RigidModel
{
    private protected override bool SetIdFromDataHash => true;
    public override UInt32 Section => Constants.GRAPHICS_MESHES_SECTION;

    public Mesh() { }

    public Mesh(LabURI package, Boolean needVariant, String variant, UInt32 id, String name, ITwinMesh mesh) : base(package, needVariant, variant, id, name, mesh)
    {
        AssetData = new MeshData(this, mesh);
    }

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData.Disposed)
        {
            AssetData = new MeshData(this);
            AssetData.Load(DataLoadPath);
        }
        return AssetData;
    }
}