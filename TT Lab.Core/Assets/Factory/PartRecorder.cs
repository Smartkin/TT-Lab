using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// The disc's IDs of the parts kept in the model files creation writes (<see cref="IAsset.RetailPartIds"/>), recorded a version of the game at
/// a time while their owners are written: the parts are the disc's items then, reading the owner's file makes them again without their IDs
/// </summary>
/// <remarks>
/// Owners are written in parallel, and an internal asset two of them share (a rigid model of two OGIs) is kept in a file of its own between
/// their writes and read again for the second, which makes the parts under it anew without their IDs. Recording what the first write found
/// under it, the second records the same whichever write came first. A part without an ID even so takes every ID the version recorded of what
/// it's made of once every owner is written (<see cref="FinishVersion"/>), after the owner's own and in ascending order: it took the ones the
/// writes before it had recorded, which depended on the order they ran in
/// </remarks>
internal sealed class PartRecorder
{
    private readonly object _lock = new();
    // Every ID the version's parts had, by what they're made of
    private readonly Dictionary<string, SortedSet<UInt32>> _ids = new();
    // The owners with parts that had no ID, with every part of theirs
    private readonly List<(IAsset Owner, List<(string Key, UInt32 Id)> Parts)> _withoutIds = [];
    // What a part with an ID and the parts under it were made of the first time it was recorded, the asset is the same when its data is read again
    private readonly ConcurrentDictionary<IAsset, List<(string Key, UInt32 Id)>> _recorded = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Records the parts the owner's model file holds while creation writes it, the disc's items then
    /// </summary>
    public void Record(IAsset owner)
    {
        if (owner.IsInternal)
        {
            return;
        }

        try
        {
            IEnumerable<LabURI>? parts = owner.GetData<AbstractAssetData>() switch
            {
                OGIData ogi => ogi.RigidModelIds.Append(ogi.Skin).Append(ogi.BlendSkin),
                SceneryData scenery => scenery.Placements.Select(placement => placement.Model).Concat(DynamicSceneryMeshes(scenery)),
                SkydomeData sky => sky.Meshes,
                // Default.rm2's meshes, their models
                RigidModelData mesh => [mesh.Model],
                _ => null
            };
            if (parts == null)
            {
                return;
            }

            var recorded = new List<(string Key, UInt32 Id)>();
            var seen = new HashSet<LabURI>();
            foreach (var part in parts.Where(seen.Add))
            {
                recorded.AddRange(PartsOf(part));
            }

            Record(owner, recorded);
        }
        catch (Exception ex)
        {
            Log.WriteLine($"{owner.Name}'s parts get the IDs of their data, what they're made of wasn't worked out: {ex.Message}", Log.LogType.Debug);
            owner.RetailPartIds = null;
        }
    }

    /// <summary>
    /// Records the owner's parts, each by what it's made of with its ID in the order of the owner's parts, 0 for a part that has none: the
    /// owner gets the IDs its parts have, the ones without get theirs once the version is done
    /// </summary>
    internal void Record(IAsset owner, IReadOnlyList<(string Key, UInt32 Id)> parts)
    {
        owner.RetailPartIds = IdsOf(parts, null);
        lock (_lock)
        {
            foreach (var (key, id) in parts.Where(part => part.Id != 0))
            {
                if (!_ids.TryGetValue(key, out var ids))
                {
                    _ids[key] = ids = [];
                }

                ids.Add(id);
            }

            if (parts.Any(part => part.Id == 0))
            {
                _withoutIds.Add((owner, parts.ToList()));
            }
        }
    }

    /// <summary>
    /// Once every owner of the version is written: the parts that had no ID take every ID the version recorded of what they're made of, in the
    /// owner and in the owner's file. What the version recorded goes, the next version's parts are other items
    /// </summary>
    public void FinishVersion()
    {
        List<(IAsset Owner, List<(string Key, UInt32 Id)> Parts)> owners;
        lock (_lock)
        {
            owners = [.._withoutIds];
        }

        foreach (var (owner, parts) in owners)
        {
            owner.RetailPartIds = IdsOf(parts, _ids);
            if (owner is SerializableAsset asset)
            {
                RetailIds.WriteInto(asset, nameof(IAsset.RetailPartIds), owner.RetailPartIds);
            }
        }

        lock (_lock)
        {
            _ids.Clear();
            _withoutIds.Clear();
        }

        _recorded.Clear();
    }

    // The owner's own IDs of what each part is made of in the order of its parts (the build gives a part the first one nothing in the file
    // took, the order is the disc's), then for the parts that had none every ID the version recorded of what they're made of in ascending order
    private static Dictionary<String, List<UInt32>>? IdsOf(IReadOnlyList<(string Key, UInt32 Id)> parts, Dictionary<string, SortedSet<UInt32>>? recorded)
    {
        var ids = new Dictionary<String, List<UInt32>>();
        foreach (var (key, id) in parts.Where(part => part.Id != 0))
        {
            Add(key, id);
        }

        if (recorded != null)
        {
            foreach (var key in parts.Where(part => part.Id == 0).Select(part => part.Key).Distinct())
            {
                foreach (var id in recorded.GetValueOrDefault(key) ?? [])
                {
                    Add(key, id);
                }
            }
        }

        return ids.Count > 0 ? ids : null;

        void Add(string key, UInt32 id)
        {
            if (!ids.TryGetValue(key, out var list))
            {
                ids[key] = list = [];
            }

            if (!list.Contains(id))
            {
                list.Add(id);
            }
        }
    }

    private static IEnumerable<LabURI> DynamicSceneryMeshes(SceneryData scenery)
    {
        var assetManager = AssetManager.Get();
        return scenery.DynamicScenery != LabURI.Empty && assetManager.DoesAssetExist(scenery.DynamicScenery)
            ? assetManager.GetAssetData<DynamicSceneryData>(scenery.DynamicScenery).DynamicModels.Select(model => model.Mesh)
            : [];
    }

    // The part and the parts it's made of (a rigid model's model, a LOD's meshes), each by what it's made of with its ID
    private List<(string Key, UInt32 Id)> PartsOf(LabURI uri)
    {
        var assetManager = AssetManager.Get();
        if (uri == LabURI.Empty || !assetManager.DoesAssetExist(uri) || assetManager.GetAsset(uri) is not SerializableAsset part)
        {
            return [];
        }

        // Read again from the file creation kept it in, the parts under it are made anew without their IDs
        if (part.ID != 0 && _recorded.TryGetValue(part, out var known))
        {
            return known;
        }

        var parts = new List<(string Key, UInt32 Id)> { (RetailIds.PartKey(part, part.Fingerprint()), part.ID) };
        IEnumerable<LabURI> under = part.GetData() switch
        {
            RigidModelData rigid => [rigid.Model],
            LodModelData lod => lod.Meshes,
            _ => []
        };
        foreach (var child in under)
        {
            parts.AddRange(PartsOf(child));
        }

        if (part.ID != 0 && parts.All(entry => entry.Id != 0))
        {
            _recorded.TryAdd(part, parts);
        }

        return parts;
    }
}
