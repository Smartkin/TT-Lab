using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Importing;

namespace TT_Lab.AssetData.Global;

/// <summary>
/// A PSM's picture: its parts (PTCs) read, each with its texture and the name its material has in the game, put together the way the game
/// shows them (<see cref="PsmLayout"/>), the right way up. A picture of tiles gets replaced whole or a tile at a time, Icons.psm's icons one
/// at a time. Replacing puts the pixels into the parts' texture assets and saves them, which no history can undo, like a font's pages
/// </summary>
internal sealed class PsmParts
{
    internal sealed record Part(int Index, string Name, LabURI Texture, PsmPartPlace Place);

    private PsmParts(PsmLayout layout, IReadOnlyList<Part> parts, UInt32[] pixels)
    {
        Layout = layout;
        Parts = parts;
        Pixels = pixels;
    }

    public PsmLayout Layout { get; }

    public IReadOnlyList<Part> Parts { get; }

    /// <summary>
    /// The picture's pixels (ARGB, top row first)
    /// </summary>
    public UInt32[] Pixels { get; }

    /// <summary>
    /// The PSM's picture, the PSM's own name (without the variation the disc's path makes part of) telling the game's icons apart
    /// </summary>
    public static PsmParts Of(IAsset psm) => Read(psm.InvariantName, psm.GetData<PSMData>().PTCs);

    /// <summary>
    /// The picture of the PTCs of a PSM of the name. A part that doesn't read is told and left empty
    /// </summary>
    public static PsmParts Read(string psmName, IReadOnlyList<LabURI> ptcs)
    {
        var assetManager = AssetManager.Get();
        var names = new List<string>();
        var textures = new List<LabURI>();
        var pixels = new List<UInt32[]?>();
        var sizes = new List<(int Width, int Height)>();
        for (var i = 0; i < ptcs.Count; i++)
        {
            try
            {
                var part = assetManager.GetAssetData<PTCData>(ptcs[i]);
                var texture = assetManager.GetAssetData<TextureData>(part.TextureID);
                names.Add(part.MaterialID != LabURI.Empty && assetManager.DoesAssetExist(part.MaterialID) ? assetManager.GetAssetData<MaterialData>(part.MaterialID).Name : string.Empty);
                textures.Add(part.TextureID);
                pixels.Add(texture.HasPixels ? texture.GetPixels() : null);
                sizes.Add(texture.HasPixels ? (texture.Width, texture.Height) : (0, 0));
            }
            catch (Exception exception)
            {
                Log.WriteLine($"Couldn't read part {i + 1} of the PSM: {exception.Message}", Log.LogType.Warning);
                names.Add(string.Empty);
                textures.Add(LabURI.Empty);
                pixels.Add(null);
                sizes.Add((0, 0));
            }
        }

        var layout = PsmLayout.Of(psmName, sizes);
        var parts = layout.Parts.Select(place => new Part(place.Index, string.IsNullOrEmpty(names[place.Index]) ? $"Part {place.Index + 1}" : names[place.Index],
            textures[place.Index], place)).ToList();
        return new PsmParts(layout, parts, layout.Compose(pixels));
    }

    /// <summary>
    /// The picture as a PNG, what <see cref="ReplacePicture"/> takes back
    /// </summary>
    public byte[] PicturePng() => TextureData.EncodePng(Pixels, Layout.Width, Layout.Height);

    /// <summary>
    /// A part the right way up as a PNG, what <see cref="ReplacePart"/> takes back
    /// </summary>
    public byte[] PartPng(int index)
    {
        var place = Parts[index].Place;
        return TextureData.EncodePng(PsmLayout.Flip(Layout.Cut(Pixels, index), place.Width, place.Height), place.Width, place.Height);
    }

    /// <summary>
    /// Puts an image in place of the whole picture, resized to it when it's another size, every tile's texture asset gets its part. Refused
    /// (<see cref="ImportException"/>) for a PSM whose parts are pictures of their own and an image that doesn't read
    /// </summary>
    public void ReplacePicture(Stream image)
    {
        if (!Layout.IsPicture)
        {
            throw new ImportException("The PSM's parts are pictures of their own, they're replaced one at a time");
        }

        var pixels = Decode(image, Layout.Width, Layout.Height, "picture");
        for (var i = 0; i < Parts.Count; i++)
        {
            SetPart(Parts[i], Layout.Cut(pixels, i));
        }
    }

    /// <summary>
    /// Puts an image in place of a part, resized to it when it's another size
    /// </summary>
    public void ReplacePart(int index, Stream image)
    {
        var part = Parts[index];
        SetPart(part, PsmLayout.Flip(Decode(image, part.Place.Width, part.Place.Height, "part"), part.Place.Width, part.Place.Height));
    }

    private static UInt32[] Decode(Stream image, int width, int height, string what)
    {
        try
        {
            var (decoded, decodedWidth, decodedHeight) = TextureData.DecodePng(image);
            if (decodedWidth == width && decodedHeight == height)
            {
                return decoded;
            }

            Log.WriteLine($"The {decodedWidth}x{decodedHeight} image was resized to the {what}'s {width}x{height}");
            return TextureData.Resample(decoded, decodedWidth, decodedHeight, width, height);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            throw new ImportException($"Couldn't read the image: {exception.Message}", exception);
        }
    }

    private static void SetPart(Part part, UInt32[] pixels)
    {
        if (part.Texture == LabURI.Empty)
        {
            return;
        }

        var texture = AssetManager.Get().GetAsset(part.Texture);
        texture.SetData(TextureData.FromPixels(texture, pixels, part.Place.Width, part.Place.Height));
        texture.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
    }
}
