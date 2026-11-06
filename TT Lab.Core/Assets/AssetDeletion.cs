using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Project.Links;

namespace TT_Lab.Assets;

internal static class AssetDeletion
{
    /// <summary>
    /// Takes an asset that never got saved out of the project, like an instance made for a chunk that the chunk doesn't list anymore
    /// (its placing undone, the chunk closed without saving): nothing refers to it and it has no files. It stayed in the project tree,
    /// and once its data got released it couldn't be opened
    /// </summary>
    public static void ForgetUnsaved(SerializableAsset asset)
    {
        var assetManager = AssetManager.Get();
        foreach (var folder in assetManager.GetAllAssetsOf<Folder>())
        {
            folder.Children.Remove(asset.URI);
        }

        ProjectFolders.TellForgotten(asset);
        assetManager.RemoveAsset(asset);
    }

    /// <summary>
    /// Deletes the asset along with everything it contains, and fixes what links to them: what the project's link index finds linking to
    /// them in itself or its JSON data the way each link is marked (<see cref="DeletedReferenceFixer"/>, a game's asset through the project's
    /// override of it), a model file's materials made the project's placeholder material, build profiles leaving the chunks out no more. What
    /// can't be fixed, scripts, command packs and prefabs naming them (and model files' other links, links the fixer doesn't reach), is said
    /// first and left as it is. One of the game's
    /// chunks' instances is taken out of its chunk instead while its package is read-only (<see cref="ChunkTakeOut"/>)
    /// </summary>
    /// <param name="unlessNamed">Leaves the asset, without asking, when anything deleting can't fix still names it: what cleans up on its own
    /// (a model's materials and pictures made in Blender that it doesn't draw any more) never asks in the middle of what it's done for</param>
    /// <returns>Whether the asset got deleted</returns>
    public static async Task<bool> DeleteAsync(IAsset asset, bool unlessNamed = false)
    {
        // One of the game's chunks' instances can't be deleted while its package is read-only, it's taken out of its chunk
        if (ChunkTakeOut.TakesOut(asset))
        {
            return await ChunkTakeOut.TakeOutAsync([asset]);
        }

        var assetManager = AssetManager.Get();
        var assetsToDelete = CollectAssetsToDelete(asset);
        if (assetsToDelete.OfType<LevelChunk>().Any(chunk => chunk.IsGlobalDefaultChunk))
        {
            Log.WriteLine($"Can't delete {asset.Alias}, the game can't boot without the default chunk.", Log.LogType.Error);
            return false;
        }

        // The game's assets stay while their packages are read-only, a folder of them with them
        if (assetsToDelete.Select(PackageAccess.WhyNotDeletable).FirstOrDefault(why => why != null) is { } retail)
        {
            Log.WriteLine($"Can't delete {asset.Alias}: {retail}.", Log.LogType.Error);
            return false;
        }

        // A command sequence goes with the URIs of its behaviour packs, which objects' slots link to
        var deletedByUri = new Dictionary<LabURI, IAsset>();
        foreach (var deleted in assetsToDelete)
        {
            deletedByUri[deleted.URI] = deleted;
            foreach (var alias in PackAliasesOf(deleted))
            {
                deletedByUri[alias] = deleted;
            }
        }

        var deletedAssets = deletedByUri.Keys.ToHashSet();
        if (await PlanAsync(asset, deletedByUri) is not { } plan)
        {
            return false;
        }

        if (plan.LeftAsTheyAre.Count > 0 && unlessNamed)
        {
            Log.WriteLine($"{asset.Alias} isn't deleted, {Names(plan.LeftAsTheyAre)} still name {(assetsToDelete.Count > 1 ? "what's in it" : "it")}");
            return false;
        }

        if (plan.LeftAsTheyAre.Count > 0 && await AssetRelocation.Ask("Delete", $"{Names(plan.LeftAsTheyAre)} name {asset.Alias}{(assetsToDelete.Count > 1 ? " or what's in it" : string.Empty)}, " +
                                                                              "which deleting leaves as they are. Delete it anyway?", ["Delete"]) != 0)
        {
            Log.WriteLine($"Deleting {asset.Alias} was cancelled.");
            return false;
        }

        // There are no editors to close when running without the UI
        var editors = EditorHost.Current;
        if (editors != null && !await editors.CloseEditorsReferencing(deletedAssets.Concat(plan.Holders.Select(holder => holder.URI)).ToHashSet()))
        {
            Log.WriteLine($"Deleting {asset.Alias} was cancelled.");
            return false;
        }

        // What closing the editors saved is part of it now
        if (await PlanAsync(asset, deletedByUri) is not { } again || unlessNamed && again.LeftAsTheyAre.Count > 0)
        {
            return false;
        }

        var folders = assetManager.GetAllAssetsOf<Folder>();
        // What's in a chunk's file goes out of it at once
        using (Chunks.ChunkWriteBatch.Begin())
        {
            foreach (var deletedAsset in assetsToDelete)
            {
                foreach (var folder in folders)
                {
                    folder.Children.Remove(deletedAsset.URI);
                }

                var aliases = PackAliasesOf(deletedAsset).ToList();
                deletedAsset.Delete();
                foreach (var alias in aliases)
                {
                    assetManager.RemoveUri(alias);
                }
            }
        }

        var deletedAssetsSet = assetsToDelete.ToHashSet();
        foreach (var internalAsset in assetManager.GetAssets().Where(a => a.IsInternal && a.InternalOwner != null && deletedAssetsSet.Contains(a.InternalOwner)).ToList())
        {
            assetManager.RemoveAsset(internalAsset);
        }

        // Placeholders are made only after the deletion since they could otherwise end up in a deleted folder. A holder kept in the project's
        // overrides (one of the game's assets) gets the project's placeholders, nothing's made in a read-only package
        var placeholders = new HashSet<LabURI>();
        using (Chunks.ChunkWriteBatch.Begin())
        {
            foreach (var (dependent, required) in again.Placeholders)
            {
                var own = required.ToDictionary(uri => uri, uri => PlaceholderAssets.GetOrCreateFor(deletedByUri[uri], dependent));
                placeholders.UnionWith(own.Keys);
                dependent.FixDeletedReferences(new DeletedReferenceFixer(deletedAssets, own));
                dependent.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData | SerializationFlags.FixReferences);
            }
        }

        foreach (var (holder, materials) in again.Materials)
        {
            placeholders.UnionWith(materials);
            GiveModelPlaceholders(holder, materials.ToDictionary(uri => uri.ToString(), uri => PlaceholderAssets.GetOrCreateFor(deletedByUri[uri], holder).ToString()));
        }

        foreach (var profile in again.Profiles)
        {
            DropChunks(profile, deletedAssets);
        }

        editors?.ForgetDeletedAssets(deletedAssets);
        Global.LevelSelect.RemoveChunks(assetsToDelete.OfType<LevelChunk>());
        Log.WriteLine($"Deleted {assetsToDelete.Count} assets and fixed references in {again.Placeholders.Count + again.Materials.Count} assets" +
                      (again.Profiles.Count > 0 ? $" and {again.Profiles.Count} build profiles" : string.Empty));
        if (placeholders.Count > 0)
        {
            Log.WriteLine($"Replaced references to {placeholders.Count} deleted assets with placeholders");
        }

        if (again.LeftAsTheyAre.Count > 0)
        {
            Log.WriteLine($"{Names(again.LeftAsTheyAre)} still name what was deleted", Log.LogType.Warning);
        }

        return true;
    }

