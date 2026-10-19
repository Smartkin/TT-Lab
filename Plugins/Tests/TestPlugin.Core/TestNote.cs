using System;
using System.Text;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TestPlugin.Core;

// An asset type of a plugin: a note of text kept as JSON data
public sealed class TestNote : SerializableAsset
{
    public override UInt32 Section => 0;

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData!.Disposed)
        {
            AssetData = new TestNoteData(this);
            AssetData.Load(DataLoadPath);
        }

        return AssetData;
    }
}

public sealed class TestNoteData : AbstractAssetData
{
    [JsonConstructor]
    public TestNoteData() : base(null!)
    {
    }

    public TestNoteData(IAsset owner) : base(owner)
    {
    }

    [JsonProperty]
    public string Text { get; set; } = string.Empty;

    [JsonProperty]
    public Int32 Color { get; set; }

    protected override void Dispose(bool disposing)
    {
    }

    public override void Import(LabURI package, string? variant, Int32? layoutId)
    {
    }

    public override ITwinItem Export(ITwinItemFactory factory) => new BaseTwinItem(Encoding.UTF8.GetBytes(Text));
}
