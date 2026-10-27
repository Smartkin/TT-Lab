using System;
using System.Collections.Generic;
using GlmSharp;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;

namespace TT_Lab.Rendering.Providers;

// The viewport handles that edit a camera's subtypes' geometry, which CameraGeometry derives the game's values from
internal static class CameraHandles
{
    private const float PointHandleAlpha = 0.5f;
    private const float SelectedHandleAlpha = 0.25f;

    /// <summary>
    /// The objects the viewport edits a camera's geometry with: a handle for every point, a box for every zone box, the boss camera's
    /// arena. Each edits its own node, so the inspector follows.
    /// </summary>
    public static List<ViewportObject> CreateHandles(ViewportContext context, PropertyNode property, PropertyNode cameraProperty, CameraSubBase? camera, string name, vec4 color)
    {
        var objects = new List<ViewportObject>();
        switch (camera)
        {
            case CameraPoint:
            case CameraPoint2:
                AddPoint(objects, context, property, cameraProperty, "Point", $"{name}_POINT", color, null);
                break;
            case CameraLine:
            case CameraLine2:
                AddPoint(objects, context, property, cameraProperty, "LineStart", $"{name}_START", color, null);
                AddPoint(objects, context, property, cameraProperty, "LineEnd", $"{name}_END", color, null);
                break;
            case CameraPath path:
                for (var i = 0; i < path.PathPoints.Count; i++)
                {
                    AddPoint(objects, context, property, cameraProperty, $"PathPoints[{i}]", $"{name}_POINT_{i}", color, cameraProperty.Find($"PathPoints[{i}]"));
                }

                break;
            case CameraSpline spline:
                for (var i = 0; i < spline.Samples.Count; i++)
                {
                    AddPoint(objects, context, property, cameraProperty, $"Samples[{i}]", $"{name}_POINT_{i}", color, cameraProperty.Find($"Samples[{i}]"));
                }

                break;
            case CameraZone:
                AddBox(objects, context, property, cameraProperty, nameof(CameraZone.CameraBoxTransform), $"{name}_CAMERA_BOX", color);
                AddBox(objects, context, property, cameraProperty, nameof(CameraZone.TargetBoxTransform), $"{name}_TARGET_BOX", new vec4(0.4f, 0.9f, 0.4f, 1.0f));
                break;
            case BossCamera boss:
                AddArena(objects, context, property, cameraProperty, boss, $"{name}_ARENA", color);
                break;
        }

        return objects;
    }

    private static void AddPoint(List<ViewportObject> objects, ViewportContext context, PropertyNode property, PropertyNode cameraProperty, string path, string name, vec4 color, PropertyNode? element)
    {
        var pointProperty = cameraProperty.Find(path);
        if (pointProperty?.GetValue() is not Vector4 point)
        {
            return;
        }

        var visual = context.EditingContext.CreatePathBillboard();
        visual.Diffuse = color with { w = PointHandleAlpha };
        var size = vec3.Ones * 2.0f;
        var offset = -vec3.Ones;
        var handle = new EditableObject(context.RenderContext, visual, name, offset, size)
        {
            SelectedColor = color with { w = SelectedHandleAlpha },
            UnselectedColor = visual.Diffuse,
        };
        handle.SetPosition(new vec3(point.X, point.Y, point.Z));
        objects.Add(new ViewportObject(handle, $"CAMERA_HANDLE_{pointProperty.Path}", property)
        {
            Position = pointProperty,
            Category = ViewportObjectCategory.CameraPaths,
            InspectorFocus = pointProperty,
            DuplicatedElement = element,
        });
    }

    private static void AddBox(List<ViewportObject> objects, ViewportContext context, PropertyNode property, PropertyNode cameraProperty, string path, string name, vec4 color)
    {
        var boxProperty = cameraProperty.Find(path);
        if (boxProperty?.GetValue() is not Matrix4 box)
        {
            return;
        }

        var visual = BufferGeneration.GetVolumeBuffer(context.RenderContext).Model!;
        visual.Diffuse = color with { w = BufferGeneration.VolumeOpacity };
        var converter = new UnitBoxConverter();
        var editable = new EditableObject(context.RenderContext, visual, name, -vec3.Ones, vec3.Ones * 2.0f)
        {
            SelectedColor = color with { w = BufferGeneration.SelectedVolumeOpacity },
            UnselectedColor = visual.Diffuse,
        };
        editable.SetLocalTransform(converter.ToTransform(box));
        objects.Add(new ViewportObject(editable, $"CAMERA_BOX_{boxProperty.Path}", property)
        {
            Transform = boxProperty,
            TransformConverter = converter,
            Category = ViewportObjectCategory.CameraPaths,
            InspectorFocus = cameraProperty,
        });
    }

    private static void AddArena(List<ViewportObject> objects, ViewportContext context, PropertyNode property, PropertyNode cameraProperty, BossCamera boss, string name, vec4 color)
    {
        var matrixProperty = cameraProperty.Find(nameof(BossCamera.ArenaToWorld));
        var orbitProperty = cameraProperty.Find(nameof(BossCamera.Orbit));
        if (matrixProperty?.GetValue() is not Matrix4 arenaToWorld || orbitProperty == null)
        {
            return;
        }

        var editable = new EditableObject(context.RenderContext, null, name, new vec3(-boss.Orbit.Y, 0, -boss.Orbit.Y), new vec3(boss.Orbit.Y * 2, Math.Max(boss.Orbit.X, 0.01f), boss.Orbit.Y * 2));
        editable.Init();
        editable.SetLocalTransform(arenaToWorld.ToGlm());
        var arena = new CameraArenaVisual(context.RenderContext, editable, color, boss.Orbit.Y, boss.Orbit.X);
        objects.Add(new ViewportObject(editable, $"CAMERA_ARENA_{matrixProperty.Path}", property)
        {
            Transform = matrixProperty,
            Category = ViewportObjectCategory.CameraPaths,
            InspectorFocus = cameraProperty,
            RenderDependencies = [orbitProperty],
            Refresh = () =>
            {
                arena.SetShape(boss.Orbit.Y, boss.Orbit.X);
                editable.Offset = new vec3(-boss.Orbit.Y, 0, -boss.Orbit.Y);
                editable.Size = new vec3(boss.Orbit.Y * 2, Math.Max(boss.Orbit.X, 0.01f), boss.Orbit.Y * 2);
                return true;
            },
        });
    }

    /// <summary>
    /// A zone box is a matrix taking the unit cube from its corner, the viewport's volume cube goes from -1 to 1
    /// </summary>
    internal sealed class UnitBoxConverter : ITransformConverter
    {
        private static readonly mat4 UnitToVolume = mat4.Translate(new vec3(0.5f)) * mat4.Scale(0.5f);
        private static readonly mat4 VolumeToUnit = UnitToVolume.Inverse;

        public mat4 ToTransform(Matrix4 data) => data.ToGlm() * UnitToVolume;

        public Matrix4 ToData(mat4 transform) => (transform * VolumeToUnit).ToTwin();
    }
}
