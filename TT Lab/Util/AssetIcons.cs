using System;
using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using TT_Lab.Assets;

namespace TT_Lab.Util;

// The icon an asset is shown with (its project tree row, its tab, the Create Asset dialogue, the chunk's resources, the folder picker, Open
// Asset): the one registered for its class or the nearest of its base classes with one, else TT Lab's icon its IconPath names
public static class AssetIcons
{
    private static readonly ConcurrentDictionary<Type, Func<IAsset, Bitmap>> Icons = new();

    // The icon of the class's assets and of its subclasses', unless one of those has its own, the last one registered for a class being its.
    // It's asked for whenever an asset is shown, so it keeps the bitmaps it gives. An interface is refused: icons go by an asset's class and
    // its base classes, it would never be asked for
    public static void Register<TAsset>(Func<TAsset, Bitmap> icon) where TAsset : IAsset
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (typeof(TAsset).IsInterface)
        {
            throw new ArgumentException($"{typeof(TAsset).Name} is an interface: an asset's icon goes by its class and its base classes, register a class");
        }

        Icons[typeof(TAsset)] = asset => icon((TAsset)asset);
    }

    public static Bitmap Of(IAsset asset)
    {
        for (var type = asset.GetType(); type != null; type = type.BaseType)
        {
            if (Icons.TryGetValue(type, out var icon))
            {
                return icon(asset);
            }
        }

        return UiUtils.GetLabIcon(System.IO.Path.GetFileNameWithoutExtension(asset.IconPath));
    }
}
