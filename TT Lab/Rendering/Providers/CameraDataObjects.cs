using System.Collections.Generic;
using System.Linq;
using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A camera's trigger box with its icon, the lines of its subtypes and the handles that edit their geometry
internal sealed class CameraDataObjects : ViewportObjectProvider<CameraData>
{
    public override List<ViewportObject> GetViewportObjects(CameraData camera, ViewportContext viewportContext, PropertyNode property)
    {
        var visual = BufferGeneration.GetVolumeBuffer(viewportContext.RenderContext).Model!;
        var color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Blue);
        visual.Diffuse = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * BufferGeneration.VolumeOpacity);

        // The cube goes from -1 to 1 before the trigger's scale
        var size = vec3.Ones * 2.0f;
        var offset = -vec3.Ones;
        var owner = camera.GetOwner();
        var editableObject = new EditableObject(viewportContext.RenderContext, visual, owner.FullDataPath, offset, size);
        color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.LightBlue);
        editableObject.SelectedColor = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * BufferGeneration.SelectedVolumeOpacity);
        editableObject.UnselectedColor = visual.Diffuse;
        editableObject.SetPosition(camera.Trigger.Position.ToGlm());
        editableObject.SetRotation(new quat(camera.Trigger.Rotation.ToRadiansGlm()));
        editableObject.SetScale(camera.Trigger.Scale.ToGlm());
        editableObject.AddChild(viewportContext.EditingContext.CreateCameraBillboard());

        var cameraPaths = new PolylineVisual(viewportContext.RenderContext, $"{owner.FullDataPath}_PATHS");
        UpdateCameraPaths(camera, cameraPaths);
        var positionProperty = property.Find($"[data].AssetData.{nameof(CameraData.Trigger)}.{nameof(TriggerData.Position)}");
        var lookAtProperty = property.Find($"[data].AssetData.{nameof(CameraData.CameraLookAt)}");
        var positioningProperty = property.Find($"[data].AssetData.{nameof(CameraData.CameraPositioning)}");
        var dependencies = new[] { lookAtProperty, positioningProperty, positionProperty }.OfType<PropertyNode>().ToList();
        var shapes = (Camera1: CameraGeometry.Snapshot(camera.CameraLookAt), Camera2: CameraGeometry.Snapshot(camera.CameraPositioning));
        var objects = new List<ViewportObject>
        {
            new(editableObject, $"CAMERA_{property.Path}", property)
            {
                Position = positionProperty,
                Rotation = property.Find($"[data].AssetData.{nameof(CameraData.Trigger)}.{nameof(TriggerData.Rotation)}"),
                Scale = property.Find($"[data].AssetData.{nameof(CameraData.Trigger)}.{nameof(TriggerData.Scale)}"),
                Category = ViewportObjectCategory.Cameras,
            },
            new(cameraPaths, $"CAMERA_PATHS_{property.Path}", property)
            {
                Category = ViewportObjectCategory.CameraPaths,
                RenderDependencies = dependencies,
                Refresh = () =>
                {
                    // The handles are objects of their own, they have to be made again when a camera changes its kind or its points
                    if (!CameraGeometry.SameLayout(shapes.Camera1, CameraGeometry.Snapshot(camera.CameraLookAt)) || !CameraGeometry.SameLayout(shapes.Camera2, CameraGeometry.Snapshot(camera.CameraPositioning)))
                    {
                        return false;
                    }

                    UpdateCameraPaths(camera, cameraPaths);
                    return true;
                }
            }
        };
        if (lookAtProperty != null)
        {
            objects.AddRange(CameraHandles.CreateHandles(viewportContext, property, lookAtProperty, camera.CameraLookAt, owner.FullDataPath + "_CAMERA1", PathGeometry.LookAtColor));
        }

        if (positioningProperty != null)
        {
            objects.AddRange(CameraHandles.CreateHandles(viewportContext, property, positioningProperty, camera.CameraPositioning, owner.FullDataPath + "_CAMERA2", PathGeometry.PositioningColor));
        }

        return objects;
    }

    private static void UpdateCameraPaths(CameraData camera, PolylineVisual visual)
    {
        var strokes = new List<PolylineStroke>();
        var markers = new List<PolylineMarker>();
        var trigger = camera.Trigger.Position.ToGlm();
        PathGeometry.AddCamera(strokes, markers, camera.CameraLookAt, trigger, PathGeometry.LookAtColor);
        PathGeometry.AddCamera(strokes, markers, camera.CameraPositioning, trigger, PathGeometry.PositioningColor);
        visual.SetGeometry(strokes, markers);
    }
}
