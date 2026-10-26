using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets;
using TT_Lab.Assets.Importing;

namespace TtLab.Samples.Notes;

// A text file as a note: a folder's Import... makes notes of .txt files where its Create Asset makes notes, Replace from file... gives a note
// the file's text (keeping its color, place and links)
public sealed class NoteTextImporter : AssetImporter
{
    public override string Id => $"{NotesCore.PluginId}/text";

    public override string Name => "Note text";

    public override IReadOnlyList<string> Extensions { get; } = [".txt"];

    public override Type AssetType => typeof(Note);

    public override bool CanCreate => true;

    public override bool CanReplace => true;

    public override async Task CreateAsync(ImportCreation creation, CancellationToken cancellationToken)
    {
        creation.Asset.SetData(new NoteData(creation.Asset) { Text = await File.ReadAllTextAsync(creation.File, cancellationToken) });
    }

    public override async Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        var text = await File.ReadAllTextAsync(file, cancellationToken);
        asset.GetData<NoteData>().Text = text;
        asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
    }
}

// A note as a text file: Export as... on a note
public sealed class NoteTextExporter : AssetExporter
{
    public override string Id => $"{NotesCore.PluginId}/text";

    public override string Name => "Note text";

    public override string Extension => ".txt";

    public override bool AppliesTo(IAsset asset) => asset is Note;

    public override Task ExportAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        return File.WriteAllTextAsync(file, asset.GetData<NoteData>().Text, cancellationToken);
    }
}
