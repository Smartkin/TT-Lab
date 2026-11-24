using System;
using System.Diagnostics;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Mods;
using TT_Lab.Project.Build;

namespace TT_Lab.Project;

public partial class Project
{
    /// <summary>
    /// What a build of the chunk puts into its files, found by the build's own resolution with nothing built: models, sounds, pictures and
    /// sceneries are in the listing without their data being read and the project isn't written. Chunks list in parallel like they build, the
    /// factory sharing the scripts' compiles. A listing goes by the IDs the build on its flow gives the mods' assets, outside of one by the
    /// ones a build of the factory's version gives them (<see cref="ModIds.Remap"/>, once for all the chunks listed)
    /// </summary>
    /// <param name="chunk">The chunk</param>
    /// <param name="buildFactory">The factory a build of the chunks would have (<see cref="CreateFactory"/>)</param>
    /// <exception cref="BuildException">The chunk wouldn't build: what it has names an asset the project hasn't, or a graph of it doesn't compile</exception>
    internal ChunkListing ListChunk(LevelChunk chunk, ITwinItemFactory buildFactory)
    {
        try
        {
            Debug.Assert(buildFactory.Platform == VersionOf(chunk));
            using var givenIds = IdRemap.Current == null ? ModIds.Remap(this, buildFactory.Platform).Use() : null;
            var factory = FactoryForChunk(buildFactory, chunk, chunk.IsGlobalDefaultChunk);
            var lister = new ChunkLister();
            factory.Resolution.Lister = lister;
            using (new AssetDataScope { IsDryRead = true })
            {
                ResolveChunk(factory, chunk, _ => { });
            }

            return new ChunkListing(chunk, lister.Assets, lister.Starters);
        }
        catch (Exception ex) when (ex is not BuildException)
        {
            throw new BuildException(chunk.Alias, ex);
        }
    }
}
