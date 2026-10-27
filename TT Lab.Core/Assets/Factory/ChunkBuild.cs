using System.Collections.Generic;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// A chunk being built (<see cref="ITwinItemFactory.Chunk"/>): the chunk, its files' root sections (the resources' RM and, but for a default
/// chunk, the scenery's SM) and the factory building it. What's put into the sections besides TT Lab's own items goes through
/// <see cref="ChunkSlots"/>
/// </summary>
/// <remarks>
/// Chunks build in parallel, each on a worker of its own: a chunk's build is the only thing touching its sections. Read them, and put items
/// in only through <see cref="ChunkSlots.Put"/>.
/// </remarks>
public sealed class ChunkBuild
{
    internal ChunkBuild(LevelChunk chunk, bool isDefault, GamePlatform platform, ITwinSection resources, ITwinSection? scenery, ITwinItemFactory factory)
    {
        Chunk = chunk;
        IsDefault = isDefault;
        Platform = platform;
        Resources = resources;
        Scenery = scenery;
        Factory = factory;
    }

    /// <summary>
    /// The chunk being built
    /// </summary>
    public LevelChunk Chunk { get; }

    /// <summary>
    /// Whether it's the version's default chunk (<see cref="LevelChunk.IsGlobalDefaultChunk"/>), which has no scenery file
    /// </summary>
    public bool IsDefault { get; }

    /// <summary>
    /// The version of the game the chunk is built for
    /// </summary>
    public GamePlatform Platform { get; }

    /// <summary>
    /// The root section of the chunk's resource file (the RM2 or RMX)
    /// </summary>
    public ITwinSection Resources { get; }

    /// <summary>
    /// The root section of the chunk's scenery file (the SM2 or SMX), null for a default chunk
    /// </summary>
    public ITwinSection? Scenery { get; }

    /// <summary>
    /// The chunk's factory, the one its resources are resolved with
    /// </summary>
    public ITwinItemFactory Factory { get; }

    // Who put what where, a slot has one writer
    internal Dictionary<ChunkSlot, IAsset> Writers { get; } = new();

    // What's put while the chunk's resources resolve goes in once they all have (ChunkSlots.Apply): TT Lab's own items of a slot come in
    // whatever the resources' order, and its resolution doesn't add an item of an ID the section has
    internal bool Resolving { get; set; } = true;

    internal List<(ChunkSlot Slot, IAsset Owner, ITwinItem Item)> Pending { get; } = new();
}
