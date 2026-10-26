using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.AssetData;
using TT_Lab.Assets.Importing;

namespace TT_Lab.Assets.Raw;

// A file's bytes in place of a raw item's, written back into its chunk's files from then on
internal sealed class RawItemImporter : AssetImporter
{
    public const string ImporterId = "tt-lab.import.raw-item";

    public override string Id => ImporterId;

    public override string Name => "Raw bytes";

    public override IReadOnlyList<string> Extensions { get; } = [".bin"];

    public override Type AssetType => typeof(RawItem);

    public override bool CanReplace => true;

    public override async Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        Byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(file, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ImportException($"Couldn't read {Path.GetFileName(file)}: {exception.Message}", exception);
        }

        var item = (RawItem)asset;
        ((IAsset)item).GetData<RawItemData>().Replace(bytes);
        item.WrittenBack = true;
        item.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
    }
}

// A raw item's bytes as a file, what its decoded model was edited to included
internal sealed class RawItemExporter : AssetExporter
{
    public override string Id => "tt-lab.export.raw-item";

    public override string Name => "Raw bytes";

    public override string Extension => ".bin";

    public override bool AppliesTo(IAsset asset) => asset is RawItem;

    public override Task ExportAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        Byte[] bytes;
        using (new AssetDataScope())
        {
            bytes = asset.GetData<RawItemData>().GetBytes();
        }

        return File.WriteAllBytesAsync(file, bytes, cancellationToken);
    }
}
