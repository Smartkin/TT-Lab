using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Instance;
using Twinsanity.TwinsanityInterchange.Common;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// A game's chunk's document saved while the game's packages are read-only: the chunk leaves its resources to the document, which saves
// the ones it changed into the project's overrides of them, and the game's files stay as they were. So do the other chunks' particles a
// renamed default system's emitters get renamed in
[Collection(ProjectCollection.Name)]
public sealed class ReadOnlyChunkSavingTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    private Position AddPosition(string name, UInt32 id, Vector3 coords)
    {
        var position = _project.Add(new Position { Chunk = Beach, LayoutID = 0 }, name, id, _project.Project.Ps2Package);
        position.SetData(new PositionData(position) { Coords = coords });
        return position;
    }

    private Dictionary<string, string> RetailFiles()
    {
        return RetailPackages.Names.Select(name => Path.Combine(_project.AssetsPath, name)).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            .ToDictionary(Path.GetFullPath, FileListing.Sha256OfFile);
    }

    [AvaloniaFact]
    public void TheDocumentSavesTheResourcesItChangedIntoOverrides()
    {
        var moved = AddPosition("Position 0", 0, new Vector3(1, 2, 3));
        var kept = AddPosition("Position 1", 1, new Vector3(4, 5, 6));
        var chunk = new LevelChunk(_project.Project.Ps2Package.URI, "beach") { AdditionalPath = Beach, ChunkResources = [moved.URI, kept.URI] };
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        _project.WriteRetail();
        _project.BuildProjectTree();
        var retail = RetailFiles();
        var document = new DocumentViewModel(chunk);
        document.Initialize();

        document.PropertyGraph.Find("Root.ChunkResources[0][data].AssetData.Coords")!.SetValue(new Vector3(7, 8, 9));
        document.Save();

        Assert.Equal(retail, RetailFiles());
        var layer = _project.Project.Overrides.Layers.Single(each => each.IsWritable);
        // One file of the chunk with an entry of what changed, the chunk itself changing nothing
        var written = OverrideFile.Read(OverrideStore.PathOf(layer, chunk.URI));
        Assert.True(written.Delta.IsEmpty);
        Assert.Equal([moved.URI.ToString()], written.Resources.Keys);
        Assert.Equal(["AssetData.Coords.X", "AssetData.Coords.Y", "AssetData.Coords.Z"], written.Resources[moved.URI.ToString()].Delta.Set.Keys);
        Assert.False(document.IsDirty);
    }

    // Renaming a system of the default chunk renames the emitters of the other chunks playing it, a game's chunk's in the project's override
    // of its particles
    [AvaloniaFact]
    public async Task TheGamesChunksRenamedEmittersGoIntoTheirOverrides()
    {
        var defaults = _project.Add(new DefaultParticles { Chunk = "startup/default" }, "Global Particles", package: _project.Project.GlobalPackagePS2);
        var defaultsData = new DefaultParticleData(defaults);
        defaultsData.ParticleSystems.Add(new ParticleSystem { Name = "FIRE" });
        defaults.SetData(defaultsData);
        var cave = _project.Add(new Particles { Chunk = "levels/cave" }, "Cave Particles", package: _project.Project.Ps2Package);
        var caveData = new ParticleData(cave);
        caveData.ParticleInstances.Add(new ParticleSystemInstance { Name = "FIRE" });
        cave.SetData(caveData);
        _project.Add(new LevelChunk { AdditionalPath = "levels/cave", ChunkResources = [cave.URI] }, "cave", package: _project.Project.Ps2Package);
        _project.WriteRetail();
        var retail = RetailFiles();
        Assert.False(cave.IsLoaded);

        Assert.Equal(1, await ParticleSystemLinks.RenameInOtherChunksAsync(defaults, new Dictionary<string, string> { ["FIRE"] = "BLAZE" }));

        Assert.Equal(retail, RetailFiles());
        var layer = _project.Project.Overrides.Layers.Single(each => each.IsWritable);
        var written = OverrideFile.Read(OverrideStore.PathOf(layer, (IAsset)cave)).Resources[cave.URI.ToString()];
        Assert.Equal("BLAZE", (string)written.Delta.Set["AssetData.ParticleInstances[0].Name"]!);
        Assert.Equal(["BLAZE"], ((IAsset)cave).GetData<ParticleData>().ParticleInstances.Select(emitter => emitter.Name));
    }
}
