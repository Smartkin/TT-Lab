using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Util;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// Saves the game's assets into the project's overrides of them rather than their own files (<see cref="Takes"/>): what the asset and the
/// data it saves differ in from the layers below (<see cref="OverrideStore.Baseline"/>), data that isn't JSON as a replacement next to the
/// override while its bytes aren't the ones below, and what the data's sidecars differ in from theirs
/// (<see cref="OverrideStore.SidecarBaseline"/>)
/// </summary>
/// <remarks>
/// An override that changes nothing goes, with the folders that leaves empty, and one the file has already isn't written again. What's
/// written or deleted is recorded (<see cref="AssetFileStamps"/>), read into the store and told (<see cref="OverrideStore.LayerChanged"/>)
/// </remarks>
internal static class OverrideWriter
{
    /// <summary>
    /// Whether the asset's saves go into the project's override of it: an asset of the game's packages while they're read-only, or one the
    /// project overrides in legacy mode. Never while the game's packages are unpacked
    /// </summary>
    public static bool Takes(IAsset asset)
    {
        return !RetailWrites.AreAllowed && PackageAccess.SavesIntoOverride(asset, ProjectContext.Current);
    }

    /// <summary>
    /// Writes the project's override of the asset: its metadata's values and, when its data is loaded and saved
    /// (<see cref="SerializationFlags.SaveData"/>), its data's against the layers below. Data that isn't saved keeps the values and the data
    /// file the override has. Refused for an asset whose files the game's package doesn't have: there's nothing to override
    /// </summary>
    public static void Save(SerializableAsset asset, SerializationFlags flags)
    {
        if (asset.MarkedForDeletion)
        {
            return;
        }

        var project = ProjectContext.Current ?? throw new InvalidOperationException($"{asset.Alias} can't be saved without a project");
        CheckHasFiles(asset);
        var store = project.Overrides;
        bool changed;
        lock (store.WriteLockOf(asset.URI))
        {
            changed = Write(project, store, asset, flags);
        }

        if (changed)
        {
            store.TellLayerChanged([asset]);
        }

        LinkIndex.Saved(asset);
    }

    /// <summary>
    /// Writes the project's override of the asset from an edited document of it (<see cref="OverrideDocuments.Package"/>: its data under
    /// <see cref="AssetOverrides.DataProperty"/> when it's JSON and edited, else the override's data values kept) and, for data that isn't
    /// JSON, the bytes of its data file, which go next to the override in place of the data below while they aren't its bytes: what
    /// replacing links everywhere writes of a game's asset, whose metadata and data in memory stay as they are
    /// </summary>
    internal static void SaveEdited(SerializableAsset asset, JObject document, byte[]? data)
    {
        var project = ProjectContext.Current ?? throw new InvalidOperationException($"{asset.Alias} can't be saved without a project");
        CheckHasFiles(asset);
        var store = project.Overrides;
        var hasJsonData = document.ContainsKey(AssetOverrides.DataProperty);
        var rules = ListRules.For(asset.GetType(), hasJsonData ? AssetFiles.DataTypeOf(asset) : null);
        bool changed;
        lock (store.WriteLockOf(asset.URI))
        {
            changed = Write(project, store, asset, document, rules, hasJsonData, data == null ? null : path => File.WriteAllBytes(path, data));
        }

        if (changed)
        {
            store.TellLayerChanged([asset]);
        }

        LinkIndex.Saved(asset);
    }

    /// <summary>
    /// Refuses, naming it, an asset the writer has nothing to override of: one whose metadata file the game's package doesn't have (made
    /// in it, never written, or missing)
    /// </summary>
    internal static void CheckHasFiles(SerializableAsset asset)
    {
        if (!File.Exists(Path.Combine(asset.FullPath, $"{asset.Name}.json")))
        {
            throw new ReadOnlyPackageException($"{asset.Alias} isn't in the files of the game's package {asset.Package.GetPackageName()}, which is read-only: " +
                                               "new assets go into your own packages, and the game's files come back by unpacking the game's packages again", asset.Package);
        }
    }

    // Whether the override or its data file changed
    private static bool Write(IProject project, OverrideStore store, SerializableAsset asset, SerializationFlags flags)
    {
        var data = asset.IsLoaded && flags.HasFlag(SerializationFlags.SaveData) ? asset.AssetData : null;
        var jsonData = data != null && AssetOverrides.CanOverrideData(data.GetType()) ? data : null;
        return Write(project, store, asset, OverrideDocuments.Package(asset, jsonData), ListRules.For(asset, jsonData), jsonData != null,
            data != null && jsonData == null ? path => data.SaveTo(path) : null, data as ISidecarData);
    }

