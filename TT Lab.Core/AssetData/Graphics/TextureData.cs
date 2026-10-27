using Newtonsoft.Json;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SkiaSharp;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;

namespace TT_Lab.AssetData.Graphics;

[Editable(Caption = "Texture Editor", Editor = EditorKeys.Texture, Orientation = EditorOrientation.Top)]
internal class TextureData : AbstractAssetData
{
    public TextureData(IAsset asset) : base(asset)
    {
    }

    public TextureData(IAsset asset, ITwinTexture texture) : this(asset)
    {
        SetTwinItem(texture);
    }

    // The exact pixels (ARGB, top row first), which TT Lab shows through bitmaps of its own (TextureBitmaps): Avalonia's bitmaps lose the
    // color of fully transparent pixels, which filtering blends into the edges of what the texture draws
    private UInt32[]? _pixels;

    public Int32 Width { get; private set; }

    public Int32 Height { get; private set; }

    public Boolean HasPixels => _pixels != null;

    // The pixels are let go of, replaced or the data disposed: what was made of them (TT Lab's bitmaps, in native memory) goes with them
    internal event Action<TextureData>? PixelsReleased;

    public Byte[] GetPngBytes()
    {
        return EncodePng(GetPixels(), Width, Height);
    }

    // The picture's size and pixels, not the PNG they're kept in
    internal override Byte[] GetFingerprint()
    {
        if (!HasPixels && IsTwinItemValid())
        {
            Import(LabURI.Empty, null, null);
        }

        var pixels = GetPixels();
        var fingerprint = new Byte[8 + pixels.Length * 4];
        BitConverter.TryWriteBytes(fingerprint.AsSpan(0, 4), Width);
        BitConverter.TryWriteBytes(fingerprint.AsSpan(4, 4), Height);
        MemoryMarshal.AsBytes(pixels.AsSpan()).CopyTo(fingerprint.AsSpan(8));
        return fingerprint;
    }

    public static TextureData FromPng(IAsset owner, Stream png)
    {
        var textureData = new TextureData(owner);
        var (pixels, width, height) = DecodePng(png);
        textureData.SetPixels(pixels, width, height);
        return textureData;
    }

    /// <summary>
    /// A texture of the pixels (ARGB, top row first), which it keeps
    /// </summary>
    public static TextureData FromPixels(IAsset owner, UInt32[] pixels, Int32 width, Int32 height)
    {
        var textureData = new TextureData(owner);
        textureData.SetPixels(pixels, width, height);
        return textureData;
    }

    /// <summary>
    /// The biggest size the game's textures come in
    /// </summary>
    public const Int32 MaxGameSize = 256;

    /// <summary>
    /// The texture at a size the game takes: a power of two of 16 to <see cref="MaxGameSize"/> on each side, the closest to the size it
    /// has. The texture itself when it already is one
    /// </summary>
    public TextureData ResizedForTheGame()
    {
        var width = GameSize(Width);
        var height = GameSize(Height);
        if (width == Width && height == Height)
        {
            return this;
        }

        var resized = new TextureData(Owner);
        resized.SetPixels(Resample(GetPixels(), Width, Height, width, height), width, height);
        return resized;
    }

    private static Int32 GameSize(Int32 size)
    {
        return Math.Clamp(1 << (Int32)Math.Round(Math.Log2(Math.Max(size, 1))), 16, MaxGameSize);
    }

    internal static UInt32[] Resample(UInt32[] pixels, Int32 width, Int32 height, Int32 newWidth, Int32 newHeight)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var result = new UInt32[newWidth * newHeight];
        var sourceHandle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        var resultHandle = GCHandle.Alloc(result, GCHandleType.Pinned);
        try
        {
            using var source = new SKBitmap();
            source.InstallPixels(info, sourceHandle.AddrOfPinnedObject(), info.RowBytes);
            var targetInfo = new SKImageInfo(newWidth, newHeight, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var target = new SKBitmap();
            target.InstallPixels(targetInfo, resultHandle.AddrOfPinnedObject(), targetInfo.RowBytes);
            if (!source.ScalePixels(target, SKFilterQuality.High))
            {
                throw new InvalidOperationException($"Couldn't resize a {width}x{height} texture to {newWidth}x{newHeight}");
            }
        }
        finally
        {
            sourceHandle.Free();
            resultHandle.Free();
        }

        return result;
    }

    public static TextureData Copy(IAsset owner, TextureData source)
    {
        var textureData = new TextureData(owner);
        textureData.SetPixels((UInt32[])source.GetPixels().Clone(), source.Width, source.Height);
        return textureData;
    }

    private void SetPixels(UInt32[] pixels, Int32 width, Int32 height)
    {
        _pixels = pixels;
        Width = width;
        Height = height;
    }

