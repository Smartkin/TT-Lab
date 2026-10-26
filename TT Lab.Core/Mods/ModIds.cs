using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods;

/// <summary>
/// An asset of a layer: the game's, a mod's or the project's (its ID, none for the game's and the project's, and its name)
/// </summary>
public sealed record LayerAsset(string? Mod, string Layer, LabURI Asset, string Name);

/// <summary>
/// Assets of one kind and version of the game with one ID, of different layers: the game finds them by the ID alone, one takes the other's
/// place
/// </summary>
public sealed record IdCollision(string Kind, GamePlatform Version, UInt32 Id, IReadOnlyList<LayerAsset> Assets)
{
    public string Description => $"The {Kind} {Id:X} of {Version} is {string.Join(" and ", Assets.Select(asset => $"{asset.Layer}'s {asset.Name} ({asset.Asset})"))}";
}

/// <summary>
/// The IDs the game finds assets by that the mods give their new assets: each mod's project gave its objects, behaviours, command sequences,
/// models, sounds and collision surfaces the lowest IDs free there, so mods made apart can give two assets of a kind one ID. They're found
/// and refused for now; once commands refer to assets by reference (Q35) the build gives the later layers' new ones IDs of their own (M12)
/// </summary>
public static class ModIds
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

    /// <summary>
    /// Every ID of a kind and version the project's assets of different layers share where one of them is a mod's: what the project's own
    /// packages share with the game's is no mod's doing (TT Lab gives its new assets IDs nothing has), a project without mods has none
    /// </summary>
    public static IReadOnlyList<IdCollision> FindCollisions(TT_Lab.Project.Project project)
    {
        var collisions = new List<IdCollision>();
        if (project.LoadedMods.Count == 0)
        {
            return collisions;
        }

        var assets = project.AssetManager;
        foreach (var kind in Kinds.GroupBy(kind => kind.Kind))
        {
            var ofKind = kind.SelectMany(type => assets.GetAllAssetUrisOf(type.Type)).Select(assets.GetAsset).Where(asset => !asset.IsInternal);
            foreach (var group in ofKind.GroupBy(asset => (Version: project.VersionOf(asset), asset.ID)).OrderBy(group => group.Key.Version).ThenBy(group => group.Key.ID))
            {
                var holders = group.Select(asset => Of(project, asset)).ToList();
                if (holders.Any(holder => holder.Mod != null) && holders.Select(holder => holder.Layer).Distinct(StringComparer.Ordinal).Count() > 1)
                {
                    collisions.Add(new IdCollision(kind.Key, group.Key.Version, group.Key.ID, holders.OrderBy(holder => holder.Asset.ToString(), StringComparer.Ordinal).ToList()));
                }
            }
        }

        return collisions;
    }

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

    /// <summary>
    /// Refuses a build of the version while assets of different layers share an ID of a kind, naming both sides (<see cref="BuildException"/>)
    /// </summary>
    public static void CheckBuildable(TT_Lab.Project.Project project, GamePlatform version)
    {
        var collisions = FindCollisions(project).Where(collision => collision.Version == version).ToList();
        if (collisions.Count > 0)
        {
            throw new BuildException("The mods' IDs", new InvalidDataException($"assets of different mods have the same ID, which the game tells them apart by: " +
                                                                               string.Join("; ", collisions.Select(collision => collision.Description))));
        }
    }
}