    // The document the asset is now, its data in it when it's JSON and saved, the data that isn't JSON written by what's given, the sidecars of
    // the data saved
    private static bool Write(IProject project, OverrideStore store, SerializableAsset asset, JObject current, ListRules rules, bool hasJsonData,
        Action<string>? writeData, ISidecarData? sidecarData = null)
    {
        var layer = store.Layers.Last(each => each.IsWritable);
        var layers = store.LayersOf(asset.URI, asset.GetType());
        var own = layers.LastOrDefault(over => over.Layer.IsWritable);
        // The data below: a lower layer's data file in place of the asset's own, else its own
        var belowData = layers.LastOrDefault(over => !over.Layer.IsWritable && over.ReplacementPath != null)?.ReplacementPath ??
                        Path.Combine(project.ProjectPath, asset.RetailDataLoadPath);
        if ((hasJsonData || writeData != null) && !File.Exists(belowData))
        {
            throw new ReadOnlyPackageException($"{asset.Alias}'s data file {belowData} isn't in the files of the game's package {asset.Package.GetPackageName()}: " +
                                               "unpack the game's packages again", asset.Package);
        }

        var delta = LayerDiff.Of(store.Baseline(asset, hasJsonData), current, rules);
        if (!hasJsonData && own != null)
        {
            Keep(own.Data, delta);
        }

        var path = own?.FilePath ?? OverrideStore.PathOf(layer, asset.URI);
        path = Path.Combine(DirectoryCase.Resolve(Path.GetDirectoryName(path)!), Path.GetFileName(path));
        CheckPlace(layer, asset, path);
        // Data that isn't saved keeps the override's data file as it names it, there or not
        var replacement = own?.ReplacementPath != null ? own.Override.Data : null;
        string? writtenReplacement = null;
        string? droppedReplacement = null;
        if (hasJsonData)
        {
            // The values have all of the data against the layers below, a data file of the override would be read in their place
            droppedReplacement = own?.ReplacementPath;
            replacement = null;
        }
        else if (writeData != null)
        {
            (replacement, writtenReplacement) = SaveReplacement(asset, writeData, belowData, path, own?.ReplacementPath, replacement);
        }

        var file = new OverrideFile { Asset = asset.URI, Type = TypeKeys.KeyOf(asset.GetType()), Delta = delta, Data = replacement, Sidecars = SidecarsOf(store, asset, own, sidecarData) };
        var overrideChanged = false;
        if (file.IsEmpty)
        {
            overrideChanged = Delete(path);
        }
        else if (!File.Exists(path) || File.ReadAllText(path) != file.ToText())
        {
            DirectoryCase.Create(Path.GetDirectoryName(path)!);
            file.Write(path);
            AssetFileStamps.Record(path);
            overrideChanged = true;
        }

        if (droppedReplacement != null && File.Exists(droppedReplacement))
        {
            Delete(droppedReplacement);
        }
        else
        {
            droppedReplacement = null;
        }

        if (writtenReplacement != null)
        {
            AssetFileStamps.Record(writtenReplacement);
            LinkIndex.Written(writtenReplacement);
        }

        if (overrideChanged)
        {
            store.Refresh([path]);
        }

        DeleteEmptyFolders(Path.GetDirectoryName(path)!, layer.Root);
        return overrideChanged || writtenReplacement != null || droppedReplacement != null;
    }

    // The sidecars' deltas of the data saved against the layers below, the override's own (all it has, of extensions this TT Lab doesn't know
    // too) where the data has none of its own or isn't saved
    private static SortedDictionary<string, OverrideDelta> SidecarsOf(OverrideStore store, IAsset asset, LayerOverride? own, ISidecarData? data)
    {
        var sidecars = new SortedDictionary<string, OverrideDelta>(own?.Override.Sidecars ?? new SortedDictionary<string, OverrideDelta>(), StringComparer.Ordinal);
        foreach (var extension in data?.SidecarExtensions ?? [])
        {
            if (data!.WriteSidecar(extension) is not { } sidecar)
            {
                continue;
            }

            var root = data.SidecarRoot(extension);
            JObject? baseline;
            try
            {
                baseline = store.SidecarBaseline(asset, extension, root);
            }
            catch (Exception exception) when (exception is Newtonsoft.Json.JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // Nothing to work the changes out against, the override keeps what it had of them
                Log.WriteLine($"{asset.Alias}'s {extension} file of the game couldn't be read, its changes aren't saved: {exception.Message}", Log.LogType.Warning);
                continue;
            }

            var delta = LayerDiff.Of(baseline ?? new JObject(), sidecar, ListRules.For(root));
            if (delta.IsEmpty)
            {
                sidecars.Remove(extension);
            }
            else
            {
                sidecars[extension] = delta;
            }
        }

        return sidecars;
    }

