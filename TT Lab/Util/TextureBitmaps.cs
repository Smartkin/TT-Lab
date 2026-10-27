using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using TT_Lab.AssetData.Graphics;

namespace TT_Lab.Util;

/// <summary>
/// Bitmaps of pixels as they are, not premultiplied: the core keeps a texture's pixels (<see cref="TextureData"/>), the editors show them
/// through these
/// </summary>
internal static class TextureBitmaps
{
    // A texture's bitmap and the pixel array it was made of
    private sealed class Shown
    {
        public uint[]? Pixels;
        public Bitmap? Bitmap;
        public bool Follows;

        public void Release(TextureData texture)
        {
            lock (this)
            {
                Bitmap?.Dispose();
                Bitmap = null;
                Pixels = null;
            }
        }
    }

    private static readonly ConditionalWeakTable<TextureData, Shown> Bitmaps = new();

    // The same bitmap while the texture keeps the same pixel array, disposed once it lets go of it (replaced, the data disposed) or has
    // another one; null without pixels
    public static Bitmap? Of(TextureData? texture)
    {
        if (texture is not { HasPixels: true })
        {
            return null;
        }

        var shown = Bitmaps.GetValue(texture, _ => new Shown());
        lock (shown)
        {
            if (!shown.Follows)
            {
                texture.PixelsReleased += shown.Release;
                shown.Follows = true;
            }

            if (!texture.HasPixels)
            {
                return null;
            }

            var pixels = texture.GetPixels();
            if (shown.Bitmap == null || !ReferenceEquals(shown.Pixels, pixels))
            {
                shown.Bitmap?.Dispose();
                shown.Bitmap = Create(pixels, texture.Width, texture.Height);
                shown.Pixels = pixels;
            }

            return shown.Bitmap;
        }
    }

    // ARGB, top row first
    public static Bitmap Create(uint[] pixels, int width, int height)
    {
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, handle.AddrOfPinnedObject(), new PixelSize(width, height), new Vector(96, 96), width * 4);
        }
        finally
        {
            handle.Free();
        }
    }
}
