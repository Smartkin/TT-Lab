using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;

namespace TT_Lab.Assets;

/// <summary>
/// Taking instances out of their chunks and putting them back: the game's assets can't be deleted while their packages are read-only, so
/// deleting one of a game's chunk's instances takes it out of the chunk (its resources, through the project's override of the chunk) and fixes
/// what linked to it the way deleting does, through the overrides of the assets that hold the links. What's taken out stays an asset of the
/// chunk's path, its ID taken, and can be put back
/// </summary>
internal static class ChunkTakeOut
{
    /// <summary>
    /// Whether deleting the asset takes it out of its chunk instead: one of a game's chunk's layout instances while the game's packages are
    /// read-only
    /// </summary>
    public static bool TakesOut(IAsset asset)
    {
        return PackageAccess.IsReadOnly(asset.Package) && IsChunkInstance(asset) && LevelChunk.Owning(asset) != null;
    }

    /// <summary>
    /// Whether the asset is one of a chunk's layout instances that the chunk doesn't list: taken out of it (the game's while their packages
    /// are read-only, the project's additions and what a scene took out and saved). One never saved has no files to stay, it isn't
    /// </summary>
    public static bool IsTakenOut(IAsset asset)
    {
        return IsChunkInstance(asset) && asset is SerializableAsset { IsUnsaved: false } && LevelChunk.Owning(asset) is { } chunk && !chunk.ChunkResources.Contains(asset.URI);
    }

    /// <summary>
    /// The layout instances the chunk owns (<see cref="LevelChunk.Owns"/>) and doesn't list, in the order of their URIs
    /// </summary>
    public static IReadOnlyList<IAsset> TakenOutOf(LevelChunk chunk) => TakenOutOf([chunk])[chunk];

