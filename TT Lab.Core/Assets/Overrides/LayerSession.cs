using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Project;
using TT_Lab.Util;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// What a document's editors show of the layers of the game's assets they edit (one per document): which assets' edits go into the
/// project's overrides of them, what the project has of its own in each against the layers below (<see cref="OwnValues"/>), the values of
/// the layers below, and what a chunk's view of a shared asset goes back to. Worked out of the asset as it is in memory and kept until it
/// changes (<see cref="Invalidate"/>)
/// </summary>
internal sealed class LayerSession
{
    private readonly Dictionary<IAsset, Documents> _documents = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<IAsset> _withFiles = new(ReferenceEqualityComparer.Instance);
    // Whether a data file of the project's is the bytes it took the place of, by its stamp: an identical one isn't the project's own
    private readonly Dictionary<string, (long Length, DateTime Written, bool Identical)> _replacements = new(AssetFileStamps.PathComparer);

    // The documents the layers below make of the asset and the one it makes now, the values of its own
    private sealed record Documents(JObject Below, JObject Current, ListRules Rules, OwnValueSet Own);

    /// <summary>
    /// What an asset of the document has of its own may have changed: what shows it looks again
    /// </summary>
    public event Action<IAsset>? Changed;

    private static IProject? Project => ProjectContext.Current;

    /// <summary>
    /// Whether the asset's edits go into the project's override of it: one of the game's assets while their packages are read-only, or one
    /// the project overrides in legacy mode (<see cref="PackageAccess.SavesIntoOverride"/>), that the game's files have (one made in it
    /// and never written has nothing below it, the writer refuses it)
    /// </summary>
    public bool IsLayered(IAsset asset) => PackageAccess.SavesIntoOverride(asset, Project) && HasFiles(asset);

    private bool HasFiles(IAsset asset)
    {
        if (_withFiles.Contains(asset))
        {
            return true;
        }

        if (asset is SerializableAsset { IsUnsaved: true } || !File.Exists(Path.Combine(asset.FullPath, $"{asset.Name}.json")))
        {
            return false;
        }

        _withFiles.Add(asset);
        return true;
    }

    /// <summary>
    /// What the project has of its own in the asset against the layers below, by the paths of its document
    /// </summary>
    public OwnValueSet OwnValues(IAsset asset) => DocumentsOf(asset).Own;

    /// <summary>
    /// Whether the node at the path of the asset's document shows something of the project's own: the asset itself (the empty path) when
    /// it has anything
    /// </summary>
    public bool Marks(IAsset asset, string path) => path.Length == 0 ? !OwnValues(asset).IsEmpty : OwnValues(asset).Marks(path);

    /// <summary>
    /// The value the layers below have at the path of the asset's document, through keyed lists by key: none where they have none (what the
    /// project added)
    /// </summary>
    public JToken? BaselineValue(IAsset asset, string path)
    {
        var documents = DocumentsOf(asset);
        return global::TT_Lab.Assets.Overrides.OwnValues.BaselineValueAt(documents.Below, documents.Current, path, documents.Rules);
    }

    /// <summary>
    /// The asset's value at the path as it is
    /// </summary>
    public JToken? CurrentValue(IAsset asset, string path) => JsonPaths.Find(DocumentsOf(asset).Current, path)?.DeepClone();

    /// <summary>
    /// The asset and its data as the layers below make them, made anew for what's set of them (<see cref="BaselinePath"/> finds a value of
    /// the asset there), with what makes the asset an asset of its package the asset's
    /// </summary>
    public (IAsset Asset, AbstractAssetData? Data) BaselineObjects(IAsset asset) => Detached(asset, DocumentsOf(asset).Below);

    /// <summary>
    /// Where the value at the path of the asset's document is in the layers below's, none where they have none
    /// </summary>
    public string? BaselinePath(IAsset asset, string path)
    {
        var documents = DocumentsOf(asset);
        return global::TT_Lab.Assets.Overrides.OwnValues.BaselinePathAt(documents.Below, documents.Current, path, documents.Rules);
    }

    /// <summary>
    /// Whether a chunk's view of the shared asset has what it goes back to (<see cref="ViewBaseline"/>): the asset or the chunk is one of the
    /// game's whose edits go into the project's overrides
    /// </summary>
    public bool HasViewBaseline(LevelChunk chunk, IAsset asset) => IsLayered(asset) || IsLayered(chunk);

