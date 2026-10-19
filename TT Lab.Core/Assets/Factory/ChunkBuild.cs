using System.Collections.Generic;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets.Factory;

// A chunk being built (ITwinItemFactory.Chunk): the chunk, its files' sections (the resources' RM and, but for the default chunk, the
// scenery's SM) and the factory building it. What's put into the sections besides TT Lab's own items goes through ChunkSlots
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

    public LevelChunk Chunk { get; }

    public bool IsDefault { get; }

    public GamePlatform Platform { get; }

    public ITwinSection Resources { get; }

    public ITwinSection? Scenery { get; }

    public ITwinItemFactory Factory { get; }

    // Who put what where, a slot has one writer
    internal Dictionary<ChunkSlot, IAsset> Writers { get; } = new();

    // What's put while the chunk's resources resolve goes in once they all have (ChunkSlots.Apply): TT Lab's own items of a slot come in
    // whatever the resources' order, and its resolution doesn't add an item of an ID the section has
    internal bool Resolving { get; set; } = true;

    internal List<(ChunkSlot Slot, IAsset Owner, ITwinItem Item)> Pending { get; } = new();
}
