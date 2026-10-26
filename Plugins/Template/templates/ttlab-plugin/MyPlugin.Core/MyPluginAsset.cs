using System;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace MyPlugin;

// An asset type of the plugin. Its data kept as JSON is all TT Lab needs to save it, keep a project's changes of a mod's, find its links
// and carry it in mods. It isn't in the game's files: the build writes nothing of it
public sealed class MyPluginAsset : SerializableAsset
{
    // No file of the game: in a global package's Startup, Extras or Language folder the build writes none of it. A kind that is one leaves
    // SkipExport off and writes its file (ExportFileName in the directory) in ExportToFile
    public MyPluginAsset()
    {
        SkipExport = true;
    }

    public override UInt32 Section => 0;

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData!.Disposed)
        {
            AssetData = new MyPluginAssetData(this);
            AssetData.Load(DataLoadPath);
        }

        return AssetData;
    }

    // Listed in a chunk, this puts it into the chunk's files (ChunkSlots.Put)
    public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
    {
    }
}

public sealed class MyPluginAssetData : AbstractAssetData
{
    [JsonConstructor]
    public MyPluginAssetData() : base(null!)
    {
    }

    public MyPluginAssetData(IAsset owner) : base(owner)
    {
    }

    [JsonProperty]
    [Editable]
    public string Text { get; set; } = string.Empty;

    protected override void Dispose(bool disposing)
    {
    }

    // Nothing unpacks it from the game's files
    public override void Import(LabURI package, string? variant, int? layoutId)
    {
    }

    public override ITwinItem Export(ITwinItemFactory factory) => throw new NotSupportedException($"{GetOwner().Alias} isn't in the game's files");
}
