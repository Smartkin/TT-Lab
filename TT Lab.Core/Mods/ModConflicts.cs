using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods;

internal enum ModConflictKind
{
    /// <summary>
    /// Mods set one value to other values: the last one's applies
    /// </summary>
    SameValue,

    /// <summary>
    /// Mods put data files of their own in place of an asset's data: the last one's is read
    /// </summary>
    Replaced,

    /// <summary>
    /// A mod changes what isn't there once the mods before it are applied (a value or an element they took out, an element they have), and
    /// that change is passed over
    /// </summary>
    Skipped
}

/// <summary>
/// What mods do to one asset's value that doesn't combine: the asset, the value's path in its document (<see cref="OverrideDocuments.Package"/>,
/// none for its data file), the mods (their names, in load order), the one whose change applies (none for a change passed over) and what
/// happened
/// </summary>
internal sealed record ModConflict(LabURI Asset, string AssetName, string Path, IReadOnlyList<string> Mods, string? Winner, ModConflictKind Kind, string Description);

/// <summary>
/// Chunks of one version at one path, of different packages: the build writes one of them
/// </summary>
internal sealed record ChunkPathCollision(GamePlatform Version, string Path, IReadOnlyList<LayerAsset> Chunks)
{
    public string Description => $"{string.Join(" and ", Chunks.Select(chunk => $"{chunk.Layer}'s {chunk.Name}"))} are chunks of {Version} at {Path}";
}

/// <summary>
/// What the mods of a project do to each other: values they set differently, data they replace, changes passed over, the assets of one ID of
/// different layers (<see cref="ModIds"/>) with the IDs builds give the later layers' (<see cref="NewIds"/>), and what keeps them from being
/// installed together, chunks at one path
/// </summary>
internal sealed class ModConflictReport(IReadOnlyList<ModConflict> conflicts, IReadOnlyList<ChunkPathCollision> chunkPaths, IReadOnlyList<IdCollision> ids,
    IReadOnlyList<GivenId>? newIds = null)
{
    public IReadOnlyList<ModConflict> Conflicts { get; } = conflicts;

    public IReadOnlyList<ChunkPathCollision> ChunkPaths { get; } = chunkPaths;

    public IReadOnlyList<IdCollision> Ids { get; } = ids;

    /// <summary>
    /// The IDs builds give the later layers' assets of an ID an earlier layer's has
    /// </summary>
    public IReadOnlyList<GivenId> NewIds { get; } = newIds ?? [];

    /// <summary>
    /// Whether the mods can't be built together
    /// </summary>
    public bool Blocks => ChunkPaths.Count > 0;

    /// <summary>
    /// Why the mods can't be built together, a line each
    /// </summary>
    public IReadOnlyList<string> Blocking => ChunkPaths.Select(collision => collision.Description).ToList();
}

/// <summary>
/// The conflicts of a project's mods (shared by TT Lab's Mods window and the ModManager): every asset two or more mods' layers change is put
/// together from its own files the way its layers are applied, what one mod sets over another's value or can't do after the mods before it
/// told, and the data files mods replace compared; the IDs builds give the later layers' assets of one ID, and chunks at one path
/// </summary>
internal static class ModConflicts
{
    public static ModConflictReport Compute(TT_Lab.Project.Project project, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var store = project.Overrides;
        var assets = project.AssetManager;
        var names = project.LoadedMods.ToDictionary(mod => mod.Id, mod => mod.Manifest.Name, StringComparer.Ordinal);
        var conflicts = new List<ModConflict>();
        var layered = store.LayeredAssets;
        var done = 0;
        foreach (var uri in layered.OrderBy(uri => uri.ToString(), StringComparer.Ordinal))
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report((double)done++ / Math.Max(1, layered.Count));
            var layers = store.DeltasOf(uri).Where(layer => !layer.Layer.IsWritable).ToList();
            if (layers.Count < 2 || !assets.DoesAssetExist(uri))
            {
                continue;
            }

            conflicts.AddRange(Of(project, assets.GetAsset(uri), layers, names));
        }

