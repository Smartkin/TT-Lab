using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Raw;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Enumerations;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TtLab.Samples.Notes;

// What a chunk's notes are in its scenery's unused item 3: UTF-8 text, a block per note in the order the chunk lists them, its name on a
// line of its own after "# " and its text, a blank line between blocks
public static class NotesText
{
    public static readonly ChunkSlot Slot = ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM);

    public static List<Note> NotesOf(LevelChunk chunk)
    {
        var assets = AssetManager.Get();
        return chunk.ChunkResources.Where(assets.DoesAssetExist).Select(assets.GetAsset).OfType<Note>().ToList();
    }

    public static string Block(string name, string text) => $"# {name}\n{text}\n";

    public static byte[] Encode(IEnumerable<Note> notes)
    {
        return Encoding.UTF8.GetBytes(string.Join("\n", notes.Select(note => Block(note.Alias, ((NoteData)note.GetData()).Text))));
    }
}

// The slot read back as text: the inspector shows a raw item of it (a chunk of a game built with notes, unpacked again) as the notes' text,
// and saving the text puts it back into the slot
public sealed class NotesTextFormat : RawItemFormat
{
    public override string Id => $"{NotesCore.PluginId}/notes-text";

    public override string Name => "Notes";

    public override bool Reads(ChunkSlot slot, GamePlatform platform) => slot == NotesText.Slot;

    public override object Decode(ReadOnlySpan<Byte> bytes, GamePlatform platform) => new SlotNotes { Text = Encoding.UTF8.GetString(bytes) };

    public override Byte[] Encode(object model, GamePlatform platform) => Encoding.UTF8.GetBytes(((SlotNotes)model).Text);
}

public sealed class SlotNotes
{
    [Editable(Caption = "Notes")]
    public string Text { get; set; } = string.Empty;
}
