using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using TT_Lab.Project;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// The backstop of the game's packages being read-only (<see cref="PackageAccess"/>): what writes, replaces, deletes or makes files and folders
/// under the project's assets past saving an asset checks the path first. Under a read-only package that's refused, naming the file and the
/// package (<see cref="ReadOnlyPackageException"/>), unless the game's packages are being unpacked (<see cref="RetailWrites.AllowAll"/>); in
/// legacy mode it's done, and the game's asset whose file it is gets recorded once its file changed (<see cref="LegacyWrites"/>)
/// </summary>
public static class WriteGuard
{
    // What reading wouldn't write back, told once per asset
    private static readonly ConcurrentDictionary<string, byte> Told = new(StringComparer.Ordinal);

    /// <summary>
    /// The game's package whose folder of the project's assets the path is in, none for any other path
    /// </summary>
    public static LabURI? RetailPackageOf(string fullPath, IProject? project = null)
    {
        project ??= ProjectContext.Current;
        if (project == null)
        {
            return null;
        }

        var relative = Path.GetRelativePath(Path.GetFullPath(Path.Combine(project.ProjectPath, "assets")), Path.GetFullPath(fullPath));
        if (relative == "." || relative == ".." || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            return null;
        }

        // The game's packages' names are refused for others in any case (RetailPackages.WhyNotPackageName)
        var folder = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], 2)[0];
        var name = RetailPackages.Names.FirstOrDefault(retail => retail.Equals(folder, StringComparison.OrdinalIgnoreCase));
        return name == null ? null : new LabURI($"{AssetLinks.UriPrefix}{name}");
    }

    /// <summary>
    /// The package whose files TT Lab never writes whatever the mode, which the path is in: a mod's (the project's mods folder, mods/&lt;id&gt;)
    /// and everything a composed project reads (the game's unpack, its mods' folders, the folder of its own package), none for any other path
    /// </summary>
    public static LabURI? FixedPackageOf(string fullPath, IProject? project = null)
    {
        project ??= ProjectContext.Current;
        if (project == null)
        {
            return null;
        }

        var full = Path.GetFullPath(fullPath);
        if (Inside(full, Path.Combine(project.ProjectPath, TT_Lab.Project.Project.ModsFolder)) is { } inMods)
        {
            // mods/<id>/assets/<package>/... is the package's, the rest of a mod's folder its own package's
            var parts = inMods.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            var name = parts.Length >= 3 && parts[1] == "assets" ? parts[2] : parts.Length > 0 ? parts[0] : TT_Lab.Project.Project.ModsFolder;
            return new LabURI($"{AssetLinks.UriPrefix}{name}");
        }

        if (project is not TT_Lab.Project.Project { Composition: { } composition })
        {
            return null;
        }

        foreach (var (root, package) in new[] { (Path.Combine(composition.RetailRoot, "assets"), (string?)null), (Path.Combine(project.ProjectPath, "assets"), ProjectComposition.InstallPackageName) }
                     .Concat(composition.Mods.Select(mod => (Path.Combine(mod.Root, "assets"), (string?)mod.Id))))
        {
            if (Inside(full, root) is { } inside)
            {
                var first = inside.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                return new LabURI($"{AssetLinks.UriPrefix}{package ?? first ?? "assets"}");
            }
        }

        foreach (var mod in composition.Mods.Where(mod => Inside(full, mod.Root) != null))
        {
            return new LabURI($"{AssetLinks.UriPrefix}{mod.Id}");
        }

        return null;
    }

    // The path within the folder, none for a path outside it (the folder itself is in it)
    private static string? Inside(string fullPath, string folder)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(folder), fullPath);
        return relative == ".." || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative == "." ? "" : relative;
    }

    /// <summary>
    /// Whether TT Lab writes the path: it isn't in a read-only package, or the game's packages are being unpacked (not a mod's, which
    /// nothing writes)
    /// </summary>
    public static bool CanWrite(string fullPath) => ReadOnlyPackageOf(fullPath) == null;

    private static LabURI? ReadOnlyPackageOf(string fullPath)
    {
        if (ProjectContext.Current is not { } project)
        {
            return null;
        }

        if (FixedPackageOf(fullPath, project) is { } fixedPackage)
        {
            return fixedPackage;
        }

        if (RetailWrites.AreAllowed)
        {
            return null;
        }

        return RetailPackageOf(fullPath, project) is { } package && PackageAccess.IsReadOnly(package, project) ? package : null;
    }

    /// <summary>
    /// Checks a write of the file (written, replaced, deleted or moved): refused under a read-only package. In legacy mode a write of the
    /// game's packages is done and its asset recorded once the file changed, when what's returned is disposed after the write
    /// </summary>
    public static IDisposable? Check(string fullPath)
    {
        if (ProjectContext.Current is { } current && FixedPackageOf(fullPath, current) is { } fixedPackage)
        {
            throw Refusal(fullPath, fixedPackage);
        }

        if (RetailWrites.AreAllowed || ProjectContext.Current is not { } project || RetailPackageOf(fullPath, project) is not { } package)
        {
            return null;
        }

        if (PackageAccess.IsReadOnly(package, project))
        {
            throw Refusal(fullPath, package);
        }

        // An asset's save watches its own files (SerializableAsset.Serialize), what writes them within it is part of the save
        if (!project.LegacyMode || LegacyWrites.IsWatched(fullPath) || AssetAt(project, fullPath) is not { } asset)
        {
            return null;
        }

        return LegacyWrites.Watch(asset, fullPath);
    }

    /// <summary>
    /// Refuses a write under a read-only package and records nothing: making or deleting a folder (the assets deleted with it record
    /// themselves in legacy mode), and an asset's save, which watches its own files (<see cref="LegacyWrites.Watch"/>)
    /// </summary>
    public static void CheckReadOnly(string fullPath)
    {
        if (ReadOnlyPackageOf(fullPath) is { } package)
        {
            throw Refusal(fullPath, package);
        }
    }

    private static ReadOnlyPackageException Refusal(string path, LabURI package)
    {
        var project = ProjectContext.Current;
        if (project is { IsComposed: true })
        {
            return new ReadOnlyPackageException($"{path} is in {PackageAccess.Describe(package, project)}, nothing of which is ever written", package);
        }

        var whose = PackageAccess.IsRetail(package) ? "the game's" : "a mod's";
        return new ReadOnlyPackageException($"{path} is in {PackageAccess.Describe(package, project)}, which is read-only: what's changed of {whose} assets goes " +
                                            "into the project's overrides of them", package);
    }

    /// <summary>
    /// Whether reading the asset's model file writes it back (what Blender made in it kept in TT Lab's way, its parts numbered again): never
    /// into a read-only package's file, which said once. Outside TT Lab, what the add-on wrote there isn't read as the game's
    /// </summary>
    internal static bool CanWriteBack(IAsset owner, string path)
    {
        if (CanWrite(path))
        {
            return true;
        }

        if (Told.TryAdd($"{owner.URI}|{Path.GetFullPath(path)}", 0))
        {
            Log.WriteLine($"{owner.Alias}'s model file in the game's package {owner.Package.GetPackageName()} has what Blender made in it, changed outside TT Lab: " +
                          $"it's read as it is and not written back ({path})", Log.LogType.Warning);
        }

        return false;
    }

    /// <summary>
    /// The asset whose metadata or data file the path is: its URI is the path in its package without the file's extension, a package's file
    /// is its folder's. Folders can be named in another case than the URI names them (DirectoryCase)
    /// </summary>
    internal static IAsset? AssetAt(IProject project, string fullPath)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(Path.Combine(project.ProjectPath, "assets")), Path.GetFullPath(fullPath)).Replace('\\', '/');
        var folders = relative.Split('/');
        var name = Path.GetFileNameWithoutExtension(relative);
        var uri = folders.Length == 2 && folders[0].Equals(name, StringComparison.OrdinalIgnoreCase)
            ? $"{AssetLinks.UriPrefix}{folders[0]}"
            : $"{AssetLinks.UriPrefix}{string.Join('/', folders[..^1])}/{name}";
        var assets = project.AssetManager;
        if (assets.DoesAssetExist(new LabURI(uri)))
        {
            return assets.GetAsset(new LabURI(uri));
        }

        var found = assets.GetAllAssetUris().FirstOrDefault(other => string.Equals(other, uri, StringComparison.OrdinalIgnoreCase));
        return found == null ? null : assets.GetAsset(found);
    }
}