        progress?.Report(1);
        var ids = ModIds.FindCollisions(project);
        return new ModConflictReport(conflicts, ChunkPathCollisions(project), ids, ModIds.NewIds(project, ids));
    }

    private static IEnumerable<ModConflict> Of(TT_Lab.Project.Project project, IAsset asset, IReadOnlyList<LayerOverride> layers, IReadOnlyDictionary<string, string> names)
    {
        string Name(string layer) => names.GetValueOrDefault(layer, layer);

        var document = Document(project, asset, out var dataType);
        var rules = ListRules.For(asset.GetType(), dataType);
        var found = new OverrideConflicts();
        foreach (var layer in layers)
        {
            LayerApply.Apply(document, layer.Metadata, rules, found, layer.Layer.Name);
            if (document[AssetOverrides.DataProperty] != null)
            {
                LayerApply.Apply(document, layer.Data, rules, found, layer.Layer.Name);
            }
        }

        foreach (var conflict in found.Found)
        {
            if (conflict.Kind == OverrideConflictKind.Overwritten)
            {
                yield return new ModConflict(asset.URI, asset.Alias, conflict.Path, [Name(conflict.EarlierLayer!), Name(conflict.Layer)], Name(conflict.Layer), ModConflictKind.SameValue,
                    $"{Name(conflict.Layer)} sets {conflict.Path} of {asset.Alias}, which {Name(conflict.EarlierLayer!)} set to another value: {Name(conflict.Layer)}'s applies");
            }
            else
            {
                var description = new OverrideConflict(conflict.Kind, Name(conflict.Layer), conflict.Path, conflict.EarlierLayer == null ? null : Name(conflict.EarlierLayer)).ToString();
                yield return new ModConflict(asset.URI, asset.Alias, conflict.Path, [Name(conflict.Layer)], null, ModConflictKind.Skipped, $"Of {asset.Alias}: {description}, it's passed over");
            }
        }

        var replacing = layers.Where(layer => layer.ReplacementPath != null).Select(layer => Name(layer.Layer.Name)).ToList();
        if (replacing.Count > 1)
        {
            yield return new ModConflict(asset.URI, asset.Alias, string.Empty, replacing, replacing[^1], ModConflictKind.Replaced,
                $"{string.Join(" and ", replacing)} put data files of their own in place of {asset.Alias}'s: {replacing[^1]}'s is read");
        }
    }

    // The asset's own metadata file, and its data file's JSON when its data is kept as JSON the default way (what layers have values of)
    private static JObject Document(TT_Lab.Project.Project project, IAsset asset, out Type? dataType)
    {
        var document = AssetFiles.ParseObject(AssetFiles.MetadataTextOf(asset));
        dataType = AssetFiles.DataTypeOf(asset);
        if (dataType != null && AssetOverrides.CanOverrideData(dataType) && asset is SerializableAsset serializable)
        {
            if (serializable.IsEmbedded)
            {
                if (Assets.Chunks.EmbeddedAssets.DataOf(serializable) is { } text)
                {
                    document[AssetOverrides.DataProperty] = AssetFiles.ParseToken(text);
                }

                return document;
            }

            var data = Path.Combine(project.ProjectPath, serializable.RetailDataLoadPath);
            if (File.Exists(data))
            {
                document[AssetOverrides.DataProperty] = AssetFiles.ReadJson(data);
            }
        }

        return document;
    }

    // Two packages' chunks of a version at one path (their paths compared without case or separators, like the game's file system's), the
    // game's included: the build writes the first of them
    private static IReadOnlyList<ChunkPathCollision> ChunkPathCollisions(TT_Lab.Project.Project project)
    {
        return project.AssetManager.GetAllAssetsOf<LevelChunk>()
            .Where(chunk => !string.IsNullOrEmpty(chunk.AdditionalPath))
            .GroupBy(chunk => (Version: project.VersionOf(chunk), Path: chunk.AdditionalPath!.Replace('\\', '/').ToLowerInvariant()))
            .Where(group => group.Select(chunk => chunk.Package).Distinct().Count() > 1)
            .OrderBy(group => group.Key.Version).ThenBy(group => group.Key.Path, StringComparer.Ordinal)
            .Select(group => new ChunkPathCollision(group.Key.Version, group.Key.Path,
                group.Select(chunk => ModIds.Of(project, chunk)).OrderBy(chunk => chunk.Asset.ToString(), StringComparer.Ordinal).ToList()))
            .ToList();
    }
}
