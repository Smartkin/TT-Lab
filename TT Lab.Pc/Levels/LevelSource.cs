using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.Project.Build;

namespace TT_Lab.Pc;

// A chunk and what its file is made of: what a build puts into it, the values of its own of what it shares that the port is to know, and, once they're made,
// its scenery's parts
internal sealed class LevelSource
{
    private readonly HashSet<LabURI> _assets = [];
    private readonly Dictionary<LabURI, string> _versions = [];

    public LevelSource(LevelChunk chunk)
    {
        Chunk = chunk;
        IsDefault = chunk.IsGlobalDefaultChunk;
        // The chunk's path has the separators of the system its project was made on
        Path = IsDefault ? "default" : string.Join('/', chunk.AdditionalPath!.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Skip(1));
        foreach (var @override in chunk.Overrides.Where(@override => @override.Values.Count > 0 && AssetManager.Get().DoesAssetExist(@override.Asset)))
        {
            Values[@override.Asset] = @override.Values;
            _versions[@override.Asset] = Path;
        }
    }

    public LevelChunk Chunk { get; }

    public bool IsDefault { get; }

    public string Path { get; }

    public string File => $"{PcFormat.LevelsFolder}/{Path}.json";

    // The chunk's own values of what it shares with others, by the asset
    public Dictionary<LabURI, IReadOnlyDictionary<string, JToken>> Values { get; } = [];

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

    // The level whose values of the asset the level has, none when it has the asset as it is
    public string? VersionOf(LabURI uri) => _versions.GetValueOrDefault(uri);

    // The asset as the level has it, none when that's as it is
    public IAsset? ViewOf(IAsset asset) => Values.TryGetValue(asset.URI, out var values) ? AssetOverrides.CreateView(asset, values) : null;

    // What the default chunk has the game has loaded before any level and skips a level's copy of: the level has it as the default chunk does, whatever its
    // own values of it
    public void TakeFrom(LevelSource defaults)
    {
        foreach (var uri in Values.Keys.Concat(defaults.Values.Keys).Where(uri => defaults.Has(uri) || defaults.Materials.Contains(uri)).Distinct().ToList())
        {
            if (defaults.Values.TryGetValue(uri, out var values))
            {
                Values[uri] = values;
                _versions[uri] = defaults.Path;
            }
            else
            {
                Values.Remove(uri);
                _versions.Remove(uri);
            }
        }
    }
}
