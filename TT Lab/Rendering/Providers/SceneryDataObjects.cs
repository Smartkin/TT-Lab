using System;
using System.Collections.Generic;
using System.Linq;
using GlmSharp;
using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Scenery;
using TT_Lab.Assets;
using TT_Lab.Extensions;
using TT_Lab.Project;
using TT_Lab.Rendering.Lighting;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.TwinsanityInterchange.Common.Lights;

namespace TT_Lab.Rendering.Providers;

// A chunk's scenery: its lighting and fog over the scene, its placed meshes and LODs, its lights' icons, the box it keeps the chunk's objects
// in, its dynamic scenery and its collision
internal sealed class SceneryDataObjects : ViewportObjectProvider<SceneryData>
{
    public override List<ViewportObject> GetViewportObjects(SceneryData data, ViewportContext viewportContext, PropertyNode property)
    {
        var owner = data.GetOwner();
        var result = new List<ViewportObject>();
        var renderContext = viewportContext.RenderContext;
        // The chunk's lights light its objects, its fog goes over them
        void ApplyLights()
        {
            renderContext.Lights = SceneLights.Of(data);
            renderContext.Fog = data.GetFog();
        }

        ApplyLights();
        var editingObject = new EditableObject(renderContext, null, $"SCENERY_{owner.FullDataPath}")
        {
            IsSelectable = false
        };
        PropertyNode?[] lighting = [property.Find($"[data].AssetData.{nameof(SceneryData.AmbientLights)}"), property.Find($"[data].AssetData.{nameof(SceneryData.DirectionalLights)}"),
            property.Find($"[data].AssetData.{nameof(SceneryData.PointLights)}"), property.Find($"[data].AssetData.{nameof(SceneryData.SpotLights)}"),
            property.Find($"[data].AssetData.{nameof(SceneryData.Fog)}")];
        result.Add(new ViewportObject(editingObject, $"SCENERY_{property.Path}", property)
        {
            Category = ViewportObjectCategory.Scenery,
            RenderDependencies = lighting.OfType<PropertyNode>().ToList(),
            Refresh = () =>
            {
                ApplyLights();
                return true;
            },
        });
        result.AddRange(GetPlacementObjects(data, viewportContext, property));
        result.AddRange(GetLightObjects(data, viewportContext, property));
        if (GetBoundsObject(data, viewportContext, property) is { } bounds)
        {
            result.Add(bounds);
        }

        if (data.DynamicScenery != LabURI.Empty)
        {
            var dynamicSceneryVisual = new DynamicScenery(viewportContext.RenderContext, viewportContext.RenderContext.MeshService, AssetManager.Get().GetAssetData<DynamicSceneryData>(data.DynamicScenery));
            var dynamicSceneryEditingObject = new EditableObject(viewportContext.RenderContext, dynamicSceneryVisual,
                $"DYNAMIC_SCENERY_{owner.FullDataPath}")
            {
                IsSelectable = false
            };
            result.Add(new ViewportObject(dynamicSceneryEditingObject, $"DYNAMIC_SCENERY_{property.Path}", property) { Category = ViewportObjectCategory.DynamicScenery });
            var boundsEditingObject = new EditableObject(viewportContext.RenderContext, new DynamicSceneryBounds(viewportContext.RenderContext, dynamicSceneryVisual),
                $"DYNAMIC_SCENERY_BOUNDS_{owner.FullDataPath}")
            {
                IsSelectable = false
            };
            result.Add(new ViewportObject(boundsEditingObject, $"DYNAMIC_SCENERY_BOUNDS_{property.Path}", property) { Category = ViewportObjectCategory.DynamicSceneryBounds });
        }

        if (data.Collision != LabURI.Empty)
        {
            var collisionVisual = (Collision)viewportContext.RenderContext.MeshService.GetMesh(data.Collision).Model!;
            var collisionEditing =
                new EditableObject(viewportContext.RenderContext, collisionVisual, $"COLLISION_{owner.FullDataPath}")
                {
                    IsSelectable = false
                };
            var collisionData = AssetManager.Get().GetAssetData<CollisionData>(data.Collision);
            var shape = property.Find($"[data].AssetData.{nameof(SceneryData.CollisionShape)}");
            // Shown or hidden by the Collision layer: hidden here as well, the scenery's objects made again with the layer on (a mesh
            // placed or deleted in the scenery mode) left it hidden while the layer was ticked
            result.Add(new ViewportObject(collisionEditing, $"COLLISION_{property.Path}", property, collisionData)
            {
                Category = ViewportObjectCategory.Collision,
                RenderDependencies = shape == null ? [] : [shape],
                // Edited triangles go into the buffer every copy of the collision's mesh draws
                Refresh = () =>
                {
                    renderContext.QueueRenderAction(() => renderContext.MeshFactory.RebuildCollisionMesh(collisionVisual, collisionData));
                    return true;
                },
            });
        }

        return result;
    }

