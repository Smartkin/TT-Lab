using System;
using System.Collections.Generic;
using System.Linq;
using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using ChunkLink = TT_Lab.AssetData.Instance.ChunkLink;

namespace TT_Lab.Rendering.Providers;

// Every link's linked chunk's scenery, its load wall and its loading hulls
internal sealed class ChunkLinksDataObjects : ViewportObjectProvider<ChunkLinksData>
{
    public override List<ViewportObject> GetViewportObjects(ChunkLinksData data, ViewportContext viewportContext, PropertyNode property)
    {
        var viewportObjects = new List<ViewportObject>();
        var linksProperty = property.Find($"[data].AssetData.{nameof(ChunkLinksData.Links)}");
        if (linksProperty == null)
        {
            return viewportObjects;
        }

        for (var linkIdx = 0; linkIdx < data.Links.Count; linkIdx++)
        {
            var linkProperty = property.Find($"[data].AssetData.{nameof(ChunkLinksData.Links)}[{linkIdx}]")!;
            var linkedScenery = CreateLinkedScenery(data, viewportContext, property, linksProperty, linkProperty, linkIdx);
            if (linkedScenery != null)
            {
                viewportObjects.Add(linkedScenery);
            }

            var loadWall = CreateLoadWall(data, viewportContext, property, linksProperty, linkProperty, linkIdx);
            if (loadWall != null)
            {
                viewportObjects.Add(loadWall);
            }

            for (var hullIdx = 0; hullIdx < data.Links[linkIdx].Hulls.Count; hullIdx++)
            {
                viewportObjects.Add(CreateHull(data, viewportContext, property, linksProperty, linkProperty, linkIdx, hullIdx));
            }
        }

        return viewportObjects;
    }

    // A hull is placed by its placement, the corners around it are what it draws
    private static ViewportObject CreateHull(ChunkLinksData data, ViewportContext viewportContext, PropertyNode property, PropertyNode linksProperty, PropertyNode linkProperty, int linkIdx, int hullIdx)
    {
        var link = data.Links[linkIdx];
        var hull = link.Hulls[hullIdx];
        var (offset, size) = GetBounds(hull);
        var editableObject = new EditableObject(viewportContext.RenderContext, null, $"{data.GetOwner().FullDataPath}{linkIdx}_HULL_{hullIdx}", offset, size);
        editableObject.Init();
        editableObject.SetLocalTransform(hull.Placement.ToGlm());
        var visual = new LinkHullVisual(viewportContext.RenderContext, editableObject, hull);

        var hullProperty = linkProperty.Find($"{nameof(ChunkLink.Hulls)}[{hullIdx}]")!;
        var placementProperty = hullProperty.Find(nameof(ChunkLinkHull.Placement))!;
        var isRebuildNeeded = CreateRebuildCheck(data, link, linkIdx);
        var hullCount = link.Hulls.Count;
        var corners = Corners(hull);
        return new ViewportObject(editableObject, $"LINK_HULL_{placementProperty.Path}", property)
        {
            Transform = placementProperty,
            Category = ViewportObjectCategory.LinkHulls,
            InspectorFocus = hullProperty,
            DuplicatedElement = hullProperty,
            RenderDependencies = [linksProperty],
            Refresh = () =>
            {
                if (isRebuildNeeded() || link.Hulls.Count != hullCount || link.Hulls[hullIdx] != hull)
                {
                    return false;
                }

                var current = Corners(hull);
                if (!current.SequenceEqual(corners))
                {
                    corners = current;
                    visual.SetShape(hull);
                    (editableObject.Offset, editableObject.Size) = GetBounds(hull);
                }

                return true;
            },
        };
    }

    private static (vec3 Offset, vec3 Size) GetBounds(ChunkLinkHull hull)
    {
        if (hull.Vertexes.Count == 0)
        {
            return (-vec3.Ones, vec3.Ones * 2.0f);
        }

        var min = new vec3(hull.Vertexes.Min(v => v.X), hull.Vertexes.Min(v => v.Y), hull.Vertexes.Min(v => v.Z));
        var max = new vec3(hull.Vertexes.Max(v => v.X), hull.Vertexes.Max(v => v.Y), hull.Vertexes.Max(v => v.Z));
        return (min, vec3.Max(max - min, new vec3(0.01f)));
    }

    private static List<(float, float, float)> Corners(ChunkLinkHull hull)
    {
        return hull.Vertexes.Select(vertex => (vertex.X, vertex.Y, vertex.Z)).Concat(hull.Faces.Select(face => ((float)face.Count, 0f, 0f))).ToList();
    }

