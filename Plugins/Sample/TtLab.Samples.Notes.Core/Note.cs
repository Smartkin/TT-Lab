using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TtLab.Samples.Notes;

// A note: text a modder leaves in a chunk, placed in its scene, or in a package's folder. TT Lab registers the type as it loads the core part
// (its type key is its full name), and its data kept as JSON is all TT Lab needs to save it, keep a game's chunk's notes as the project's
// additions, index its links, rewrite them when what they link to moves and carry notes in mods
public sealed class Note : SerializableAsset
{
    // A note is no file of the game: in a global package's Startup, Extras or Language folder, whose assets are the game's files, the build
    // writes none of it (an export writing nothing failed the build, which recorded the file it hadn't written)
    public Note()
    {
        SkipExport = true;
    }

    // A note is no item of the game's sections: it puts its chunk's notes into a slot of its own (ResolveChunkResources)
    public override UInt32 Section => 0;

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData!.Disposed)
        {
            AssetData = new NoteData(this);
            AssetData.Load(DataLoadPath);
        }

        return AssetData;
    }

    // A chunk's notes go into its scenery's unused item 3 (ChunkSlots: the game never reads it). A slot has one writer, so the chunk's first
    // note writes every note of it; the default chunk has no scenery file and takes none
    public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
    {
        if (factory.Chunk is not { Scenery: not null } chunk)
        {
            return;
        }

        var notes = NotesText.NotesOf(chunk.Chunk);
        if (notes.Count == 0 || notes[0] != this)
        {
            return;
        }

        ChunkSlots.Put(chunk, this, NotesText.Slot, new BaseTwinItem(NotesText.Encode(notes)));
    }
}

[ReferencesAssets]
public sealed class NoteData : AbstractAssetData
{
    // The color's editor by its key, which the editor part registers: the core part can't name a type of TT Lab's editor
    public const string ColorEditor = NotesCore.PluginId + "/color";

    public const UInt32 DefaultColor = 0xF7D354;

    [JsonConstructor]
    public NoteData() : base(null!)
    {
    }

    public NoteData(IAsset owner) : base(owner)
    {
    }

    [JsonProperty]
    [Editable]
    public string Text { get; set; } = string.Empty;

    // Red, green and blue (0xRRGGBB), the marker's in the scene
    [JsonProperty]
    [Editable(Editor = ColorEditor)]
    public UInt32 Color { get; set; } = DefaultColor;

    // Where its marker stands in its chunk's scene, which the gizmo moves
    [JsonProperty]
    [Editable]
    public Vector3 Position { get; set; } = new();

    // What the note is about: links, so Find usages lists the note, moving and Replace everywhere rewrite them and deleting what they link to
    // takes them out of the list
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [Editable]
    [OnReferenceDeleted(DeletedReferenceAction.Remove)]
    public List<LabURI> Links { get; set; } = [];

    protected override void Dispose(bool disposing)
    {
    }

    // Notes aren't in the game's files, nothing unpacks one
    public override void Import(LabURI package, string? variant, Int32? layoutId)
    {
    }

    // The note alone the way its chunk's slot has it
    public override ITwinItem Export(ITwinItemFactory factory) => new BaseTwinItem(Encoding.UTF8.GetBytes(NotesText.Block(GetOwner().Alias, Text)));
}