    // Every placed mesh on its own, picked and edited in the viewport's scenery mode like an instance, a LOD drawn with the mesh of the camera's
    // distance like the game draws it
    private static List<ViewportObject> GetPlacementObjects(SceneryData data, ViewportContext viewportContext, PropertyNode property)
    {
        var result = new List<ViewportObject>();
        var list = property.Find($"[data].AssetData.{nameof(SceneryData.Placements)}");
        for (var i = 0; i < data.Placements.Count; i++)
        {
            var placement = data.Placements[i];
            var element = list?.Children.ElementAtOrDefault(i);
            if (CreatePlacementVisual(viewportContext.RenderContext, placement, $"{placement.Description} (placed mesh {i})", true) is not { } editable)
            {
                continue;
            }

            result.Add(new ViewportObject(editable, $"SCENERY_PLACEMENT_{element?.Path ?? i.ToString()}", property)
            {
                Transform = element?.FindChild($".{nameof(SceneryPlacement.Matrix)}"),
                Category = ViewportObjectCategory.Scenery,
                Mode = ViewportEditMode.Scenery,
                DuplicatedElement = element,
                InspectorRoot = element,
            });
        }

        return result;
    }

    /// <summary>
    /// What a placed mesh or LOD looks like in a viewport where it's placed: its mesh, a LOD's closest level's or, following the distance,
    /// the level the game draws at the camera's (<see cref="LodVisual"/>), in the box it's culled by. None for a LOD without levels or a mesh
    /// that can't be drawn
    /// </summary>
    internal static EditableObject? CreatePlacementVisual(RenderContext renderContext, SceneryPlacement placement, String name, Boolean followsDistance = false)
    {
        var min = new vec3(placement.Box.V1.X, placement.Box.V1.Y, placement.Box.V1.Z);
        var size = new vec3(placement.Box.V2.X, placement.Box.V2.Y, placement.Box.V2.Z) - min;
        var model = placement.Model;
        Renderable? mesh;
        if (placement.IsLod)
        {
            var lod = AssetManager.Get().GetAssetData<LodModelData>(placement.Model);
            if (lod.Meshes.Count == 0)
            {
                return null;
            }

            model = lod.Meshes[0];
            mesh = followsDistance ? new LodVisual(renderContext, renderContext.MeshService, lod, min + size * 0.5f) : renderContext.MeshService.GetMesh(model, true).Model;
        }
        else
        {
            mesh = renderContext.MeshService.GetMesh(model, true).Model;
        }

        if (mesh == null)
        {
            return null;
        }

        if (mesh is Mesh placedMesh)
        {
            placedMesh.IsPlaced = true;
        }

        // Darkened like a selected instance a mesh disappeared against the dark walls around it
        var editable = new EditableObject(renderContext, mesh, name, min, size) { SelectedColor = new vec4(1.0f, 0.78f, 0.5f, 1.0f) };
        editable.SetLocalTransform(placement.Matrix.ToGlm());
        return editable;
    }

