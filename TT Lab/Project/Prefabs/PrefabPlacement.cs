using System;
using System.Collections;
using System.IO;
using System.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Project.Prefabs;

/// <summary>
/// What the prefabs need of a chunk's document, which the core's <see cref="PrefabLibrary"/> knows nothing of: what its selection can be
/// saved as, whether the chunk has the resource a prefab goes into, and putting an element into its list
/// </summary>
internal static class PrefabPlacement
{
    /// <summary>
    /// What the selection in a chunk's document can be saved as: the resource's node in the document and the element of it the selection
    /// stands for, if any. The resources a chunk has once (scenery, dynamic scenery, collision, chunk links, particles) can't be prefabs
    /// themselves, the elements of their lists can. Elements of an instance or of another element are saved with what they belong to
    /// </summary>
    public static bool TryGetSource(PropertyNode resource, PropertyNode? element, out PrefabSource source, out string reason)
    {
        source = null!;
        var dataNode = resource.Path.EndsWith("[data]", StringComparison.Ordinal) ? resource : resource.Find("[data]");
        if (dataNode?.GetValue() is not SerializableInstance asset)
        {
            reason = "Only what a chunk holds can be a prefab";
            return false;
        }

        if (element == null)
        {
            if (asset.LayoutID == null)
            {
                reason = $"{PrefabLibrary.Describe(asset.GetType())} exists once in a chunk, its parts can be prefabs";
                return false;
            }

            reason = string.Empty;
            source = new PrefabSource(asset, null, null, asset.Alias);
            return true;
        }

        if (asset.LayoutID != null)
        {
            reason = $"It's a part of {PrefabLibrary.Describe(asset.GetType()).ToLowerInvariant()} {asset.Alias}, save that instead";
            return false;
        }

        if (element.Parent is not { } list || !list.Path.StartsWith($"{dataNode.Path}.", StringComparison.Ordinal) || element.GetValue() is not { } value)
        {
            reason = "Only the parts of the chunk's resources can be prefabs";
            return false;
        }

        var listPath = list.Path[(dataNode.Path.Length + 1)..];
        if (listPath.Contains('['))
        {
            reason = "It's a part of another part, save that one instead";
            return false;
        }

        reason = string.Empty;
        source = new PrefabSource(asset, value, listPath, (value as IDocumentModel)?.DocumentName ?? PrefabLibrary.Describe(value.GetType()));
        return true;
    }

    /// <summary>
    /// Whether the prefab can go into the chunk (<see cref="PrefabLibrary.CanPlace"/>): whether the chunk has the resource an element or
    /// scenery meshes go into is read off its open document, without one it has none
    /// </summary>
    public static bool CanPlace(PrefabLibrary library, Prefab prefab, LevelChunk chunk, DocumentViewModel? document, out string reason)
    {
        // Only looked for where it's needed: a folder of the Prefabs panel asks for every prefab in it
        var chunkHasResource = PrefabLibrary.NeedsResource(prefab) && document != null && FindResource(document, prefab) != null;
        return library.CanPlace(prefab, chunk, chunkHasResource, out reason);
    }

    /// <summary>
    /// Puts the prefab's element at the end of its list in the chunk's document, recorded in the document's history
    /// </summary>
    public static PropertyNode PlaceElement(Prefab prefab, DocumentViewModel document)
    {
        if (prefab.Kind != PrefabKind.Element || prefab.ListPath == null)
        {
            throw new InvalidOperationException($"Prefab {prefab.Name} isn't a part of a resource");
        }

        var resource = FindResource(document, prefab) ?? throw new InvalidOperationException($"The chunk has no {PrefabLibrary.Describe(PrefabLibrary.ResolveType(prefab.AssetType)).ToLowerInvariant()}");
        var list = resource.Find(prefab.ListPath) ?? throw new InvalidDataException($"{PrefabLibrary.Describe(PrefabLibrary.ResolveType(prefab.AssetType))} has no {prefab.ListPath}");
        var value = PrefabLibrary.DeserializeElement(prefab);
        if (list.IsFull)
        {
            throw new InvalidOperationException($"{prefab.ListPath} has {list.MaxElements}, as many as the game takes");
        }

        var count = (list.GetValue() as IList)?.Count ?? list.Children.Count;
        return list.InsertElement(count, value) ?? throw new InvalidOperationException($"{prefab.ListPath} can't take elements");
    }

    /// <summary>
    /// The resource's data node in the chunk's document, the chunk's own version of it
    /// </summary>
    public static PropertyNode? FindResource(DocumentViewModel document, Prefab prefab)
    {
        if (TypeKeys.Resolve(prefab.AssetType) is not { } type)
        {
            return null;
        }

        var resources = document.PropertyGraph.Root.Find(nameof(LevelChunk.ChunkResources));
        return resources?.Children.Select(resource => resource.Find("[data]"))
            .FirstOrDefault(data => data?.GetValue()?.GetType() == type);
    }
}
