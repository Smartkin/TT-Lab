using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TT_Lab.Assets.Overrides;

namespace TT_Lab.Assets;

/// <summary>
/// The kinds of files assets keep their data in, what TT Lab follows other programs writing (the project's watcher): every asset type's
/// data file's extension (a type's own <c>DataExt</c>, read off one of it made with its constructor without parameters) and its sidecars'
/// (<see cref="IAsset.SidecarExtensions"/>), and the project's override files. Worked out again when a plugin registers its types and when
/// they're taken back (<see cref="TypeKeys.Registered"/>, <see cref="TypeKeys.Revoked"/>)
/// </summary>
internal static class AssetFileKinds
{
    private static volatile IReadOnlySet<string>? _extensions;
    // Worked out with the extensions, again whenever they are
    private static volatile IReadOnlyDictionary<Type, IReadOnlyList<string>> _sidecars = new Dictionary<Type, IReadOnlyList<string>>();

    static AssetFileKinds()
    {
        TypeKeys.Registered += _ => _extensions = null;
        TypeKeys.Revoked += _ => _extensions = null;
    }

    /// <summary>
    /// The extensions, with their dot, in any case
    /// </summary>
    public static IReadOnlySet<string> Extensions => _extensions ??= Find();

    /// <summary>
    /// The sidecars' extensions an asset of the type keeps (<see cref="IAsset.SidecarExtensions"/>), none for a type TT Lab doesn't know
    /// </summary>
    public static IReadOnlyList<string> SidecarExtensionsOf(Type assetType)
    {
        _extensions ??= Find();
        return _sidecars.GetValueOrDefault(assetType) ?? [];
    }

    /// <summary>
    /// Whether the path is of a kind of file assets keep their data in
    /// </summary>
    public static bool IsDataFile(string path) => Extensions.Contains(Path.GetExtension(path));

    private static IReadOnlySet<string> Find()
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { OverrideFile.Extension };
        var sidecars = new Dictionary<Type, IReadOnlyList<string>>();
        foreach (var type in TypeKeys.AssetTypes)
        {
            try
            {
                // A type without the constructor (a disc file) keeps no data file of its own
                if (type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes) is not { } constructor)
                {
                    continue;
                }

                var asset = (IAsset)constructor.Invoke(null);
                asset.InvariantName = "data";
                if (Path.GetExtension(asset.Data) is { Length: > 0 } extension)
                {
                    extensions.Add(extension);
                }

                if (asset.SidecarExtensions.Count > 0)
                {
                    sidecars[type] = asset.SidecarExtensions.ToList();
                    extensions.UnionWith(asset.SidecarExtensions);
                }
            }
            catch (Exception exception) when (exception is TargetInvocationException or MemberAccessException or InvalidOperationException or NotSupportedException)
            {
                Log.WriteLine($"TT Lab couldn't tell what files {TypeKeys.KeyOf(type)} keeps its data in: {exception.Message}", Log.LogType.Debug);
            }
        }

        _sidecars = sidecars;
        return extensions;
    }
}
