using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Plugins;
using Path = TT_Lab.Assets.Instance.Path;

namespace TT_Lab.ViewModels.ResourceTree;

/// <summary>
/// The project tree's row of each asset (Chunk Resources' rows too): the kind its type's nearest registered type has (an asset's base types
/// count), the plain row for the rest
/// </summary>
public static class ResourceTreeRows
{
    private static readonly ConcurrentDictionary<Type, Func<IAsset, ResourceTreeElementViewModel?, ResourceTreeElementViewModel>> Makers = new();
    // An asset's row lives as long as the asset, like the field assets kept it in
    private static readonly ConditionalWeakTable<IAsset, ResourceTreeElementViewModel> Made = new();

    static ResourceTreeRows()
    {
        ExtensionLedger.AddRegistry(nameof(ResourceTreeRows), key => Makers.TryRemove((Type)key, out _));
        using var ttLab = ExtensionLedger.AsTtLab();
        Register<Folder>((folder, parent) => new FolderElementViewModel(folder.URI, parent));
        Register<DiscFile>((file, parent) => new DiscFileElementViewModel(file.URI, parent));
        Register<Package>((package, parent) => new PackageElementViewModel(package.URI, parent));
        Register<LevelChunk>((chunk, parent) => new ChunkElementViewModel(chunk.URI, parent));
        Register<ChunkLinks>((links, parent) => new ChunkLinksElementViewModel(links.URI, parent));
        Register<Collision>((collision, parent) => new CollisionElementViewModel(collision.URI, parent));
        Register<DynamicScenery>((scenery, parent) => new DynamicSceneryElementViewModel(scenery.URI, parent));
        Register<Particles>((particles, parent) => new ParticlesElementViewModel(particles.URI, parent));
        Register<Scenery>((scenery, parent) => new SceneryElementViewModel(scenery.URI, parent));
        RegisterInstance<AiPath>();
        RegisterInstance<AiPosition>();
        RegisterInstance<Camera>();
        RegisterInstance<CollisionSurface>();
        RegisterInstance<InstanceTemplate>();
        RegisterInstance<ObjectInstance>();
        RegisterInstance<Path>();
        RegisterInstance<Position>();
        RegisterInstance<Trigger>();
    }

    /// <summary>
    /// The row assets of the class and of the classes derived from it get, unless one of those has its own; the rows made already stay. A
    /// plugin's row (its type's or its function's) is its own, it can't take the place of one TT Lab or another plugin has. One that throws
    /// is logged once, its assets get the plain row. Call it from the editor part's entry point, on the UI thread
    /// </summary>
    /// <example>
    /// <code>
    /// ResourceTreeRows.Register&lt;Note&gt;((note, parent) => new ResourceTreeElementViewModel(note.URI, parent));
    /// </code>
    /// </example>
    /// <param name="make">Makes the row of an asset under its parent row (none at the top), on the UI thread as the tree shows it</param>
    /// <exception cref="ArgumentException">The type is an interface: rows go by an asset's class and its base classes</exception>
    public static void Register<TAsset>(Func<TAsset, ResourceTreeElementViewModel?, ResourceTreeElementViewModel> make) where TAsset : IAsset
    {
        if (typeof(TAsset).IsInterface)
        {
            throw new ArgumentException($"{typeof(TAsset).Name} is an interface: an asset's row goes by its class and its base classes, register a class");
        }

        // A plugin's row (its type's or its function's) is its own, it can't take the place of one TT Lab or another plugin has. One that
        // throws is logged once, its assets get the plain row
        var owner = ExtensionLedger.OwnerOf(typeof(TAsset), make);
        Debug.Assert(owner != null || !Makers.ContainsKey(typeof(TAsset)), $"{typeof(TAsset).Name}'s row is registered twice, the last one is made");
        if (ExtensionLedger.Claim(nameof(ResourceTreeRows), typeof(TAsset), owner, typeof(TAsset).Name))
        {
            Makers[typeof(TAsset)] = (asset, parent) => PluginCallbacks.Call(owner, $"the tree row of {typeof(TAsset).Name}", () => make((TAsset)asset, parent),
                () => new ResourceTreeElementViewModel(asset.URI, parent));
        }
    }

    private static void RegisterInstance<TInstance>() where TInstance : SerializableInstance, new()
    {
        Register<TInstance>((instance, parent) => new InstanceElementGenericViewModel<TInstance>(instance.URI, parent));
    }

    // The asset's row, made under the parent it's first asked for
    internal static ResourceTreeElementViewModel GetResourceTreeElement(this IAsset asset, ResourceTreeElementViewModel? parent = null)
    {
        if (Made.TryGetValue(asset, out var row))
        {
            return row;
        }

        row = Make(asset, parent);
        // Kept before Init, which makes the rows of what a folder holds: a folder listed under itself gets this row back
        Made.AddOrUpdate(asset, row);
        row.Init();
        return row;
    }

    // The asset's row when one was made, none gets made for it
    internal static ResourceTreeElementViewModel? Existing(IAsset asset) => Made.TryGetValue(asset, out var row) ? row : null;

    // Only the row the tree has, none gets made for it
    internal static void RemoveFromTree(IAsset asset)
    {
        if (!Made.TryGetValue(asset, out var row) || row.Parent is not { } parent)
        {
            return;
        }

        parent.RemoveChild(row);
        parent.ClearChildren();
        parent.LoadChildrenBack();
        parent.NotifyOfPropertyChange(nameof(parent.Children));
    }

    private static ResourceTreeElementViewModel Make(IAsset asset, ResourceTreeElementViewModel? parent)
    {
        for (var type = asset.GetType(); type != null; type = type.BaseType)
        {
            if (Makers.TryGetValue(type, out var make))
            {
                return make(asset, parent);
            }
        }

        return new ResourceTreeElementViewModel(asset.URI, parent);
    }
}