    private static ViewportObject? CreateLinkedScenery(ChunkLinksData data, ViewportContext viewportContext, PropertyNode property, PropertyNode linksProperty, PropertyNode linkProperty, int linkIdx)
    {
        var link = data.Links[linkIdx];
        var assetManager = AssetManager.Get();
        if (link.Path == LabURI.Empty || !assetManager.DoesAssetExist(link.Path))
        {
            return null;
        }

        var linkedChunk = assetManager.GetAsset<LevelChunk>(link.Path);
        // By its type: a plugin's kind of resource can have any section
        var linkedSceneryUri = linkedChunk.ChunkResources.FirstOrDefault(uri => assetManager.GetAsset(uri) is Assets.Instance.Scenery);
        if (linkedSceneryUri == null)
        {
            return null;
        }

        var linkedScenery = assetManager.GetAssetData<SceneryData>(linkedSceneryUri);
        var linkedSceneryRender = new Rendering.Objects.Scenery(viewportContext.RenderContext, viewportContext.RenderContext.MeshService, linkedScenery);
        linkedSceneryRender.IsVisible = IsLinkedSceneryShown(link);

        var size = vec3.Ones;
        var offset = -vec3.Ones * 0.5f;
        var editableObject = new EditableObject(viewportContext.RenderContext, linkedSceneryRender, $"{data.GetOwner().FullDataPath}{linkIdx}", offset, size);
        editableObject.Init();
        editableObject.SetLocalTransform(link.ChunkMatrix.ToGlm());
        var billboard = viewportContext.EditingContext.CreateChunkLinkBillboard();
        editableObject.AddChild(billboard);

        var linkTransformProperty = linkProperty.Find(nameof(ChunkLink.ChunkMatrix))!;
        var isRebuildNeeded = CreateRebuildCheck(data, link, linkIdx);
        return new ViewportObject(editableObject, $"CHUNK_LINK_{linkTransformProperty.Path}", property)
        {
            Transform = linkTransformProperty,
            Category = ViewportObjectCategory.LinkedScenery,
            InspectorFocus = linkProperty,
            DuplicatedElement = linkProperty,
            RenderDependencies = [linksProperty],
            Draws = uri => uri == linkedSceneryUri,
            Refresh = () =>
            {
                if (isRebuildNeeded())
                {
                    return false;
                }

                linkedSceneryRender.IsVisible = IsLinkedSceneryShown(link);
                return true;
            },
        };
    }

    private static ViewportObject? CreateLoadWall(ChunkLinksData data, ViewportContext viewportContext, PropertyNode property, PropertyNode linksProperty, PropertyNode linkProperty, int linkIdx)
    {
        var link = data.Links[linkIdx];
        if (!LoadWallCorners.IsUsable(link.LoadingWall))
        {
            return null;
        }

        var corners = new LoadWallCorners();
        // A thin box around the wall to pick it by
        var editableObject = new EditableObject(viewportContext.RenderContext, null, $"{data.GetOwner().FullDataPath}{linkIdx}_LOAD_WALL", new vec3(-1.0f, -1.0f, -0.05f), new vec3(2.0f, 2.0f, 0.1f));
        editableObject.Init();
        editableObject.SetLocalTransform(corners.ToTransform(link.LoadingWall));
        // The visual adds itself to the object it's drawn with
        _ = new LoadWallVisual(viewportContext.RenderContext, editableObject, corners);

        var wallProperty = linkProperty.Find(nameof(ChunkLink.LoadingWall))!;
        var isRebuildNeeded = CreateRebuildCheck(data, link, linkIdx);
        return new ViewportObject(editableObject, $"LOAD_WALL_{wallProperty.Path}", property)
        {
            Transform = wallProperty,
            TransformConverter = corners,
            Category = ViewportObjectCategory.LoadWalls,
            InspectorFocus = wallProperty,
            // A load wall is its link's, a copy of the wall is a copy of the link
            DuplicatedElement = linkProperty,
            RenderDependencies = [linksProperty],
            Refresh = () => !isRebuildNeeded(),
        };
    }

    // Links coming or going move the others to other indices, another linked chunk has other scenery, and a wall that comes or goes adds or
    // removes an object
    private static Func<bool> CreateRebuildCheck(ChunkLinksData data, ChunkLink link, int linkIdx)
    {
        var linkCount = data.Links.Count;
        var linkedPath = link.Path;
        var hasWall = LoadWallCorners.IsUsable(link.LoadingWall);
        return () => data.Links.Count != linkCount || data.Links[linkIdx] != link || link.Path != linkedPath || LoadWallCorners.IsUsable(link.LoadingWall) != hasWall;
    }

    private static bool IsLinkedSceneryShown(ChunkLink link)
    {
        return link.Visibility != ChunkLinkVisibility.Hidden;
    }
}
