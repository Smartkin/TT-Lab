using System;
using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using TT_Lab.Assets;
using TT_Lab.Plugins;

namespace TT_Lab.Util;

/// <summary>
/// The icon an asset is shown with (its project tree row, its tab, the Create Asset dialogue, the chunk's resources, the folder picker, Open
/// Asset): the one registered for its class or the nearest of its base classes with one, else TT Lab's icon its
/// <see cref="IAsset.IconPath"/> names
/// </summary>
public static class AssetIcons
{
    private static readonly ConcurrentDictionary<Type, Func<IAsset, Bitmap>> Icons = new();

    static AssetIcons()
    {
        ExtensionLedger.AddRegistry(nameof(AssetIcons), key => Icons.TryRemove((Type)key, out _));
    }

    /// <summary>
    /// The icon of the class's assets and of its subclasses', unless one of those has its own, the last one registered for a class being its.
    /// It's asked for on the UI thread whenever an asset is shown, so it keeps the bitmaps it gives. A plugin's icon (its type's or its
    /// function's) is its own, it can't take the place of one TT Lab or another plugin has; one that throws is logged once, its assets get the
    /// icon of their <see cref="IAsset.IconPath"/>. Call it from the editor part's entry point
    /// </summary>
    /// <example>
    /// The sample plugin's note icon, a picture of its editor assembly (<c>&lt;AvaloniaResource Include="Assets/note.png" /&gt;</c>):
    /// <code>
    /// private static readonly Lazy&lt;Bitmap&gt; Icon = new(() => new Bitmap(AssetLoader.Open(new Uri("avares://TtLab.Samples.Notes.Editor/Assets/note.png"))));
    ///
    /// AssetIcons.Register&lt;Note&gt;(_ => Icon.Value);
    /// </code>
    /// </example>
    /// <param name="icon">The icon of an asset, the same bitmap each time</param>
    /// <exception cref="ArgumentException">The type is an interface: icons go by an asset's class and its base classes</exception>
    public static void Register<TAsset>(Func<TAsset, Bitmap> icon) where TAsset : IAsset
    {
        ArgumentNullException.ThrowIfNull(icon);
        if (typeof(TAsset).IsInterface)
        {
            throw new ArgumentException($"{typeof(TAsset).Name} is an interface: an asset's icon goes by its class and its base classes, register a class");
        }

        // A plugin's icon (its type's or its function's) is its own, it can't take the place of one TT Lab or another plugin has. One that
        // throws is logged once, its assets get the icon of their IconPath
        var owner = ExtensionLedger.OwnerOf(typeof(TAsset), icon);
        if (ExtensionLedger.Claim(nameof(AssetIcons), typeof(TAsset), owner, typeof(TAsset).Name))
        {
            Icons[typeof(TAsset)] = asset => PluginCallbacks.Call(owner, $"the icon of {typeof(TAsset).Name}", () => icon((TAsset)asset), () => IconPathOf(asset));
        }
    }

    internal static Bitmap Of(IAsset asset)
    {
        for (var type = asset.GetType(); type != null; type = type.BaseType)
        {
            if (Icons.TryGetValue(type, out var icon))
            {
                return icon(asset);
            }
        }

        return IconPathOf(asset);
    }

    private static Bitmap IconPathOf(IAsset asset) => UiUtils.GetLabIcon(System.IO.Path.GetFileNameWithoutExtension(asset.IconPath));
}