    // The box the game keeps the chunk's objects in, picked and dragged by the handle on its top
    private static ViewportObject? GetBoundsObject(SceneryData data, ViewportContext viewportContext, PropertyNode property)
    {
        var bounds = property.Find($"[data].AssetData.{nameof(SceneryData.Bounds)}");
        var center = bounds?.FindChild($".{nameof(SceneryBounds.Center)}");
        var halfSize = bounds?.FindChild($".{nameof(SceneryBounds.HalfSize)}");
        if (bounds == null || center == null || halfSize == null)
        {
            return null;
        }

        var top = new SceneryBoundsTop(halfSize);
        var handle = new SceneryBoundsHandle(viewportContext.RenderContext, $"{data.GetOwner().FullDataPath}_BOUNDS");
        handle.SetPosition(top.ToPosition(center.GetValue()));
        handle.SetScale(SceneryBounds.HalfSizeOf(data));
        _ = new SceneryBoundsVisual(viewportContext.RenderContext, handle);
        return new ViewportObject(handle, $"SCENERY_BOUNDS_{property.Path}", property)
        {
            Position = center,
            PositionConverter = top,
            Scale = halfSize,
            Category = ViewportObjectCategory.SceneryBounds,
            InspectorFocus = bounds,
        };
    }

    // Every light at its place with its icon, a directional or spot light turned the way of its direction
    private static List<ViewportObject> GetLightObjects(SceneryData data, ViewportContext viewportContext, PropertyNode property)
    {
        var result = new List<ViewportObject>();
        var renderContext = viewportContext.RenderContext;
        var owner = data.GetOwner();
        (string List, IReadOnlyList<Light> Lights)[] kinds = [(nameof(SceneryData.AmbientLights), data.AmbientLights), (nameof(SceneryData.DirectionalLights), data.DirectionalLights),
            (nameof(SceneryData.PointLights), data.PointLights), (nameof(SceneryData.SpotLights), data.SpotLights)];
        foreach (var (list, lights) in kinds)
        {
            for (var i = 0; i < lights.Count; i++)
            {
                var light = lights[i];
                var lightNode = property.Find($"[data].AssetData.{list}[{i}]");
                var positionNode = lightNode?.FindChild($".{nameof(Light.Position)}");
                if (lightNode == null || positionNode == null)
                {
                    continue;
                }

                var billboard = viewportContext.EditingContext.CreateLightBillboard();
                var editableObject = new EditableObject(renderContext, billboard, $"{owner.FullDataPath}_{list}{i}", -vec3.Ones, vec3.Ones * 2.0f);
                editableObject.SetPosition(new vec3(light.Position.X, light.Position.Y, light.Position.Z));
                var visual = new SceneryLightVisual(renderContext, editableObject, light);
                var directionNode = light is DirectionalLight or SpotLight ? lightNode.FindChild(".Direction") : null;
                var rotation = directionNode == null ? null : new LightDirectionRotation(directionNode);
                if (rotation != null)
                {
                    editableObject.SetRotation(rotation.ToRotation(directionNode!.GetValue()));
                }

                result.Add(new ViewportObject(editableObject, positionNode.Path, property)
                {
                    Position = positionNode,
                    Rotation = directionNode,
                    RotationConverter = rotation,
                    Category = ViewportObjectCategory.Lights,
                    InspectorFocus = lightNode,
                    DuplicatedElement = lightNode,
                    RenderDependencies = [lightNode],
                    Refresh = () =>
                    {
                        visual.Update(light);
                        return true;
                    },
                });
            }
        }

        return result;
    }
}

// The fog a chunk's scenery picks as the chunk's version of the game draws it
internal static class SceneryDataFog
{
    /// <summary>
    /// The game's fog of the chunk, its table the way the chunk's version of the game draws it
    /// </summary>
    public static GameFog GetFog(this SceneryData data)
    {
        var owner = data.GetOwner();
        var xbox = owner != null && ProjectContext.Current is Project.Project project
                   && project.GetPlatform(owner.Package) == Project.Project.GamePlatform.Xbox;
        return GameFog.Of(data.Fog, xbox);
    }
}
