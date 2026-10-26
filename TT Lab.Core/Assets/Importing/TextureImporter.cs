using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets.Graphics;

namespace TT_Lab.Assets.Importing;

// A picture (PNG, JPEG or BMP, read unpremultiplied) as a texture's: its sides powers of two of 8 to 256 pixels. The texture editor's Replace
// reads it the same way
internal sealed class TextureImporter : AssetImporter
{
    public const string ImporterId = "tt-lab.import.texture";

    public override string Id => ImporterId;

    public override string Name => "Picture";

    public override IReadOnlyList<string> Extensions { get; } = [".png", ".jpg", ".jpeg", ".bmp"];

    public override Type AssetType => typeof(Texture);

    public override bool CanCreate => true;

    public override bool CanReplace => true;

    // The texture data of the picture, refused when it doesn't read or the game can't take its size
    public static TextureData Read(IAsset owner, string file)
    {
        TextureData data;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read);
            data = TextureData.FromPng(owner, stream);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            throw new ImportException($"Couldn't read the image: {exception.Message}", exception);
        }

        if (data.Width > TextureData.MaxGameSize || data.Height > TextureData.MaxGameSize || !BitOperations.IsPow2(data.Width) || !BitOperations.IsPow2(data.Height)
            || data.Width < 8 || data.Height < 8)
        {
            throw new ImportException($@"Image is not compatible. Provided image dimensions: {data.Width:N0}x{data.Height:N0}
                * Width and height can't exceed 256 pixels
                * Width and height have to be a power of 2
                * Width and height can't be less than 8 pixels");
        }

        return data;
    }

    public override Task CreateAsync(ImportCreation creation, CancellationToken cancellationToken)
    {
        creation.Asset.SetData(Read(creation.Asset, creation.File));
        return Task.CompletedTask;
    }

    public override Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        asset.SetData(Read(asset, file));
        asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        return Task.CompletedTask;
    }
}

// A texture's picture as a PNG
internal sealed class TextureExporter : AssetExporter
{
    public override string Id => "tt-lab.export.texture";

    public override string Name => "PNG picture";

    public override string Extension => ".png";

    public override bool AppliesTo(IAsset asset) => asset is Texture;

    public override Task ExportAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        byte[] png;
        using (new AssetDataScope())
        {
            png = asset.GetData<TextureData>().GetPngBytes();
        }

        return File.WriteAllBytesAsync(file, png, cancellationToken);
    }
}