    /// <summary>
    /// The document a chunk's view of the shared asset goes back to: the asset as the layers below make it with the chunk's own values of it
    /// the layers below the project's have, when the chunk is one of the game's
    /// </summary>
    public JObject ViewBaseline(LevelChunk chunk, IAsset asset)
    {
        var store = Project!.Overrides;
        var document = store.Baseline(asset, HasJsonData(asset));
        if (!IsLayered(chunk) || store.Baseline(chunk, false)[nameof(LevelChunk.Overrides)] is not JArray entries)
        {
            return document;
        }

        var uri = asset.URI.ToString();
        if (entries.OfType<JObject>().FirstOrDefault(entry => entry[nameof(AssetOverride.Asset)]?["_uri"]?.ToString() == uri)?[nameof(AssetOverride.Values)] is JObject values)
        {
            AssetOverrides.Apply(document, values.Properties().Select(value => new KeyValuePair<string, JToken>(value.Name, value.Value)));
        }

        return document;
    }

    /// <summary>
    /// The asset and its data as a document of its package has them (<see cref="OverrideDocuments.Package"/>), with what makes the asset an
    /// asset of its package the asset's: made anew, nothing else has them. The data is the asset's (its <c>AssetData</c>)
    /// </summary>
    public static (IAsset Asset, AbstractAssetData? Data) Detached(IAsset asset, JObject document)
    {
        var metadata = JObject.FromObject(asset);
        foreach (var property in metadata.Properties().Where(property => OverrideDocuments.IsValue(asset.GetType(), property.Name)).ToList())
        {
            property.Remove();
        }

        foreach (var (name, value) in document)
        {
            if (name != AssetOverrides.DataProperty)
            {
                metadata[name] = value!.DeepClone();
            }
        }

        var detached = (IAsset)Activator.CreateInstance(asset.GetType())!;
        detached.Deserialize(metadata.ToString(Formatting.None));
        if (document[AssetOverrides.DataProperty] is not { } json || AssetFiles.DataTypeOf(asset) is not { } dataType)
        {
            return (detached, null);
        }

        var data = (AbstractAssetData)Activator.CreateInstance(dataType, detached)!;
        data.PopulateFrom(json.ToString(Formatting.None));
        // Never a data scope's, nothing else has the asset
        if (detached is SerializableAsset serializable)
        {
            serializable.SetViewData(data);
        }
        else
        {
            detached.SetData(data);
        }

        return (detached, data);
    }

    /// <summary>
    /// The asset changed: what it has of its own is worked out again when it's asked for, what shows it hears of it
    /// </summary>
    public void Invalidate(IAsset asset)
    {
        _documents.Remove(asset);
        Changed?.Invoke(asset);
    }

    private Documents DocumentsOf(IAsset asset)
    {
        if (_documents.TryGetValue(asset, out var kept))
        {
            return kept;
        }

        var store = Project!.Overrides;
        var data = asset is SerializableAsset { IsLoaded: true, AssetData: { } loaded } && AssetOverrides.CanOverrideData(loaded.GetType()) ? loaded : null;
        var below = store.Baseline(asset, data != null);
        var current = OverrideDocuments.Package(asset, data);
        var rules = ListRules.For(asset, data);
        var documents = new Documents(below, current, rules, global::TT_Lab.Assets.Overrides.OwnValues.Of(below, current, rules, HasOwnDataFile(store, asset)));
        _documents[asset] = documents;
        return documents;
    }

    private static bool HasJsonData(IAsset asset) => AssetFiles.DataTypeOf(asset) is { } type && AssetOverrides.CanOverrideData(type);

    // Data that isn't JSON the project has a file of its own of, other bytes than the ones it took the place of
    private bool HasOwnDataFile(OverrideStore store, IAsset asset)
    {
        if (HasJsonData(asset) || store.ProjectOverrideOf(asset) is not { Override.Data: { } replacement, ReplacementPath: { } path })
        {
            return false;
        }

        var file = new FileInfo(path);
        if (!file.Exists)
        {
            return false;
        }

        if (!_replacements.TryGetValue(path, out var known) || known.Length != file.Length || known.Written != file.LastWriteTimeUtc)
        {
            known = (file.Length, file.LastWriteTimeUtc, FileListing.Sha256OfFile(path) == replacement.BaseSha256);
            _replacements[path] = known;
        }

        return !known.Identical;
    }
}
