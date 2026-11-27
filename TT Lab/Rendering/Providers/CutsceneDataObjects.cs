using System.Collections.Generic;
using System.Linq;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

/// <summary>
/// What a cutscene's viewport shows of its preview chunk: the chunk's own objects of a graph of their own, shown and never picked (nothing of
/// the chunk is edited here), and the stage the cutscene's editor plays the cutscene on. The actors and the camera are the editor's, which
/// keeps them up to date itself
/// </summary>
internal sealed class CutsceneStage
{
    public CutsceneStage(LevelChunk? chunk, PropertyGraph? graph, IReadOnlyList<ViewportObject> chunkObjects)
    {
        Chunk = chunk;
        Graph = graph;
        ChunkObjects = chunkObjects;
        Instances = chunkObjects.Where(viewportObject => viewportObject.Property.Find("[data]")?.GetValue() is Assets.Instance.ObjectInstance)
            .GroupBy(viewportObject => ((IAsset)viewportObject.Property.Find("[data]")!.GetValue()!).URI)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<ViewportObject>)group.ToList());
    }

    public LevelChunk? Chunk { get; }

    /// <summary>
    /// The chunk's own graph the chunk's objects are of, the assets it reads the tab references
    /// </summary>
    public PropertyGraph? Graph { get; }

    public IReadOnlyList<ViewportObject> ChunkObjects { get; }

    /// <summary>
    /// The chunk's object instances' objects, by their instances
    /// </summary>
    public IReadOnlyDictionary<LabURI, IReadOnlyList<ViewportObject>> Instances { get; }
}

internal sealed class CutsceneDataObjects : ViewportObjectProvider<CutsceneData>
{
    public override List<ViewportObject> GetViewportObjects(CutsceneData data, ViewportContext viewportContext, PropertyNode property)
    {
        var result = new List<ViewportObject>();
        var assets = AssetManager.Get();
        LevelChunk? chunk = null;
        PropertyGraph? graph = null;
        var chunkObjects = new List<ViewportObject>();
        if (data.PreviewChunk != LabURI.Empty && assets.DoesAssetExist(data.PreviewChunk) && assets.GetAsset(data.PreviewChunk) is LevelChunk previewChunk)
        {
            chunk = previewChunk;
            ((IAsset)chunk).GetData<AssetData.AbstractAssetData>();
            graph = PropertyGraphBuilder.Build(chunk);
            chunkObjects = ViewportObjectProviders.Of(chunk, viewportContext, graph.Root);
            result.AddRange(chunkObjects);
        }

        var stage = new CutsceneStage(chunk, graph, chunkObjects);
        var marker = new EditableObject(viewportContext.RenderContext, null, "CUTSCENE_STAGE") { IsSelectable = false };
        result.Add(new ViewportObject(marker, "CUTSCENE_STAGE", property, stage) { IsKeptByItsEditor = true });
        return result;
    }
}
