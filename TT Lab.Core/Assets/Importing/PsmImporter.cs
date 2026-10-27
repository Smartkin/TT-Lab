using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.AssetData.Global;
using TT_Lab.Assets.Global;

namespace TT_Lab.Assets.Importing;

// A picture in place of a PSM's whole picture, resized to it (PsmParts): its tiles' textures get their parts and are saved. The game's
// icons are pictures of their own, which the PSM's editor replaces one at a time
internal sealed class PsmImporter : AssetImporter
{
    public const string ImporterId = "tt-lab.import.psm-picture";

    public override string Id => ImporterId;

    public override string Name => "Picture";

    public override IReadOnlyList<string> Extensions { get; } = [".png", ".jpg", ".jpeg", ".bmp"];

    public override Type AssetType => typeof(PSM);

    public override bool CanReplace => true;

    public override Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        var picture = PsmParts.Of(asset);
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read);
            picture.ReplacePicture(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ImportException($"Couldn't read the image: {exception.Message}", exception);
        }

        return Task.CompletedTask;
    }
}

// A PSM's picture as a PNG: its tiles put together the right way up, the icons on a sheet
internal sealed class PsmExporter : AssetExporter
{
    public override string Id => "tt-lab.export.psm-picture";

    public override string Name => "PNG picture";

    public override string Extension => ".png";

    public override bool AppliesTo(IAsset asset) => asset is PSM;

    public override Task ExportAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        byte[] png;
        using (new AssetDataScope())
        {
            png = PsmParts.Of(asset).PicturePng();
        }

        return File.WriteAllBytesAsync(file, png, cancellationToken);
    }
}
