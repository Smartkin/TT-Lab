using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Project;
using TT_Lab.Project.Build;

namespace TT_Lab.Pc;

// A chunk and what its file is made of: what a build puts into it, the values of its own of what it shares that the port is to know, and, once they're made,
// its scenery's parts
internal sealed class LevelSource
{
    // What the PS2's chunk files are packed with, nothing of the object itself: a level's copy of a startup object lists and holds nothing, and the
    // game skips it anyway, it has the startup's
    private static readonly string[] PackingValues = [nameof(GameObjectData.ReferencesResources), nameof(GameObjectData.GraphsWithoutStarter), nameof(GameObjectData.BehaviourPack)];

    private readonly HashSet<LabURI> _assets = [];

    public LevelSource(LevelChunk chunk)
    {
        Chunk = chunk;
        IsDefault = chunk.IsGlobalDefaultChunk;
        // The chunk's path has the separators of the system its project was made on
        Path = IsDefault ? "default" : string.Join('/', chunk.AdditionalPath!.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Skip(1));
        foreach (var @override in chunk.Overrides)
        {
            var values = @override.Values.Where(value => !IsPacking(@override.Asset, value.Key)).ToDictionary(value => value.Key, value => value.Value, StringComparer.Ordinal);
            if (values.Count > 0 && AssetManager.Get().DoesAssetExist(@override.Asset))
            {
                Values[@override.Asset] = values;
            }
        }
    }

    public LevelChunk Chunk { get; }

    public bool IsDefault { get; }

    public string Path { get; }

    public string File => $"{PcFormat.LevelsFolder}/{Path}.json";

    // The chunk's own values of what it shares with others, by the asset
    public Dictionary<LabURI, Dictionary<string, JToken>> Values { get; } = [];

    // What a build puts into the chunk, none while it isn't listed (it failed)
    public ChunkListing? Listing { get; private set; }

    // What the level's models and scenery draw with, by URIs
    public HashSet<string> Materials { get; } = new(StringComparer.Ordinal);

    public JObject? Scenery { get; set; }

    public SortedSet<string> Meshes { get; } = new(StringComparer.Ordinal);

    public string? Collision { get; set; }

    public string? DynamicScenery { get; set; }

    public void SetListing(ChunkListing listing)
    {
        Listing = listing;
        _assets.UnionWith(listing.Assets.Select(asset => asset.URI));
        if (Chunk.Skydome != LabURI.Empty)
        {
            _assets.Add(Chunk.Skydome);
        }
    }

    // Whether a build puts the asset into the chunk
    public bool Has(LabURI uri) => _assets.Contains(uri);

    // The asset as the chunk has it, none when it has no values of its own of it
    public IAsset? ViewOf(IAsset asset) => Values.TryGetValue(asset.URI, out var values) ? AssetOverrides.CreateView(asset, values) : null;

    private static bool IsPacking(LabURI asset, string value)
    {
        return RetailPackages.IsGlobal(asset) && AssetManager.Get().DoesAssetExist(asset) && AssetManager.Get().GetAsset(asset) is GameObject &&
               PackingValues.Any(name => value == $"{AssetOverrides.DataProperty}.{name}" || value.StartsWith($"{AssetOverrides.DataProperty}.{name}[", StringComparison.Ordinal));
    }
}