    // The project's override goes into its layer's folder where the asset's URI puts it: a URI climbing out of its folders ("..") would write
    // anywhere. Mods' files are checked for that (ModFiles), nothing TT Lab makes has one
    private static void CheckPlace(OverrideLayer layer, IAsset asset, string path)
    {
        var folder = Path.GetFullPath(layer.Root) + Path.DirectorySeparatorChar;
        // Folders can be named in another case than the URI names them (DirectoryCase)
        if (!Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase))
        {
            throw new ProjectException($"{asset.URI} isn't saved: its override would go to {Path.GetFullPath(path)}, outside the project's overrides in {layer.Root}");
        }
    }

    // The override's data file is next to it, named like the asset's
    private static string NextTo(string overridePath, IAsset asset)
    {
        if (asset.Data != Path.GetFileName(asset.Data))
        {
            throw new ProjectException($"{asset.URI} isn't saved: its data file {asset.Data} wouldn't be next to its override");
        }

        return Path.Combine(Path.GetDirectoryName(overridePath)!, asset.Data);
    }

    // The data's values the project's override has, kept while the data isn't saved
    private static void Keep(OverrideDelta data, OverrideDelta delta)
    {
        foreach (var (path, value) in data.Set)
        {
            delta.Set[path] = value.DeepClone();
        }

        delta.Unset.UnionWith(data.Unset);
        foreach (var (path, list) in data.Lists)
        {
            delta.Lists[path] = list;
        }
    }

    // Data that isn't JSON, written next to the override in place of the data below it unless it's the bytes below (its own data file's or
    // a lower layer's replacement): a replacement there already is kept whatever its bytes (an identical replacement is what Blender
    // edits), and kept as it is when the data is its bytes
    private static (OverrideReplacement? Replacement, string? Written) SaveReplacement(SerializableAsset asset, Action<string> writeData, string below,
        string overridePath, string? replacementPath, OverrideReplacement? kept)
    {
        var existing = replacementPath != null && File.Exists(replacementPath) ? replacementPath : null;
        var target = replacementPath ?? NextTo(overridePath, asset);
        target = Path.Combine(DirectoryCase.Create(Path.GetDirectoryName(target)!), Path.GetFileName(target));
        var temporary = $"{target}.tmp";
        try
        {
            writeData(temporary);
        }
        catch
        {
            Delete(temporary);
            throw;
        }

        AssetFileStamps.Forget(temporary);
        // Data that wrote nothing (a texture without its pixels) leaves the override's data file as it is
        if (!File.Exists(temporary))
        {
            return (kept, null);
        }

        var bytes = FileListing.Sha256OfFile(temporary);
        var belowBytes = FileListing.Sha256OfFile(below);
        if (existing != null && FileListing.Sha256OfFile(existing) == bytes)
        {
            File.Delete(temporary);
            OverrideMarks.Remember(existing, bytes);
            return (new OverrideReplacement(Path.GetFileName(existing), belowBytes), null);
        }

        if (existing == null && bytes == belowBytes)
        {
            File.Delete(temporary);
            return (null, null);
        }

        File.Move(temporary, target, true);
        OverrideMarks.Remember(target, bytes);
        return (new OverrideReplacement(Path.GetFileName(target), belowBytes), target);
    }

    /// <summary>
    /// Gives a game's asset of a read-only package whose data isn't JSON (a model file) a data file of the project's override, a copy of the
    /// data below it, when its override has none: what edits the asset's file (Blender) edits the project's from then on, its
    /// <see cref="SerializableAsset.FullDataPath"/>. The copy is the data below's bytes, an identical replacement (decision 14), which the
    /// tree doesn't mark. Whether the asset's data file changed
    /// </summary>
    public static bool EnsureReplacement(SerializableAsset asset)
    {
        var project = ProjectContext.Current;
        var dataType = AssetFiles.DataTypeOf(asset);
        if (project == null || dataType == null || !PackageAccess.IsReadOnly(asset.Package) || !PackageAccess.IsLayered(asset) || AssetOverrides.CanOverrideData(dataType))
        {
            return false;
        }

        CheckHasFiles(asset);
        var store = project.Overrides;
        lock (store.WriteLockOf(asset.URI))
        {
            var layers = store.LayersOf(asset.URI, asset.GetType());
            var own = layers.LastOrDefault(over => over.Layer.IsWritable);
            if (own?.ReplacementPath != null)
            {
                return false;
            }

            var below = layers.LastOrDefault(over => !over.Layer.IsWritable && over.ReplacementPath != null)?.ReplacementPath ??
                        Path.Combine(project.ProjectPath, asset.RetailDataLoadPath);
            if (!File.Exists(below))
            {
                throw new ReadOnlyPackageException($"{asset.Alias}'s data file {below} isn't in the files of the game's package {asset.Package.GetPackageName()}: " +
                                                   "unpack the game's packages again", asset.Package);
            }

            var layer = store.Layers.Last(each => each.IsWritable);
            var path = own?.FilePath ?? OverrideStore.PathOf(layer, asset.URI);
            CheckPlace(layer, asset, path);
            var folder = DirectoryCase.Create(Path.GetDirectoryName(path)!);
            path = Path.Combine(folder, Path.GetFileName(path));
            var target = NextTo(path, asset);
            var temporary = $"{target}.tmp";
            File.Copy(below, temporary, true);
            File.Move(temporary, target, true);
            AssetFileStamps.Record(target);
            var belowBytes = FileListing.Sha256OfFile(below);
            OverrideMarks.Remember(target, belowBytes);
            var file = new OverrideFile
            {
                Asset = asset.URI,
                Type = TypeKeys.KeyOf(asset.GetType()),
                Delta = own?.Override.Delta ?? new OverrideDelta(),
                Data = new OverrideReplacement(Path.GetFileName(target), belowBytes),
                Sidecars = own?.Override.Sidecars ?? new SortedDictionary<string, OverrideDelta>(StringComparer.Ordinal)
            };
            file.Write(path);
            AssetFileStamps.Record(path);
            store.Refresh([path]);
        }

        store.TellLayerChanged([asset]);
        LinkIndex.Written(asset.FullDataPath);
        return true;
    }

    /// <summary>
    /// Deletes the project's override of the asset and its data file, with the folders that leaves empty, and reads the store's index again:
    /// whether it had one
    /// </summary>
    internal static bool DeleteOwn(OverrideStore store, IAsset asset)
    {
        var own = store.LayersOf(asset.URI, asset.GetType()).Where(over => over.Layer.IsWritable).ToList();
        if (own.Count == 0)
        {
            return false;
        }

        foreach (var over in own)
        {
            Delete(over.FilePath);
            if (over.ReplacementPath != null)
            {
                Delete(over.ReplacementPath);
            }
        }

        store.Refresh(own.Select(over => over.FilePath));
        foreach (var over in own)
        {
            DeleteEmptyFolders(Path.GetDirectoryName(over.FilePath)!, over.Layer.Root);
        }

        return true;
    }

    /// <summary>
    /// Takes the project's changes of the asset's sidecar of the extension out of its override, deleted with the folders that leaves empty
    /// once it changes nothing else, and reads the store's index again: whether it had any
    /// </summary>
    internal static bool DropSidecar(OverrideStore store, IAsset asset, string extension)
    {
        var own = store.LayersOf(asset.URI, asset.GetType()).LastOrDefault(over => over.Layer.IsWritable);
        if (own == null || !own.Override.Sidecars.ContainsKey(extension))
        {
            return false;
        }

        var sidecars = new SortedDictionary<string, OverrideDelta>(own.Override.Sidecars, StringComparer.Ordinal);
        sidecars.Remove(extension);
        var file = new OverrideFile { Asset = own.Override.Asset, Type = own.Override.Type, Delta = own.Override.Delta, Data = own.Override.Data, Sidecars = sidecars };
        if (file.IsEmpty)
        {
            Delete(own.FilePath);
        }
        else
        {
            file.Write(own.FilePath);
            AssetFileStamps.Record(own.FilePath);
        }

        store.Refresh([own.FilePath]);
        DeleteEmptyFolders(Path.GetDirectoryName(own.FilePath)!, own.Layer.Root);
        return true;
    }

    // Whether there was a file to delete. Its deletion is TT Lab's, which the project's watcher hands back like another program's
    private static bool Delete(string path)
    {
        if (!File.Exists(path))
        {
            AssetFileStamps.Forget(path);
            return false;
        }

        File.Delete(path);
        AssetFileStamps.RecordDeleted(path);
        return true;
    }

    // The folders from the one given up that are empty, never the layer's own folder or what's outside it
    private static void DeleteEmptyFolders(string folder, string root)
    {
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        for (var directory = new DirectoryInfo(Path.GetFullPath(folder)); directory != null; directory = directory.Parent)
        {
            if (!directory.FullName.StartsWith(top, comparison) || !directory.Exists || directory.EnumerateFileSystemInfos().Any())
            {
                return;
            }

            directory.Delete();
        }
    }
}
