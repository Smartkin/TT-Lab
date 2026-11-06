using System.IO;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;

namespace TT_Lab.Assets;

/// <summary>
/// Where an asset TT Lab makes goes while the folder it's made in, or the asset it's made for, is of a read-only package (the game's
/// packages outside legacy mode): what's made in one of the game's chunks is an addition of the project's own package filed under the
/// chunk's path (<see cref="IAsset.Extends"/>), what TT Lab makes for one of the game's assets (a placeholder, a material or picture Blender
/// made) goes there too under the owner's package, anything else is refused: new assets go into the user's own packages
/// </summary>
internal static class AssetPlacement
{
    /// <summary>
    /// The package an asset is made in and the game's package it extends, none for an asset of its own package
    /// </summary>
    internal readonly record struct Place(LabURI Package, LabURI? Extends);

    /// <summary>
    /// Why nothing can be made in the folder, none when it can: a folder of a read-only package that isn't one of its chunks' (or one
    /// under them) takes nothing
    /// </summary>
    public static string? WhyNotIn(Folder folder)
    {
        if (!PackageAccess.IsReadOnly(folder.Package) || IsChunkFolder(folder))
        {
            return null;
        }

        return $"{folder.Alias} is in {PackageAccess.Describe(folder.Package)}, which is read-only: make it in one of your packages";
    }

    /// <summary>
    /// Where an asset made in the folder goes: the folder's package, or an addition of the project's package to the read-only package's
    /// chunk. Refused (<see cref="ReadOnlyPackageException"/>) for a read-only package's other folders
    /// </summary>
    public static Place In(Folder folder)
    {
        if (WhyNotIn(folder) is { } why)
        {
            throw new ReadOnlyPackageException(why, folder.Package);
        }

        return PackageAccess.IsReadOnly(folder.Package) ? new Place(ProjectPackage(folder.Package), folder.Package) : new Place(folder.Package, null);
    }

    /// <summary>
    /// Where what TT Lab makes for the asset goes (its placeholders, the materials and pictures Blender made for its model): the owner's
    /// package, or for an owner kept in the project's overrides the project's package under the package the owner is of. What's made for
    /// an addition extends the package the addition does
    /// </summary>
    public static Place ForReadOnlyOwner(IAsset owner)
    {
        var home = owner.HomePackage();
        return PackageAccess.IsReadOnly(owner.Package) ? new Place(ProjectPackage(owner.Package), home) : new Place(owner.Package, owner.Extends);
    }

    /// <summary>
    /// Whether the folder is the folder of a chunk or one under it, where a chunk's resources are made
    /// </summary>
    public static bool IsChunkFolder(Folder folder)
    {
        var assetManager = AssetManager.Get();
        for (var current = folder; current != null; current = current.Parent != LabURI.Empty && assetManager.DoesAssetExist(current.Parent) ? assetManager.GetAsset(current.Parent) as Folder : null)
        {
            if (current.Mark.HasFlag(FolderMark.IsChunk) || current.Mark.HasFlag(FolderMark.InChunk))
            {
                return true;
            }

            if (current.Mark.HasFlag(FolderMark.IsPackage))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Why the asset made in the project's package under the game's package it extends can't be named so, none when it can: its files
    /// would be the files of the project's override of the game's asset of the same place and name
    /// </summary>
    internal static string? WhyNotNamed(IAsset asset)
    {
        if (asset.Extends is not { } extended || asset is not SerializableAsset serializable)
        {
            return null;
        }

        var uri = asset.URI.ToString();
        var prefix = $"{asset.Package}/{extended.GetPackageName()}/";
        var twin = uri.StartsWith(prefix, System.StringComparison.Ordinal) ? new LabURI($"{extended}/{uri[prefix.Length..]}") : null;
        if (twin != null && AssetManager.Get().DoesAssetExist(twin) || !serializable.IsEmbedded && File.Exists(Path.Combine(serializable.FullPath, $"{asset.Name}{OverrideFile.Extension}")))
        {
            return $"{asset.Alias} would be where the project keeps its override of the game's {asset.Name} in {extended.GetPackageName()}: give it another name";
        }

        return AssetManager.Get().DoesAssetExist(asset.URI) ? $"The project has {asset.URI} already: give {asset.Alias} another name" : null;
    }

    // The project's own package, which keeps what's made for the game's packages
    private static LabURI ProjectPackage(LabURI readOnly)
    {
        return ProjectContext.Current?.BasePackage?.URI ?? throw new ReadOnlyPackageException($"Nothing is made in the game's package {readOnly.GetPackageName()} without a project", readOnly);
    }
}
