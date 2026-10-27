namespace TT_Lab.Assets;

/// <summary>
/// The package an asset is of in its version of the game and its chunks: the game's package an asset the project added to one of the game's
/// chunks extends (<see cref="IAsset.Extends"/>), else its own. Versions, scopes, ID lookups and chunks go by it, what keeps the asset's
/// files and links is its own package
/// </summary>
internal static class HomePackages
{
    public static LabURI HomePackage(this IAsset asset) => asset.Extends ?? asset.Package;
}
