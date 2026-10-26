using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using TT_Lab.Assets;
using TT_Lab.Project;

namespace TT_Lab.Mods.Export;

// What a project's packages are named in its mod (mod/mod.json's ID and the packages it leaves out, PackageRenamer.Of), which the IDs TT Lab
// makes of graphics' data are worked out with (SerializableAsset.GetDataHash): of their data as the mod has it, so the author's build gives
// the mod's new materials, textures and skies, and the parts drawing them, the IDs a player's build of the mod gives them. A project without a
// mod.json of an ID (never exported) and one put together of other folders (the ModManager's) name nothing: their files are hashed as they
// are, a mod's packages have the names they have in it already. Read once per project, again once TT Lab writes mod.json or a package comes
// or goes. Whatever data is loaded, a mod's data is hashed as its file (HasModsFile)
internal static class ModNames
{
    private sealed record Known(int Version, PackageRenamer? Names);

    private static readonly ConditionalWeakTable<IProject, Known> Read = new();
    private static readonly ConditionalWeakTable<AssetManager, object> Watched = new();
    private static int _version;

    // The names of the project's mod, none when it names nothing
    public static PackageRenamer? Of(IProject? project)
    {
        if (project == null || project.IsComposed)
        {
            return null;
        }

        var version = Volatile.Read(ref _version);
        if (Read.TryGetValue(project, out var known) && known.Version == version)
        {
            return known.Names;
        }

        lock (Watched)
        {
            Watched.GetValue(project.AssetManager, Watch);
        }

        var names = NamesOf(project);
        Read.AddOrUpdate(project, new Known(version, names));
        return names;
    }

    // What every project's mod names is read again the next time it's asked
    public static void Forget() => Interlocked.Increment(ref _version);

    // Whether the mod renames what the asset's ID is made of: an asset of a package it names, or another's asset the project's override gives
    // a data file of its own
    public static bool Renames(PackageRenamer names, IProject project, IAsset asset)
    {
        return names.IsRenamed(asset.URI.ToString()) || project.Overrides.ProjectOverrideOf(asset)?.ReplacementPath != null;
    }

    // Whether the asset's data file is one a mod has: one the project's mod renames, one of a mod's package, or a mod's override's in place of
    // another's asset's. Its ID is made of the file as the mod has it whatever is loaded (SerializableAsset.GetDataHash): the text of loaded
    // data hashes to another ID, and the author's session (a scene open), a player's and an install have other data loaded
    public static bool HasModsFile(PackageRenamer? names, IProject project, IAsset asset)
    {
        return names != null && Renames(names, project, asset) || project.ModOf(asset.Package) != null
            || project.Overrides.ReplacementPath(asset) != null && project.Overrides.ProjectOverrideOf(asset)?.ReplacementPath == null;
    }

    private static object Watch(AssetManager assets)
    {
        assets.Added += PackagesChanged;
        assets.Removed += PackagesChanged;
        return new object();
    }

    private static void PackagesChanged(LabURI uri, IAsset asset)
    {
        if (asset is Package)
        {
            Forget();
        }
    }

    private static PackageRenamer? NamesOf(IProject project)
    {
        ModInfo? info;
        try
        {
            info = ModInfo.Read(project.ProjectPath);
        }
        catch (InvalidDataException exception)
        {
            Log.WriteLine($"The project's mod.json doesn't read, its new graphics are built with the IDs of their data as the project has it: {exception.Message}",
                Log.LogType.Warning);
            return null;
        }

        if (info == null || !ModId.IsValid(info.Id))
        {
            return null;
        }

        // What the project has of packages, which a build working it out for a chunk mustn't take for what the chunk is made of
        using (project.AssetManager.Unrecorded())
        {
            return PackageRenamer.Of(project, info);
        }
    }
}
