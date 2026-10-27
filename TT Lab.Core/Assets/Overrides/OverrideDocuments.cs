using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// The documents a package's layers change (<see cref="LayerDiff"/>): an asset's JSON without what makes it an asset of its package and
/// what unpacking and building work out, its data under <see cref="AssetOverrides.DataProperty"/> when the data is kept as JSON the default
/// way. Unlike a chunk's document (<see cref="AssetOverrides.GetDocument"/>) its alias and layout are values too, and so is what chunks
/// can't have values of their own of
/// </summary>
internal static class OverrideDocuments
{
    private static readonly string[] PackageIdentity =
    [
        "Type", "InvariantName", "Raw", "AdditionalPath", "FolderInPackage", "ID", "Chunk", "SkipExport", "URI", "Package", "References", "Variation",
        "RetailFingerprints", "RetailPartIds", "Extends", "BehaviourGraphLinks"
    ];

    public static JObject Package(IAsset asset, AbstractAssetData? data)
    {
        var document = JObject.FromObject(asset);
        foreach (var property in document.Properties().Where(property => !IsValue(asset.GetType(), property.Name)).ToList())
        {
            property.Remove();
        }

        if (asset is not TT_Lab.Assets.Package && data != null && AssetOverrides.CanOverrideData(data.GetType()))
        {
            document[AssetOverrides.DataProperty] = JObject.FromObject(data);
        }

        return document;
    }

    /// <summary>
    /// Whether the member of an asset's JSON is in its package document, what a layer can change: whether it's enabled is all of a package,
    /// its data (<see cref="AssetOverrides.DataProperty"/>) is one of the others' members
    /// </summary>
    internal static bool IsValue(Type? assetType, string member)
    {
        return assetType != null && assetType.IsAssignableTo(typeof(TT_Lab.Assets.Package))
            ? member == nameof(TT_Lab.Assets.Package.Enabled)
            : !PackageIdentity.Contains(member);
    }
}