    // What deleting the assets fixes, and what it leaves as it is
    private sealed class Plan
    {
        // What links to them in itself or its JSON data, with the deleted assets it needs placeholders of
        public Dictionary<IAsset, IReadOnlySet<LabURI>> Placeholders { get; } = new();
        // Model files naming deleted materials, which they get the placeholder of
        public Dictionary<IAsset, List<LabURI>> Materials { get; } = new();
        // Build profiles leaving deleted chunks out, by their paths
        public List<string> Profiles { get; } = [];
        // What keeps naming them: scripts, prefabs, model files' other links, what the fixer doesn't reach
        public List<string> LeftAsTheyAre { get; } = [];

        public IEnumerable<IAsset> Holders => Placeholders.Keys.Concat(Materials.Keys);
    }

    // Who links to the assets, through the project's link index, and whether every link that needs a placeholder can get one: none once it's
    // said why not
    private static async Task<Plan?> PlanAsync(IAsset asset, IReadOnlyDictionary<LabURI, IAsset> deleted)
    {
        var deletedAssets = deleted.Keys.ToHashSet();
        Linking linking;
        try
        {
            linking = await ProjectLinks.HoldersAsync(deletedAssets, holder => deletedAssets.Contains(holder.URI));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            Log.WriteLine($"Can't delete {asset.Alias}, what links to it couldn't be found: {exception.Message}", Log.LogType.Error);
            return null;
        }

        var plan = new Plan();
        var canDelete = true;
        foreach (var dependent in linking.Metadata)
        {
            var finder = new DeletedReferenceFixer(deletedAssets);
            dependent.FixDeletedReferences(finder);
            // Links no member of its marks keeps stay as they are: a script's or command pack's (said once with the scripts), a URI in data
            // the fixer doesn't walk
            if (!finder.FoundReferences)
            {
                if (!linking.Scripts.Contains(dependent))
                {
                    plan.LeftAsTheyAre.Add(dependent.Alias);
                }

                continue;
            }

            plan.Placeholders[dependent] = finder.RequiredPlaceholders;
            foreach (var missingPlaceholder in finder.RequiredPlaceholders.Select(uri => deleted[uri]).Distinct().Where(required => !PlaceholderAssets.CanReplace(required, deletedAssets)))
            {
                Log.WriteLine($"Can't delete {asset.Alias}, {dependent.Alias} requires {missingPlaceholder.Alias} and there is no placeholder {missingPlaceholder.Type.Name} that could replace it.", Log.LogType.Error);
                canDelete = false;
            }
        }

        foreach (var holder in linking.ModelFiles)
        {
            var named = linking.Links.Where(link => link.Holder == holder.URI.ToString() && link.Kind == LinkExtractors.Model && link.Target is { } target && deleted.ContainsKey(target))
                .Select(link => link.Target!).Distinct().ToList();
            var materials = named.Where(uri => deleted[uri] is Material).ToList();
            foreach (var material in materials.Select(uri => deleted[uri]).Where(material => !PlaceholderAssets.CanReplace(material, deletedAssets)))
            {
                Log.WriteLine($"Can't delete {asset.Alias}, {holder.Alias} requires {material.Alias} and there is no placeholder {material.Type.Name} that could replace it.", Log.LogType.Error);
                canDelete = false;
            }

            if (materials.Count > 0)
            {
                plan.Materials[holder] = materials;
            }

            if (named.Count > materials.Count)
            {
                plan.LeftAsTheyAre.Add($"{holder.Alias}'s model file");
            }
        }

        // Scripts and command packs naming what's deleted (a behaviour, an object, a default chunk's collision surface) keep their names and
        // URIs: deleting leaves them as they are, for their writers to fix
        plan.LeftAsTheyAre.AddRange(linking.Scripts.Select(ScriptHolders.Describe));
        var project = (TT_Lab.Project.Project)ProjectContext.Current!;
        foreach (var file in linking.Files.GroupBy(link => link.Holder))
        {
            var holder = LinkHolder.OfFile(file.Key[LinkHolder.FilePrefix.Length..], project.ProjectPath);
            if (file.All(link => link.Kind == LinkExtractors.Profile))
            {
                plan.Profiles.Add(holder.PrimaryFile);
                continue;
            }

            plan.LeftAsTheyAre.Add(file.Any(link => link.Kind == LinkExtractors.Prefab) ? $"the prefab {Path.GetFileNameWithoutExtension(holder.File)}" : holder.File!);
        }

        return canDelete ? plan : null;
    }

