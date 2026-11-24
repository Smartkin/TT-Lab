using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Threading;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods;

/// <summary>
/// An asset of a layer: the game's, a mod's or the project's (its ID, none for the game's and the project's, and its name)
/// </summary>
internal sealed record LayerAsset(string? Mod, string Layer, LabURI Asset, string Name);

/// <summary>
/// Assets of one kind and version of the game with one ID, of different layers: the game finds them by the ID alone, so a build gives the
/// later layers' other IDs (<see cref="GivenId"/>)
/// </summary>
internal sealed record IdCollision(string Kind, GamePlatform Version, UInt32 Id, IReadOnlyList<LayerAsset> Assets)
{
    public string Description => $"The {Kind} {Id:X} of {Version} is {string.Join(" and ", Assets.Select(asset => $"{asset.Layer}'s {asset.Name} ({asset.Asset})"))}";
}

/// <summary>
/// An asset of a later layer a build gives another ID than its own (M12): its kind, version and ID, the ID it's built with and the earlier
/// layer's asset keeping the ID. In memory alone: the asset keeps its own, what refers to it follows (<see cref="IAsset.ExportTwinID"/>)
/// </summary>
internal sealed record GivenId(string Kind, GamePlatform Version, UInt32 Id, UInt32 NewId, LayerAsset Asset, LayerAsset Keeper)
{
    public string Description => $"{Asset.Layer}'s {Kind} {Asset.Name} is built with the ID {NewId:X}: {Keeper.Layer}'s {Keeper.Name} has its ID {Id:X}";
}

/// <summary>
/// The IDs a build of a version gives the later layers' assets that have an ID of an earlier layer's (<see cref="ModIds.Remap"/>): what a
/// build on the flow it's used in writes them with
/// </summary>
internal sealed class IdRemap
{
    private static readonly AsyncLocal<IdRemap?> CurrentRemap = new();

    private readonly Dictionary<LabURI, UInt32> _ids;

    internal IdRemap(IReadOnlyList<GivenId> given)
    {
        Given = given;
        _ids = given.ToDictionary(id => id.Asset.Asset, id => id.NewId);
    }

    public static IdRemap None { get; } = new([]);

    /// <summary>
    /// The IDs of the build on this flow
    /// </summary>
    public static IdRemap? Current => CurrentRemap.Value;

    public IReadOnlyList<GivenId> Given { get; }

    /// <summary>
    /// The ID the build gives the asset in place of its own, none when it keeps its own: a chunk's view of it has its URI, and so its ID
    /// </summary>
    public UInt32? IdOf(IAsset asset) => _ids.Count > 0 && asset.URI is { } uri && _ids.TryGetValue(uri, out var id) ? id : null;

    /// <summary>
    /// The ID the build on this flow writes the asset with, its own outside of one
    /// </summary>
    public static UInt32 BuildIdOf(IAsset asset) => Current?.IdOf(asset) ?? asset.ID;

    /// <summary>
    /// What a chunk's item is found by in the build on this flow: two mods' assets of one ID are items of their own
    /// </summary>
    public static (Type Type, UInt32 Id) ItemOf(IAsset asset) => (asset.GetType(), BuildIdOf(asset));

    public IDisposable Use()
    {
        var previous = CurrentRemap.Value;
        CurrentRemap.Value = this;
        return Disposable.Create(() => CurrentRemap.Value = previous);
    }
}

/// <summary>
/// The IDs the game finds assets by that the mods give their new assets: each mod's project gave its objects, behaviours, command sequences,
/// models, sounds and collision surfaces the lowest IDs free there, so mods made apart can give two assets of a kind one ID. A build gives
/// the later layers' assets of such an ID other IDs (<see cref="Remap"/>, M12): the game's keep theirs, the mods' in their load order, the
/// project's last, and what refers to them follows, names and URIs of scripts too (numbers written in scripts don't)
/// </summary>
internal static class ModIds
{
    // The kinds the game finds by ID, named the way the messages say them; a language's sounds are its sounds
    private static readonly IReadOnlyList<(Type Type, string Kind)> Kinds =
    [
        (typeof(GameObject), "object"),
        (typeof(BehaviourGraph), "behaviour"),
        (typeof(BehaviourCommandsSequence), "command sequence"),
        (typeof(OGI), "model"),
        (typeof(SoundEffect), "sound"),
        (typeof(SoundEffectEN), "sound"),
        (typeof(SoundEffectFR), "sound"),
        (typeof(SoundEffectGR), "sound"),
        (typeof(SoundEffectIT), "sound"),
        (typeof(SoundEffectSP), "sound"),
        (typeof(SoundEffectJP), "sound"),
        (typeof(CollisionSurface), "collision surface")
    ];

    private const string BehaviourKind = "behaviour";
    private const string SurfaceKind = "collision surface";

    /// <summary>
    /// Every ID of a kind and version the project's assets of different layers share where one of them is a mod's: what the project's own
    /// packages share with the game's is no mod's doing (TT Lab gives its new assets IDs nothing has), a project without mods has none. In
    /// the order of the kinds, then by version and ID, each one's assets by their URIs
    /// </summary>
    public static IReadOnlyList<IdCollision> FindCollisions(TT_Lab.Project.Project project)
    {
        var collisions = new List<IdCollision>();
        if (project.LoadedMods.Count == 0)
        {
            return collisions;
        }

        foreach (var kind in Kinds.GroupBy(kind => kind.Kind))
        {
            foreach (var group in AssetsOf(project, kind.Key).GroupBy(asset => (Version: project.VersionOf(asset), asset.ID)).OrderBy(group => group.Key.Version).ThenBy(group => group.Key.ID))
            {
                var holders = group.Select(asset => Of(project, asset)).ToList();
                if (holders.Any(holder => holder.Mod != null) && holders.Select(LayerOf).Distinct().Count() > 1)
                {
                    collisions.Add(new IdCollision(kind.Key, group.Key.Version, group.Key.ID, holders.OrderBy(holder => holder.Asset.ToString(), StringComparer.Ordinal).ToList()));
                }
            }
        }

        return collisions;
    }

