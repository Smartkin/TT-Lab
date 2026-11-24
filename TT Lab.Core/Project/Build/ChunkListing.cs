using System;
using System.Collections.Generic;
using TT_Lab.Assets;

namespace TT_Lab.Project.Build;

/// <summary>
/// What a build of a chunk puts into its files, found without building it (<see cref="Project.ListChunk"/>)
/// </summary>
internal sealed class ChunkListing
{
    public ChunkListing(LevelChunk chunk, IReadOnlyList<IAsset> assets, IReadOnlyList<(UInt32 Id, LabURI Graph)> starters)
    {
        Chunk = chunk;
        Assets = assets;
        Starters = starters;
    }

    public LevelChunk Chunk { get; }

    /// <summary>
    /// The chunk's assets, each once in the order the build puts them in: its view of one it has values of its own of
    /// (<see cref="SerializableAsset.OverriddenAsset"/>), its own version of an item that differs between chunks, its scenery and its sky, raw
    /// items written back, a plugin's kinds, no internal assets (what a model's or a scenery's file is read into). Of assets of one ID in a
    /// section it's the first alone like in the build; pictures, materials, meshes and skies, whose IDs are made of their data, are all in it
    /// </summary>
    public IReadOnlyList<IAsset> Assets { get; }

    /// <summary>
    /// The starters in the chunk's behaviours section by their IDs, each with the graph whose script has it
    /// </summary>
    public IReadOnlyList<(UInt32 Id, LabURI Graph)> Starters { get; }
}
