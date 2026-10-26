using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Disposables;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Overrides;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// The game's IDs of the graphics items of the file being built. The tools made those IDs of what the files don't keep (their scenes),
/// so TT Lab makes them of the items' data, and builds an item with the disc's ID while it's made of what the disc's was: textures,
/// materials and skies by their own <see cref="IAsset.RetailFingerprints"/>, the parts in their owners' model files by their owners'
/// <see cref="IAsset.RetailPartIds"/>. The first item of an ID in a file takes it, and items made of the same share it: the game reuses
/// IDs for other pictures in other chunks, and a texture brought over from one of them would take the place of the chunk's own one. The
/// others get the ID of their data
/// </summary>
internal sealed class RetailIds
{
    private static readonly AsyncLocal<RetailIds?> CurrentIds = new();

    private readonly object _lock = new();
    // The fingerprint of the item that took the ID
    private readonly Dictionary<(Type Kind, UInt32 Id), UInt32> _taken = new();
    private readonly Dictionary<LabURI, UInt32?> _given = new();

    /// <summary>
    /// The IDs of the file being built on this flow
    /// </summary>
    public static RetailIds? Current => CurrentIds.Value;

    public IDisposable Use()
    {
        var previous = CurrentIds.Value;
        CurrentIds.Value = this;
        return Disposable.Create(() => CurrentIds.Value = previous);
    }

    /// <summary>
    /// The disc's ID the asset is built with, none when it's not made of what the disc's item was or another item took it
    /// </summary>
    internal static UInt32? IdOf(SerializableAsset asset)
    {
        var owner = asset.IsInternal ? OwnerOf(asset) : asset;
        if (owner == null || (asset.IsInternal ? owner.RetailPartIds == null : asset.RetailFingerprints == null))
        {
            return null;
        }

        var ids = Current;
        if (ids != null)
        {
            lock (ids._lock)
            {
                if (ids._given.TryGetValue(asset.URI, out var known))
                {
                    return known;
                }
            }
        }

        // Worked out without the lock, it loads the asset's data
        var fingerprint = asset.Fingerprint();
        List<UInt32> candidates = asset.IsInternal
            ? owner.RetailPartIds!.GetValueOrDefault(PartKey(asset, fingerprint), [])
            : asset.RetailFingerprints!.Contains(fingerprint) ? [asset.ID] : [];
        if (ids == null)
        {
            return candidates.Count > 0 ? candidates[0] : null;
        }

        lock (ids._lock)
        {
            if (ids._given.TryGetValue(asset.URI, out var known))
            {
                return known;
            }

            // The disc has items made of the same under IDs of their own (a scenery's models): one nothing took yet, else one an item made of
            // the same took
            var kind = asset.GetType();
            UInt32? given = candidates.Where(candidate => !ids._taken.ContainsKey((kind, candidate))).Select(candidate => (UInt32?)candidate).FirstOrDefault()
                            ?? candidates.Where(candidate => ids._taken[(kind, candidate)] == fingerprint).Select(candidate => (UInt32?)candidate).FirstOrDefault();
            if (given != null)
            {
                ids._taken[(kind, given.Value)] = fingerprint;
            }

            ids._given[asset.URI] = given;
            return given;
        }
    }

    private static IAsset? OwnerOf(IAsset part)
    {
        var owner = part.InternalOwner;
        while (owner is { IsInternal: true })
        {
            owner = owner.InternalOwner;
        }

        return owner;
    }

    internal static string PartKey(IAsset part, UInt32 fingerprint) => $"{part.GetType().Name}:{fingerprint:X8}";

    /// <summary>
    /// What the disc's textures, materials and skies are made of, and every chunk's own version of one (its overrides), recorded once
    /// their assets are written. The ones written already get it added to their file
    /// </summary>
    public static void Record(IEnumerable<IAsset> assets, IEnumerable<LevelChunk> chunks)
    {
        var overrides = chunks.SelectMany(chunk => chunk.Overrides).GroupBy(@override => @override.Asset)
            .ToDictionary(group => group.Key, group => group.Select(@override => @override.Values).ToList());
        var recorded = assets.OfType<SerializableAsset>().Where(asset => asset.RecordsRetailId).ToList();
        Parallel.ForEach(recorded, asset =>
        {
            using (var scope = new AssetDataScope())
            {
                // What a build reads, the file, whatever creation still has of the data
                if (File.Exists(asset.FullDataPath))
                {
                    scope.ReadAgain(asset);
                }

                var fingerprints = new List<UInt32> { asset.Fingerprint() };
                foreach (var values in overrides.GetValueOrDefault(asset.URI, []))
                {
                    var fingerprint = AssetOverrides.CreateView(asset, values).Fingerprint();
                    if (!fingerprints.Contains(fingerprint))
                    {
                        fingerprints.Add(fingerprint);
                    }
                }

                asset.RetailFingerprints = fingerprints;
            }

            WriteInto(asset, nameof(IAsset.RetailFingerprints), asset.RetailFingerprints);
        });
    }

    // Only the key is written into the file: the variants' merge rewrote what links to the merged ones in the files, not in the assets
    internal static void WriteInto(SerializableAsset asset, string property, object? value)
    {
        var path = Path.Combine(asset.FullPath, $"{asset.Name}.json");
        if (!File.Exists(path))
        {
            return;
        }

        // Text that looks like a date stays the text it is
        using var reader = new JsonTextReader(new StringReader(File.ReadAllText(path))) { DateParseHandling = DateParseHandling.None };
        var metadata = JObject.Load(reader);
        if (value == null)
        {
            metadata.Remove(property);
        }
        else
        {
            metadata[property] = JToken.FromObject(value);
        }

        using (WriteGuard.Check(path))
        {
            File.WriteAllText(path, metadata.ToString(Formatting.Indented));
        }
    }
}