    /// <summary>
    /// The IDs a build of the version gives the later layers' assets of an ID an earlier layer's asset of the kind has, to be used through the
    /// build (<see cref="IdRemap.Use"/>)
    /// </summary>
    public static IdRemap Remap(TT_Lab.Project.Project project, GamePlatform version)
    {
        var given = NewIds(project).Where(id => id.Version == version).ToList();
        return given.Count == 0 ? IdRemap.None : new IdRemap(given);
    }

    /// <summary>
    /// What builds give the later layers' assets of every version, the same for the same project every time: the collisions in their order
    /// (<see cref="FindCollisions"/>), each one's layers in load order (the game's, the mods' as their layers apply, the project's), the
    /// first keeping the ID and every later one's assets of it one new ID each, the lowest free of the kind and version (a collision
    /// surface's from 0, its place among the default chunk's; a behaviour's odd with its starter's, the ID before it, free too and neither of
    /// them a command sequence's pack)
    /// </summary>
    public static IReadOnlyList<GivenId> NewIds(TT_Lab.Project.Project project) => NewIds(project, FindCollisions(project));

    // What builds give the assets of the collisions found
    internal static IReadOnlyList<GivenId> NewIds(TT_Lab.Project.Project project, IReadOnlyList<IdCollision> collisions)
    {
        if (collisions.Count == 0)
        {
            return [];
        }

        var loadOrder = project.LoadedMods.Select((mod, index) => (mod.Id, Index: index)).ToDictionary(mod => mod.Id, mod => mod.Index, StringComparer.Ordinal);
        int RankOf(LayerAsset asset) => asset.Mod != null ? 1 + loadOrder.GetValueOrDefault(asset.Mod) : RetailPackages.IsRetail(asset.Asset) ? 0 : int.MaxValue;

        var taken = new Dictionary<(string Kind, GamePlatform Version), HashSet<UInt32>>();
        var given = new List<GivenId>();
        foreach (var collision in collisions)
        {
            if (!taken.TryGetValue((collision.Kind, collision.Version), out var free))
            {
                free = TakenIds(project, collision.Kind, collision.Version);
                taken[(collision.Kind, collision.Version)] = free;
            }

            var layers = collision.Assets.GroupBy(RankOf).OrderBy(layer => layer.Key).ToList();
            var keeper = layers[0].First();
            foreach (var layer in layers.Skip(1))
            {
                var id = Take(free, collision.Kind);
                given.AddRange(layer.Select(asset => new GivenId(collision.Kind, collision.Version, collision.Id, id, asset, keeper)));
            }
        }

        return given;
    }

    private static IEnumerable<IAsset> AssetsOf(TT_Lab.Project.Project project, string kind)
    {
        var assets = project.AssetManager;
        // A command sequence is kept under its packs' aliases too
        return Kinds.Where(type => type.Kind == kind).SelectMany(type => assets.GetAllAssetUrisOf(type.Type)).Select(assets.GetAsset).Where(asset => !asset.IsInternal)
            .DistinctBy(asset => asset.URI);
    }

    // The IDs of the kind's assets of the version, a behaviour's starter's (the ID before it) and the command sequences' packs, which share
    // the behaviours' IDs, too
    private static HashSet<UInt32> TakenIds(TT_Lab.Project.Project project, string kind, GamePlatform version)
    {
        var ids = AssetsOf(project, kind).Where(asset => project.VersionOf(asset) == version).Select(asset => asset.ID).ToHashSet();
        if (kind != BehaviourKind)
        {
            return ids;
        }

        ids.UnionWith(ids.Where(id => id > 0).Select(id => id - 1).ToList());
        ids.UnionWith(project.AssetManager.GetAllAssetsOf<BehaviourCommandsSequence>().Where(sequence => !sequence.IsInternal && project.VersionOf(sequence) == version)
            .SelectMany(sequence => sequence.BehaviourGraphLinks.Keys));
        return ids;
    }

    // The lowest ID of the kind none of the taken ones is, taken from then on
    private static UInt32 Take(HashSet<UInt32> taken, string kind)
    {
        if (kind == BehaviourKind)
        {
            var graph = 1U;
            while (taken.Contains(graph) || taken.Contains(graph - 1))
            {
                graph += 2;
            }

            taken.Add(graph);
            taken.Add(graph - 1);
            return graph;
        }

        var id = kind == SurfaceKind ? 0U : 1U;
        while (taken.Contains(id))
        {
            id++;
        }

        taken.Add(id);
        return id;
    }

    // Which layer the asset is of, the way builds rank them (NewIds): a mod by its ID (two mods can have one name), the game's, the project's
    private static (string? Mod, bool IsGame) LayerOf(LayerAsset asset) => (asset.Mod, asset.Mod == null && RetailPackages.IsRetail(asset.Asset));

    /// <summary>
    /// The layer the asset is of: a mod's packages are its own, the game's packages the game's, the rest the project's
    /// </summary>
    public static LayerAsset Of(IProject project, IAsset asset)
    {
        if (project.ModOf(asset.Package) is { } mod)
        {
            return new LayerAsset(mod.Id, mod.Manifest.Name, asset.URI, asset.Alias);
        }

        return RetailPackages.IsRetail(asset.Package) ? new LayerAsset(null, "the game", asset.URI, asset.Alias) : new LayerAsset(null, project.Name, asset.URI, asset.Alias);
    }
}