    // ARGB, top row first
    internal UInt32[] GetPixels()
    {
        return _pixels ?? throw new InvalidOperationException("The texture has no pixels");
    }

    // PNGs go through Skia as they are, Avalonia premultiplies the alpha of the ones it loads and saves which darkens every partly transparent pixel
    internal static (UInt32[] Pixels, Int32 Width, Int32 Height) DecodePng(Stream stream)
    {
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Not an image");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var pixels = new UInt32[info.Width * info.Height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var result = codec.GetPixels(info, handle.AddrOfPinnedObject());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                throw new InvalidDataException($"Couldn't decode the image: {result}");
            }
        }
        finally
        {
            handle.Free();
        }

        return (pixels, info.Width, info.Height);
    }

    internal static Byte[] EncodePng(UInt32[] pixels, Int32 width, Int32 height)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var skBitmap = new SKBitmap();
            skBitmap.InstallPixels(info, handle.AddrOfPinnedObject(), info.RowBytes);
            using var data = skBitmap.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        finally
        {
            handle.Free();
        }
    }

    public static TextureData CreateSolidColor(IAsset owner, Int32 size, UInt32 argb)
    {
        var textureData = new TextureData(owner);
        var bits = new UInt32[size * size];
        Array.Fill(bits, argb);
        textureData.SetPixels(bits, size, size);
        return textureData;
    }

    internal override String GetStringified()
    {
        if (!HasPixels && IsTwinItemValid())
        {
            Import(LabURI.Empty, null, null);
        }
        using var ms = new MemoryStream(EncodePng(GetPixels(), Width, Height));
        using var br = new BinaryReader(ms);
        return new String(br.ReadChars((int)ms.Length));
    }

    protected override void Dispose(Boolean disposing)
    {
        // Disposed is already set by the time this runs. The pixels go before they're said to be let go of, so no bitmap is made of them again
        _pixels = null;
        Width = 0;
        Height = 0;
        PixelsReleased?.Invoke(this);
    }
        
    protected override void SaveInternal(string dataPath, JsonSerializerSettings? settings = null)
    {
        if (HasPixels && !Disposed)
        {
            var png = EncodePng(GetPixels(), Width, Height);
            using (WriteGuard.Check(dataPath))
            {
                File.WriteAllBytes(dataPath, png);
            }
        }
    }

    protected override void LoadInternal(String dataPath, JsonSerializerSettings? settings = null)
    {
        PixelsReleased?.Invoke(this);
        using var stream = new FileStream(dataPath, FileMode.Open, FileAccess.Read);
        var (pixels, width, height) = DecodePng(stream);
        SetPixels(pixels, width, height);
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var texture = GetTwinItem<ITwinTexture>();
        // The Xbox version's textures are compressed or kept as they are
        if (texture.TextureFormat is not (ITwinTexture.TexturePixelFormat.PSMCT32 or ITwinTexture.TexturePixelFormat.PSMT8
            or ITwinTexture.TexturePixelFormat.DXT5 or ITwinTexture.TexturePixelFormat.Raw))
        {
            return;
        }
            
        var width = (Int32)Math.Pow(2, texture.ImageWidthPower);
        var height = (Int32)Math.Pow(2, texture.ImageHeightPower);
        texture.CalculateData();
        
        var bits = new UInt32[width * height];
        for (var i = 0; i < bits.Length; ++i)
        {
            bits[i] = texture.Colors[i].ToARGB();
        }

        PixelsReleased?.Invoke(this);
        SetPixels(bits, width, height);
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        if (!HasPixels)
        {
            return factory.GenerateTexture();
        }

        return Build(factory, GetPixels(), Width, (Texture)Owner);
    }

    // What building makes of the pixels with the texture's settings, which the texture's viewer shows level by level
    internal static ITwinTexture Build(ITwinItemFactory factory, UInt32[] pixels, Int32 width, Texture textureOwner)
    {
        var texture = factory.GenerateTexture();
        var fun = textureOwner.TextureFunction;
        var format = textureOwner.PixelFormat;
        var tex = pixels.Select(argb => new Twinsanity.TwinsanityInterchange.Common.Color((Byte)(argb >> 16), (Byte)(argb >> 8), (Byte)argb, (Byte)(argb >> 24))).ToList();
        texture.FromBitmap(tex, width, fun, format, textureOwner.GenerateMipmaps);
        if (!textureOwner.ReservesMemory && format is ITwinTexture.TexturePixelFormat.PSMT8 or ITwinTexture.TexturePixelFormat.PSMCT32)
        {
            texture.ReservedBlocks = new Byte[2];
        }

        if (textureOwner.Leftovers != null)
        {
            texture.Leftovers = textureOwner.Leftovers;
        }

        return texture;
    }
}