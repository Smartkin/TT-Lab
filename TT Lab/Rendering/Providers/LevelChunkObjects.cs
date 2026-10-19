using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A chunk's scene: its sky's objects and its resources'
internal sealed class LevelChunkObjects : ViewportObjectProvider<LevelChunk>
{
    public override List<ViewportObject> GetViewportObjects(LevelChunk chunk, ViewportContext viewportContext, PropertyNode property)
    {
        var assetManager = AssetManager.Get();
        var result = new List<ViewportObject>();
        var total = chunk.ChunkResources.Count + (chunk.Skydome != LabURI.Empty ? 1 : 0);
        var done = 0;
        if (chunk.Skydome != LabURI.Empty)
        {
            viewportContext.Progress?.Invoke("Skydome", done++, total);
            var skydomeData = assetManager.GetAssetData(chunk.Skydome);
            var skydomeProp = property.Find(nameof(LevelChunk.Skydome))!;
            result.AddRange(ViewportObjectProviders.Of(skydomeData, viewportContext, skydomeProp));
        }

        var chunkResourceList = property.Find(nameof(LevelChunk.ChunkResources))!;
        // The game draws the chunk's scenery and the linked chunks' before the instances, the scene's draws go by the order their objects are
        // made in (SceneOrder): an Xbox chunk lists its instances first
        var resources = chunk.ChunkResources.Select((uri, index) => (Asset: assetManager.GetAsset(uri), Index: index))
            .OrderBy(resource => resource.Asset switch { Scenery => 0, ChunkLinks => 1, _ => 2 });
        foreach (var (asset, idx) in resources)
        {
            // Named like the Chunk Resources panel's folders
            viewportContext.Progress?.Invoke($"{ChunkResourcesTreeViewModel.KindName(asset.GetType())}: {asset.Alias}", done++, total);
            var data = assetManager.GetAssetData(asset.URI);
            var dataDoc = chunkResourceList.Find($"[{idx}]");
            if (dataDoc is not null)
            {
                result.AddRange(ViewportObjectProviders.Of(data, viewportContext, dataDoc));
            }
        }

        return result;
    }
}
