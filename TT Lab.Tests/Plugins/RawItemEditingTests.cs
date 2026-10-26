using Avalonia.Headless.XUnit;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Raw;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using Twinsanity.TwinsanityInterchange.Enumerations;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Plugins;

// A raw item's document shows what the test plugin's format reads of it as the format's model, whose fields are edited like any value and
// written into its bytes when it's saved, which writes it back; one no format reads shows its size
[Collection(PluginCollection.Name)]
public sealed class RawItemEditingTests(LoadedEditorPlugin plugin) : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private RawItem AddRaw(UInt32 item, string text)
    {
        var raw = new RawItem(_project.Project.Ps2Package.URI, "levels/earth/beach", ChunkSlot.SceneryUnused(item), GamePlatform.PS2, System.Text.Encoding.UTF8.GetBytes(text));
        raw.RegenerateLinks();
        _project.AssetManager.AddAsset(raw);
        return raw;
    }

    [AvaloniaFact]
    public void ARawItemsDecodedModelIsEditedInItsDocumentAndWrittenBackWhenSaved()
    {
        var note = AddRaw(Constants.SCENERY_UNUSED_3_ITEM, "Under the palm");
        var other = AddRaw(Constants.SCENERY_UNUSED_2_ITEM, "Not a note");
        _project.Project.Serialize();
        // Read from their files like an editor reads them
        ((IAsset)note).GetData<RawItemData>();
        ((IAsset)other).GetData<RawItemData>();
        var document = new DocumentViewModel(note);
        document.Initialize();

        var decoded = document.PropertyGraph.Find("Root.AssetData.Decoded")!;
        Assert.Same(plugin.CoreType("NoteText"), decoded.GetValue()!.GetType());
        var editor = EditorDescRegistry.GetDesc(document, decoded).Construct();
        editor.Activator.Activate();
        Assert.Equal("Decoded", editor.Caption);
        var text = document.PropertyGraph.Find("Root.AssetData.Decoded.Text")!;
        Assert.Equal("Under the palm", text.GetValue());
        Assert.Equal("Scenery item 3", document.PropertyGraph.Find("Root.Location")!.GetValue());
        var writtenBack = Assert.IsType<BoolFieldViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.WrittenBack")!).Construct());
        writtenBack.Activator.Activate();
        Assert.False(writtenBack.CurrentValue);

        text.SetValue("Behind the crate");
        document.Save();

        Assert.True(note.WrittenBack);
        Assert.Equal("Behind the crate", File.ReadAllText(note.FullDataPath));
        // The save set it, its editor shows it
        Assert.True(writtenBack.CurrentValue);
        Assert.False(document.IsDirty);

        var otherDocument = new DocumentViewModel(other);
        otherDocument.Initialize();
        Assert.Null(otherDocument.PropertyGraph.Find("Root.AssetData.Decoded"));
        Assert.Equal(10, otherDocument.PropertyGraph.Find("Root.AssetData.Size")!.GetValue());
        document.Close();
        otherDocument.Close();
    }
}
