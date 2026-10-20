using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using GlmSharp;
using TT_Lab.Assets;
using TT_Lab.Rendering.Objects;
using TT_Lab.Util;
using TT_Lab.ViewModels;

namespace TT_Lab.Rendering.Providers;

// What a plugin's viewport provider (ViewportObjectProvider<T>) draws its data with, the way TT Lab draws its own: a marker (an icon facing
// the camera, a position's), a see-through box (a trigger's), lines (a path's) and a game model (an object instance's). Each is an object of
// the scene at the origin, its box sized for picking, for the provider to place (SetPosition, SetRotation, SetScale) and to hand a
// ViewportObject with the nodes the gizmo edits. Made on the thread the provider runs on, like TT Lab's own objects
public static class ViewportVisuals
{
    // How wide lines are, in pixels: a path's spline
    private const float LineWidth = 3.0f;

    // A marker in the color, the size of a position's
    public static EditableObject Marker(ViewportContext context, string name, Color color)
    {
        ArgumentNullException.ThrowIfNull(context);
        var billboard = context.EditingContext.CreateMarkerBillboard(ToVec4(color));
        return new EditableObject(context.RenderContext, billboard, name, -vec3.Ones, vec3.Ones * 2.0f);
    }

    // A see-through box of the size around the object's place, which its scale scales further
    public static EditableObject Box(ViewportContext context, string name, vec3 size, Color color)
    {
        ArgumentNullException.ThrowIfNull(context);
        var visual = BufferGeneration.GetVolumeBuffer(context.RenderContext).Model!;
        visual.Diffuse = ToVec4(color) with { w = color.A / 255.0f * BufferGeneration.VolumeOpacity };
        // The volume goes from -1 to 1
        visual.Scale(size * 0.5f);
        var box = new EditableObject(context.RenderContext, visual, name, -size * 0.5f, size)
        {
            UnselectedColor = visual.Diffuse,
            SelectedColor = ToVec4(color) with { w = color.A / 255.0f * BufferGeneration.SelectedVolumeOpacity },
        };
        return box;
    }

    // Lines through the points in world space, back to the first one when closed: not picked, an object of its own of the provider's points
    // picks them. Refresh changes them with SetLines
    public static PolylineVisual Lines(ViewportContext context, string name, IReadOnlyList<vec3> points, Color color, bool closed = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        var lines = new PolylineVisual(context.RenderContext, name);
        SetLines(lines, points, color, closed);
        return lines;
    }

    public static void SetLines(PolylineVisual lines, IReadOnlyList<vec3> points, Color color, bool closed = false)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(points);
        var through = closed && points.Count > 2 ? points.Append(points[0]).ToArray() : points.ToArray();
        lines.SetGeometry(through.Length < 2 ? [] : [new PolylineStroke(through, ToVec4(color), LineWidth)]);
    }

    // The game model drawn like an instance of an object of it, none when the project has no model of the URI
    public static EditableObject? Model(ViewportContext context, string name, LabURI ogi)
    {
        ArgumentNullException.ThrowIfNull(context);
        var assets = AssetManager.Get();
        if (ogi == LabURI.Empty || !assets.DoesAssetExist(ogi) || assets.GetAsset(ogi) is not Assets.Code.OGI)
        {
            return null;
        }

        return ObjectInstanceDataObjects.CreateVisual(context.RenderContext, ogi, name);
    }

    private static vec4 ToVec4(Color color) => new(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f, color.A / 255.0f);
}
