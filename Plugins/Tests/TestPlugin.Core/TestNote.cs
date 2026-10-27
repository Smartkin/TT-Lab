using System;
using System.Text;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TestPlugin.Core;

// An asset type of a plugin: a note of text kept as JSON data, which a chunk having it writes into the scenery's item the game never reads (a
// default chunk, which has no scenery file, into an item of its own)
public sealed class TestNote : SerializableAsset
{
    public const UInt32 DefaultChunkItem = 0x7F;

    public override UInt32 Section => 0;

    public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
    {
        if (factory.Chunk is not { } chunk)
        {
            return;
        }

        var slot = chunk.IsDefault ? new ChunkSlot(ChunkFile.Resources, [], DefaultChunkItem) : ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM);
        ChunkSlots.Put(chunk, this, slot, GetData().Export(factory));
    }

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
    [Editable]
    public string Text { get; set; } = string.Empty;

    [JsonProperty]
    [Editable]
    public Int32 Color { get; set; }

    // Read while the note has text, by the plugin's own rule, and captioned by its own attribute
    [JsonProperty]
    [Editable]
    [ReadWhen(typeof(ShadeRead), nameof(Text))]
    [NoteRemark("Shading", Hint = "How dark the note's marker is")]
    public Int32 Shade { get; set; }

    protected override void Dispose(bool disposing)
    {
    }

    public override void Import(LabURI package, string? variant, Int32? layoutId)
    {
    }

    public override ITwinItem Export(ITwinItemFactory factory) => new BaseTwinItem(Encoding.UTF8.GetBytes(Text));
}

// A read rule of the plugin's: a note saying "throw" makes it throw, what a plugin's rule throwing costs
public sealed class ShadeRead : ReadRule<TestNoteData>
{
    protected override Boolean IsRead(TestNoteData owner) => owner.Text == "throw" ? throw new InvalidOperationException("The note says throw") : owner.Text.Length > 0;
}

// An attribute of the plugin's, its data alone: what it does to the editors of the properties it's on is the editor part's
// (EditorAttributeAppliers), like what TT Lab's own do
public sealed class NoteRemarkAttribute : EditorParamWrapperBaseAttribute
{
    public NoteRemarkAttribute(string caption)
    {
        Caption = caption;
    }

    public string Caption { get; }

    public string? Hint { get; init; }

    public bool Hidden { get; init; }
}

// A type of the core part the editor part shows every property of, giving it attributes the core part can't name (ForeignPropertyAttributes):
// its stamp follows its label
public sealed class NoteMark
{
    public string Label { get; set; } = string.Empty;

    public Int32 Stamp { get; set; }
}
