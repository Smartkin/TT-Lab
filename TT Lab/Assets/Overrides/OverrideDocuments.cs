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
public static class OverrideDocuments
{
    private static readonly string[] PackageIdentity =
    [
        "Type", "InvariantName", "Raw", "AdditionalPath", "FolderInPackage", "ID", "Chunk", "SkipExport", "URI", "Package", "References", "Variation",
        "RetailFingerprints", "RetailPartIds", "Extends", "BehaviourGraphLinks"
    ];

    public static JObject Package(IAsset asset, AbstractAssetData? data)
    {
        var document = JObject.FromObject(asset);
        // Whether it's enabled is all of a package a layer changes
        if (asset is TT_Lab.Assets.Package)
        {
            foreach (var property in document.Properties().Where(property => property.Name != nameof(TT_Lab.Assets.Package.Enabled)).ToList())
            {
                property.Remove();
            }

            return document;
        }

        foreach (var property in PackageIdentity)
        {
            document.Remove(property);
        }

        if (data != null && AssetOverrides.CanOverrideData(data.GetType()))
        {
            document[AssetOverrides.DataProperty] = JObject.FromObject(data);
        }

        return document;
    }
}
