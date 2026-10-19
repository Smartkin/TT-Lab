using TT_Lab.Project;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// Which packages' files TT Lab writes: the game's packages are read-only while the project isn't in legacy mode
/// (<see cref="IProject.LegacyMode"/>), what's saved of their assets goes into the project's overrides of them (<see cref="OverrideWriter"/>)
/// </summary>
/// <remarks>
/// Unpacking the game writes its packages whatever the mode (<see cref="RetailWrites.AllowAll"/>). Mods' packages, which projects will depend
/// on, join the game's as read-only whatever the mode
/// </remarks>
public static class PackageAccess
{
    /// <summary>
    /// Whether the package, or the package of an asset's URI, is one of the game's: Global PS2, PS2, Global XBOX or XBOX
    /// </summary>
    public static bool IsRetail(LabURI? package) => RetailPackages.IsRetail(package);

    /// <summary>
    /// Whether TT Lab leaves the package's files as they are: one of the game's while the open project isn't in legacy mode. Without a
    /// project nothing is
    /// </summary>
    public static bool IsReadOnly(LabURI? package) => IsReadOnly(package, ProjectContext.Current);

    public static bool IsReadOnly(LabURI? package, IProject? project) => project is { LegacyMode: false } && IsRetail(package);

    /// <summary>
    /// Whether layers can override the asset: an asset of one of the game's packages that isn't an internal one (its owner's data makes it)
    /// or a chunk's view of an asset it shares
    /// </summary>
    public static bool IsLayered(IAsset asset)
    {
        return IsRetail(asset.Package) && !asset.IsInternal && asset is not SerializableAsset { OverriddenAsset: not null };
    }

    /// <summary>
    /// Whether what's saved of the asset goes into the project's override of it: an asset of the game's packages while they're read-only, or
    /// one the project overrides in legacy mode
    /// </summary>
    public static bool SavesIntoOverride(IAsset asset, IProject? project)
    {
        return IsLayered(asset) && project != null && (!project.LegacyMode || project.Overrides.HasProjectOverride(asset));
    }

    /// <summary>
    /// The package keeping what's saved of the asset, what its links have to be able to reach: the project's own package for an asset saved
    /// into the project's override of it, else the asset's
    /// </summary>
    public static LabURI KeepingPackage(IAsset asset, IProject? project)
    {
        return SavesIntoOverride(asset, project) && project!.BasePackage is { } own ? own.URI : asset.Package;
    }

    /// <summary>
    /// Why the asset can't be deleted, none when it can: the game's assets can't be while their package is read-only, a chunk takes its
    /// instances out instead. Unpacking deletes what it merges, and what was never written has no files of the game's
    /// </summary>
    public static string? WhyNotDeletable(IAsset asset)
    {
        if (RetailWrites.AreAllowed || !IsReadOnly(asset.Package) || asset.IsInternal || asset is SerializableAsset { OverriddenAsset: not null } or SerializableAsset { IsUnsaved: true })
        {
            return null;
        }

        return $"{asset.Alias} is in the game's package {asset.Package.GetPackageName()}, retail assets can't be deleted";
    }
}

/// <summary>
/// A write into a read-only package that TT Lab refuses, naming what it was and why
/// </summary>
public sealed class ReadOnlyPackageException(string message, LabURI package) : ProjectException(message)
{
    /// <summary>
    /// The read-only package
    /// </summary>
    public LabURI Package { get; } = package;
}
