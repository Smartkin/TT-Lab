using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Overrides;
using TT_Lab.ServiceProviders;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Enumerations;

namespace TT_Lab.Assets;

/// <summary>
/// Minimal assets that stand in for deleted assets which other assets can't go without
/// </summary>
internal static class PlaceholderAssets
{
    public const string PlaceholderName = "Placeholder";

    private static readonly Dictionary<Type, Func<IAsset, AssetCreationStatus>> DataCreators = new()
    {
        [typeof(GameObject)] = asset =>
        {
            asset.SetData(new GameObjectData(asset) { Name = PlaceholderName });
            return AssetCreationStatus.Success;
        },
        [typeof(Material)] = asset =>
        {
            asset.SetData(new MaterialData(asset)
            {
                Name = PlaceholderName,
                ActivatedShaders = Enums.AppliedShaders.StandardLit
            });
            return AssetCreationStatus.Success;
        },
        // The boat guy the viewport draws for parts without a material, at a size and in a layout the game takes
        [typeof(Texture)] = asset =>
        {
            using var png = ManifestResourceLoader.Open(MiscUtils.BoatGuyPath);
            var data = TextureData.FromPng(asset, png).ResizedForTheGame();
            ((Texture)asset).UseGameLayout(data.Width, data.Height);
            asset.SetData(data);
            return AssetCreationStatus.Success;
        },
    };

    /// <summary>
    /// Whether a placeholder can stand in for the asset without being one of the deleted assets itself
    /// </summary>
    public static bool CanReplace(IAsset asset, IReadOnlySet<LabURI> deletedAssets)
    {
        if (!DataCreators.ContainsKey(asset.GetType()))
        {
            return false;
        }

        var existingPlaceholder = FindPlaceholder(asset.GetType(), PlaceIn(asset.Package));
        return existingPlaceholder == null || !deletedAssets.Contains(existingPlaceholder.URI);
    }

    /// <summary>
    /// Gets the placeholder for the asset's type within the asset's package, creating it if needed
    /// </summary>
    public static LabURI GetOrCreate(IAsset asset) => GetOrCreate(asset.GetType(), asset.Package);

    /// <summary>
    /// Gets the placeholder of the deleted asset's type that the holder links to in its place: the deleted asset's package's, or for a holder
    /// kept in the project's overrides (one of the game's assets while their packages are read-only) the project's, under the package the
    /// holder is of (<see cref="AssetPlacement.ForReadOnlyOwner"/>)
    /// </summary>
    public static LabURI GetOrCreateFor(IAsset deleted, IAsset holder)
    {
        return PackageAccess.SavesIntoOverride(holder, Project.ProjectContext.Current)
            ? GetOrCreate(deleted.GetType(), AssetPlacement.ForReadOnlyOwner(holder))
            : GetOrCreate(deleted);
    }

    /// <summary>
    /// Gets the placeholder of the type within the package, creating it if needed: a read-only package's is the project's, under that
    /// package's name
    /// </summary>
    public static LabURI GetOrCreate(Type type, LabURI package) => GetOrCreate(type, PlaceIn(package));

    private static LabURI GetOrCreate(Type type, AssetPlacement.Place place)
    {
        var existingPlaceholder = FindPlaceholder(type, place);
        if (existingPlaceholder != null)
        {
            return existingPlaceholder.URI;
        }

        var packageFolder = AssetManager.Get().GetAsset<Package>(place.Package).GetPackageFolder();
        var typeFolderUri = place.Extends != null ? null
            : packageFolder.Children.FirstOrDefault(child => AssetManager.Get().GetAsset(child) is Folder { Name: var name } && name == type.Name);
        var folder = typeFolderUri == null ? packageFolder : AssetManager.Get().GetAsset<Folder>(typeFolderUri);
        var placeholder = AssetFactory.CreateAsset(type, folder, PlaceholderName, string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator(type), DataCreators[type], place: place)!;
        Log.WriteLine($"Created placeholder {type.Name} {placeholder.URI}");
        return placeholder.URI;
    }

    // Nothing's made in a read-only package, its placeholders are the project's
    private static AssetPlacement.Place PlaceIn(LabURI package)
    {
        return PackageAccess.IsReadOnly(package) && Project.ProjectContext.Current?.BasePackage is { } own
            ? new AssetPlacement.Place(own.URI, package)
            : new AssetPlacement.Place(package, null);
    }

    private static IAsset? FindPlaceholder(Type type, AssetPlacement.Place place)
    {
        return AssetManager.Get().GetAllAssetsOf(type)
            .FirstOrDefault(a => a.Package == place.Package && a.Extends == place.Extends && a.InvariantName == PlaceholderName);
    }
}
