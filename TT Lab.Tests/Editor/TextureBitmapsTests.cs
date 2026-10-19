using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Interfaces.Items;

namespace TT_Lab.Tests.Editor;

// The core keeps a texture's pixels, TT Lab shows them through a bitmap of its own: the same one while the texture keeps its pixels (the
// editors compare it), disposed once the texture lets go of them
public sealed class TextureBitmapsTests
{
    private static Texture Owner() => new()
    {
        Package = new LabURI("res://Test"), InvariantName = "Wood", Alias = "Wood",
        PixelFormat = ITwinTexture.TexturePixelFormat.PSMCT32, TextureFunction = ITwinTexture.TextureFunction.MODULATE
    };

    private static uint PixelAt(Bitmap bitmap, int x, int y)
    {
        var pixel = new uint[1];
        var handle = GCHandle.Alloc(pixel, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(x, y, 1, 1), handle.AddrOfPinnedObject(), 4, 4);
        }
        finally
        {
            handle.Free();
        }

        return pixel[0];
    }

    // A disposed bitmap has nothing left to read (Avalonia's reference assemblies leave out what would tell)
    private static bool IsDisposed(Bitmap bitmap)
    {
        try
        {
            _ = bitmap.PixelSize;
            return false;
        }
        catch (Exception exception) when (exception is NullReferenceException or ObjectDisposedException)
        {
            return true;
        }
    }

    [AvaloniaFact]
    public void ATextureShowsItsPixelsThroughOneBitmap()
    {
        var data = TextureData.FromPixels(Owner(), [0xFF102030, 0xFF405060, 0xFF708090, 0xFFA0B0C0], 2, 2);

        var bitmap = TextureBitmaps.Of(data)!;

        Assert.Same(bitmap, TextureBitmaps.Of(data));
        Assert.Equal(new PixelSize(2, 2), bitmap.PixelSize);
        Assert.Equal(0xFF405060u, PixelAt(bitmap, 1, 0));
        Assert.Equal(0xFF708090u, PixelAt(bitmap, 0, 1));
        Assert.Null(TextureBitmaps.Of(new TextureData(Owner())));
        Assert.Null(TextureBitmaps.Of(null));
    }

    [AvaloniaFact]
    public void DisposingATextureDisposesItsBitmap()
    {
        var data = TextureData.CreateSolidColor(Owner(), 16, 0xFF204060);
        var bitmap = TextureBitmaps.Of(data)!;
        Assert.False(IsDisposed(bitmap));

        data.Dispose();

        Assert.True(IsDisposed(bitmap));
        Assert.Null(TextureBitmaps.Of(data));
    }

    // Read again from its game item, the texture has another pixel array: the bitmap of the one before goes as it's read, like the
    // texture's own bitmap did, and another one shows the new pixels
    [AvaloniaFact]
    public void ATexturesNewPixelsGetANewBitmap()
    {
        var owner = Owner();
        var item = (ITwinTexture)TextureData.CreateSolidColor(owner, 16, 0xFF204060).Export(new PS2ItemFactory());
        var data = new TextureData(owner, item);
        data.Import(LabURI.Empty, null, null);
        var before = TextureBitmaps.Of(data)!;

        data.Import(LabURI.Empty, null, null);

        Assert.True(IsDisposed(before));
        var after = TextureBitmaps.Of(data)!;
        Assert.NotSame(before, after);
        Assert.False(IsDisposed(after));
        Assert.Equal(new PixelSize(16, 16), after.PixelSize);
        Assert.Same(after, TextureBitmaps.Of(data));
    }
}