    private static IEnumerable<LabURI> PackAliasesOf(IAsset asset) => asset is BehaviourCommandsSequence sequence ? sequence.BehaviourGraphLinks.Values : [];

    // The model file names the project's placeholder material in place of the deleted ones: a game's asset's in the project's override of it
    private static void GiveModelPlaceholders(IAsset holder, IReadOnlyDictionary<string, string> map)
    {
        var path = holder.FullDataPath;
        if (!File.Exists(path) || AssetLinks.ReplaceModelMaterials(File.ReadAllBytes(path), map) is not { } bytes)
        {
            return;
        }

        if (OverrideWriter.Takes(holder) && holder is SerializableAsset layered)
        {
            OverrideWriter.SaveEdited(layered, OverrideDocuments.Package(layered, null), bytes);
            layered.ReadSaved();
        }
        else
        {
            AssetLinks.WriteBytes(path, bytes);
        }

        // What its data made of the old file (its parts' materials) is made again of the new one
        if (holder.IsLoaded)
        {
            holder.UnloadData();
        }

        var assetManager = AssetManager.Get();
        foreach (var owned in assetManager.GetAssets().Where(owned => owned.IsInternal && owned.InternalOwner == holder).ToList())
        {
            assetManager.RemoveAsset(owned);
        }
    }

    // The build profile leaves the deleted chunks out no more
    private static void DropChunks(string path, IReadOnlySet<LabURI> deleted)
    {
        var (text, bom) = AssetLinks.ReadText(path);
        var profile = JObject.Parse(text);
        if (profile[nameof(BuildProfile.ExcludedChunks)] is not JArray chunks)
        {
            return;
        }

        var dropped = chunks.Where(chunk => chunk.Type == JTokenType.String && deleted.Contains(new LabURI((string)chunk!))).ToList();
        if (dropped.Count == 0)
        {
            return;
        }

        foreach (var chunk in dropped)
        {
            chunk.Remove();
        }

        AssetLinks.WriteText(path, profile.ToString(Formatting.Indented), bom);
    }

    private static string Names(IReadOnlyList<string> names)
    {
        const int shown = 5;
        if (names.Count <= shown)
        {
            return names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
        }

        return $"{string.Join(", ", names.Take(shown))} and {names.Count - shown} more";
    }

    // Contained assets come before their containers so folders get deleted last
    private static List<IAsset> CollectAssetsToDelete(IAsset asset)
    {
        var assetManager = AssetManager.Get();
        var result = new List<IAsset>();
        var collected = new HashSet<LabURI>();
        Collect(asset);
        return result;

        void Collect(IAsset current)
        {
            if (!collected.Add(current.URI))
            {
                return;
            }

            // What's taken out of a chunk is in its file too
            var containedAssets = current switch
            {
                Folder folder => folder.Children,
                LevelChunk chunk => chunk.ChunkResources.Concat(ChunkTakeOut.TakenOutOf(chunk).Select(taken => taken.URI)).ToList(),
                _ => []
            };
            foreach (var contained in containedAssets.Where(assetManager.DoesAssetExist).ToList())
            {
                Collect(assetManager.GetAsset(contained));
            }

            result.Add(current);
        }
    }
}
