using System.Text;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Raw;
using TT_Lab.Plugins;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Enumerations;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Plugins;

// The test plugin's format reads the scenery's unused item 3 (where its notes go) as a note's text: a raw item of the slot shows as its model,
// an edit of the model is written into its bytes and back into the chunk's files, and a note of the plugin and a raw item writing that slot
// are refused naming both
[Collection(PluginCollection.Name)]
public sealed class RawItemFormatTests(LoadedTestPlugin plugin) : IDisposable
{
    private const string Beach = "levels/earth/beach";

    private static readonly ChunkSlot NotesSlot = ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM);

    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private RawItem AddRaw(Package package, ChunkSlot slot, string text)
    {
        var item = new RawItem(package.URI, Beach, slot, GamePlatform.PS2, Encoding.UTF8.GetBytes(text));
        item.RegenerateLinks();
        _project.AssetManager.AddAsset(item);
        return item;
    }

    [Fact]
    public void ThePluginsFormatShowsARawItemAsItsModelAndItsEditIsWrittenBack()
    {
        var format = RawItemFormats.For(NotesSlot, GamePlatform.PS2)!;
        Assert.Equal("tests.core/note-text", format.Id);
        Assert.Same(plugin.Core.Info, ExtensionLedger.OwnerOfKey(nameof(RawItemFormats), format.Id));
        Assert.Null(RawItemFormats.For(ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_2_ITEM), GamePlatform.PS2));
        var note = AddRaw(_project.Project.Ps2Package, NotesSlot, "Under the palm");
        var other = AddRaw(_project.Project.Ps2Package, ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_2_ITEM), "Not a note");
        _project.Project.Serialize();

        Assert.Null(((IAsset)other).GetData<RawItemData>().Decoded);
        var data = ((IAsset)note).GetData<RawItemData>();
        var model = data.Decoded!;
        Assert.Equal("NoteText", model.GetType().Name);
        Assert.Same(plugin.Core.CoreAssembly, model.GetType().Assembly);
        var text = model.GetType().GetProperty("Text")!;
        Assert.Equal("Under the palm", text.GetValue(model));

        // Saved as it was read, it stays as it is
        note.Save();
        Assert.False(note.WrittenBack);

        text.SetValue(model, "Behind the crate");
        Assert.Equal("Behind the crate", Encoding.UTF8.GetString(data.GetBytes()));
        note.Save();

        Assert.True(note.WrittenBack);
        Assert.Equal("Behind the crate", File.ReadAllText(note.FullDataPath));
        note.UnloadData();
        var read = ((IAsset)note).GetData<RawItemData>().Decoded!;
        Assert.Equal("Behind the crate", read.GetType().GetProperty("Text")!.GetValue(read));
    }

    // A note of the plugin goes into the slot of a raw item that's written back: one writer a slot
    [Fact]
    public void APluginsAssetAndARawItemOfOneSlotAreRefusedNamingBoth()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (_, levels) = chunks.Make("beach");
        var raw = AddRaw(chunks.Package, NotesSlot, "Under the palm");
        raw.WrittenBack = true;
        var note = _project.Add((SerializableAsset)Activator.CreateInstance(plugin.Core.CoreAssembly!.GetType("TestPlugin.Core.TestNote")!)!, "Note", package: chunks.Package);
        var data = (AbstractAssetData)Activator.CreateInstance(plugin.Core.CoreAssembly!.GetType("TestPlugin.Core.TestNoteData")!, (IAsset)note)!;
        data.GetType().GetProperty("Text")!.SetValue(data, "Behind the crate");
        note.SetData(data);
        levels["beach"].ChunkResources.AddRange([raw.URI, note.URI]);
        chunks.Saved();

        var failed = Assert.Throws<AggregateException>(() => _project.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));

        var refused = Assert.IsType<BuildException>(Assert.Single(failed.InnerExceptions));
        Assert.Equal("Note of beach", refused.What);
        Assert.Equal($"{raw.Name} puts {NotesSlot} already, a slot has one writer", refused.InnerException!.Message);
    }
}
