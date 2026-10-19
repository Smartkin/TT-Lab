using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors;
using Twinsanity.TwinsanityInterchange.Common;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// A game's chunk's document saved while the game's packages are read-only: the chunk leaves its resources to the document, which saves
// the ones it changed into the project's overrides of them, and the game's files stay as they were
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
        Assert.True(File.Exists(OverrideStore.PathOf(layer, moved.URI)));
        Assert.False(File.Exists(OverrideStore.PathOf(layer, kept.URI)));
        Assert.False(File.Exists(OverrideStore.PathOf(layer, chunk.URI)));
        Assert.Equal(["AssetData.Coords.X", "AssetData.Coords.Y", "AssetData.Coords.Z"], OverrideFile.Read(OverrideStore.PathOf(layer, moved.URI)).Delta.Set.Keys);
        Assert.False(document.IsDirty);
    }
}