    /// <summary>
    /// What's taken out of each of the chunks, the instances gone over once for all of them
    /// </summary>
    public static IReadOnlyDictionary<LevelChunk, IReadOnlyList<IAsset>> TakenOutOf(IReadOnlyCollection<LevelChunk> chunks)
    {
        var assets = AssetManager.Get();
        var byPlace = chunks.Where(chunk => chunk.AdditionalPath != null).GroupBy(chunk => (chunk.HomePackage(), chunk.AdditionalPath!))
            .ToDictionary(group => group.Key, group => group.ToList());
        var found = chunks.ToDictionary(chunk => chunk, _ => new List<IAsset>());
        foreach (var asset in LayoutInstanceTypes.SelectMany(assets.GetAllAssetsOf))
        {
            if (!IsChunkInstance(asset) || asset is not SerializableAsset { IsUnsaved: false, Chunk: var path } || !byPlace.TryGetValue((asset.HomePackage(), path), out var owners))
            {
                continue;
            }

            foreach (var chunk in owners.Where(chunk => !chunk.ChunkResources.Contains(asset.URI)))
            {
                found[chunk].Add(asset);
            }
        }

        return found.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<IAsset>)pair.Value.OrderBy(asset => asset.URI.ToString(), System.StringComparer.Ordinal).ToList());
    }

    // The asset manager keeps assets by their own types
    private static readonly System.Type[] LayoutInstanceTypes = typeof(SerializableInstance).Assembly.GetTypes()
        .Where(type => type is { IsAbstract: false, IsClass: true } && type.IsAssignableTo(typeof(SerializableInstance))).ToArray();

    // A layout's instance, what a chunk's scene places and takes out: its scenery, collision, links and particles stay with it
    private static bool IsChunkInstance(IAsset asset) => asset is SerializableInstance { LayoutID: not null, Chunk: not null } && !asset.IsInternal;

    /// <summary>
    /// Why the asset can't be taken out of its chunk, none when it can
    /// </summary>
    public static string? WhyNotTakenOut(IAsset asset)
    {
        if (!IsChunkInstance(asset) || LevelChunk.Owning(asset) is not { } chunk)
        {
            return $"{asset.Alias} isn't one of a chunk's instances";
        }

        if (WhyStays(asset) is { } stays)
        {
            return stays;
        }

        if (!chunk.ChunkResources.Contains(asset.URI))
        {
            return $"{asset.Alias} is taken out of {chunk.Alias} already";
        }

        return null;
    }

    /// <summary>
    /// Why the asset stays in its chunk whatever takes it out (the tree's Delete, the chunk's scene, its Chunk Resources panel), none when it
    /// can go: the game finds the default chunk's collision surfaces by their IDs, which have to go without gaps
    /// (CollisionSurfaceData.CheckPlace)
    /// </summary>
    public static string? WhyStays(IAsset asset)
    {
        return asset is CollisionSurface && LevelChunk.Owning(asset) is { IsGlobalDefaultChunk: true }
            ? $"{asset.Alias} is one of the default chunk's collision surfaces, which every chunk's collision finds by its ID"
            : null;
    }

    /// <summary>
    /// Takes the instances out of their chunks and fixes what links to them the way deleting them would (<see cref="DeletedReferenceFixer"/>):
    /// the editors showing what changes close first, asking about their unsaved changes, then the chunks and the assets the project's link
    /// index finds linking to them are saved (the game's into the project's overrides). It can't be undone, like deleting. False when nothing
    /// was taken out
    /// </summary>
    public static async Task<bool> TakeOutAsync(IReadOnlyCollection<IAsset> instances)
    {
        if (instances.Count == 0)
        {
            return false;
        }

        var names = string.Join(", ", instances.Select(instance => instance.Alias));
        if (instances.Select(WhyNotTakenOut).FirstOrDefault(why => why != null) is { } refused)
        {
            Log.WriteLine($"Can't take {names} out: {refused}.", Log.LogType.Error);
            return false;
        }

        var removed = instances.Select(instance => instance.URI).ToHashSet();
        if (await DependentsAsync(instances, removed, names) is not { } dependents)
        {
            return false;
        }

        var editors = EditorHost.Current;
        if (editors != null && !await editors.CloseEditorsReferencing(removed.Concat(dependents.Keys.Select(dependent => dependent.URI)).ToHashSet()))
        {
            Log.WriteLine($"Taking {names} out was cancelled.");
            return false;
        }

        // What closing the editors saved is part of it now
        if (await DependentsAsync(instances, removed, names) is not { } again)
        {
            return false;
        }

        var byUri = instances.ToDictionary(instance => instance.URI);
        using (Chunks.ChunkWriteBatch.Begin())
        {
            foreach (var (dependent, required) in again)
            {
                var own = required.ToDictionary(uri => uri, uri => PlaceholderAssets.GetOrCreateFor(byUri[uri], dependent));
                dependent.FixDeletedReferences(new DeletedReferenceFixer(removed, own));
                dependent.Serialize(SerializationFlags.SetDirectoryToAssets | SerializationFlags.SaveData | SerializationFlags.FixReferences);
            }
        }

        Log.WriteLine($"Took {names} out of {string.Join(", ", instances.Select(LevelChunk.Owning).OfType<LevelChunk>().Distinct().Select(chunk => chunk.Alias))} " +
                      $"and fixed the links to {(instances.Count == 1 ? "it" : "them")} in {again.Count} assets");
        if (editors != null)
        {
            MainThread.Current.Post(() => _ = editors.ShowChangedAssets(instances.Concat(again.Keys).ToList()));
        }

        return true;
    }

    // What the project's link index finds linking to the instances in itself or its JSON data (the chunks among them, which list the
    // instances), with the instances it needs placeholders of: none once it's said why they can't go
    private static async Task<Dictionary<IAsset, IReadOnlySet<LabURI>>?> DependentsAsync(IReadOnlyCollection<IAsset> instances, IReadOnlySet<LabURI> removed, string names)
    {
        Linking linking;
        try
        {
            linking = await ProjectLinks.HoldersAsync(removed, asset => removed.Contains(asset.URI));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.WriteLine(exception.ToString(), Log.LogType.Debug);
            Log.WriteLine($"Can't take {names} out, what links to {(instances.Count == 1 ? "it" : "them")} couldn't be found: {exception.Message}", Log.LogType.Error);
            return null;
        }

        var byUri = instances.ToDictionary(instance => instance.URI);
        var dependents = new Dictionary<IAsset, IReadOnlySet<LabURI>>();
        foreach (var dependent in linking.Metadata)
        {
            var finder = new DeletedReferenceFixer(removed);
            dependent.FixDeletedReferences(finder);
            if (finder.RequiredPlaceholders.Select(uri => byUri[uri]).FirstOrDefault(instance => !PlaceholderAssets.CanReplace(instance, removed)) is { } lacking)
            {
                Log.WriteLine($"Can't take {names} out: {dependent.Alias} requires {lacking.Alias} and there is no placeholder {lacking.Type.Name} that could replace it.",
                    Log.LogType.Error);
                return null;
            }

            dependents[dependent] = finder.RequiredPlaceholders;
        }

        return dependents;
    }

    /// <summary>
    /// Why the instance can't be put back into its chunk, none when it can: it isn't taken out of one, or one the chunk lists has its ID among
    /// the chunk's elements of its kind and layout (one made where it was deleted in legacy mode, which frees an ID, is the project's
    /// addition of that ID once legacy mode is off): a build makes one item of an ID in a layout's section and leaves the other out
    /// </summary>
    public static string? WhyNotPutBack(IAsset instance)
    {
        if (!IsTakenOut(instance) || LevelChunk.Owning(instance) is not { } chunk)
        {
            return "it isn't taken out of a chunk";
        }

        var assets = AssetManager.Get();
        var holder = chunk.ChunkResources.Where(assets.DoesAssetExist).Select(assets.GetAsset)
            .FirstOrDefault(listed => listed.Section == instance.Section && listed.LayoutID == instance.LayoutID && listed.ID == instance.ID);
        return holder == null
            ? null
            : $"{holder.Alias} has its ID ({instance.ID}) in {chunk.Alias}'s layout {instance.LayoutID}, a chunk builds one of them: delete {holder.Alias} first";
    }

    /// <summary>
    /// Puts an instance taken out of its chunk back among its resources: one of the game's where the game's chunk has it among the instances
    /// it keeps, ahead of what the project added (so the project's override of the chunk has nothing left of it), another at the end. The
    /// chunk's editors close first, asking about their unsaved changes, and the chunk is saved. False when it wasn't put back, said why
    /// (<see cref="WhyNotPutBack"/>)
    /// </summary>
    public static async Task<bool> PutBackAsync(IAsset instance)
    {
        if (WhyNotPutBack(instance) is { } why)
        {
            Log.WriteLine($"{instance.Alias} isn't put back: {why}", Log.LogType.Warning);
            return false;
        }

        var chunk = LevelChunk.Owning(instance)!;
        var editors = EditorHost.Current;
        if (editors != null && !await editors.CloseEditorsReferencing(new HashSet<LabURI> { chunk.URI }))
        {
            Log.WriteLine($"Putting {instance.Alias} back was cancelled.");
            return false;
        }

        chunk.ChunkResources.Insert(PlaceOf(chunk, instance.URI), instance.URI);
        chunk.Serialize(SerializationFlags.SetDirectoryToAssets);
        Log.WriteLine($"Put {instance.Alias} back into {chunk.Alias}");
        if (editors != null)
        {
            MainThread.Current.Post(() => _ = editors.ShowChangedAssets([chunk, instance]));
        }

        return true;
    }

    // Where the layers below the project's have it: before the first of what they have after it that's listed, else right after the last of
    // what they have before it, ahead of what the project appended (the list stays the one below with some taken out and others appended,
    // which the chunk's override keeps as operations, LayerDiff). One the layers below haven't got goes at the end
    private static int PlaceOf(LevelChunk chunk, LabURI uri)
    {
        if (!PackageAccess.IsLayered(chunk) || ProjectContext.Current is not { } project)
        {
            return chunk.ChunkResources.Count;
        }

        var below = (project.Overrides.Baseline(chunk, false)[nameof(LevelChunk.ChunkResources)] as JArray ?? [])
            .Select(element => (string?)element["_uri"]).OfType<string>().ToList();
        var index = below.IndexOf(uri.ToString());
        if (index < 0)
        {
            return chunk.ChunkResources.Count;
        }

        var after = below.Skip(index + 1).ToHashSet();
        var place = chunk.ChunkResources.FindIndex(resource => after.Contains(resource.ToString()));
        if (place >= 0)
        {
            return place;
        }

        var before = below.Take(index).ToHashSet();
        return chunk.ChunkResources.FindLastIndex(resource => before.Contains(resource.ToString())) + 1;
    }
}
