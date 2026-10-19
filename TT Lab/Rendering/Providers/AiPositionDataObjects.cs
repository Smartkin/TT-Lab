using System.Collections.Generic;
using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.Rendering.Providers;

// An AI position's billboard and the ring of its radius, with the handle the radius is dragged by
internal sealed class AiPositionDataObjects : ViewportObjectProvider<AiPositionData>
{
    // Half the size of the box the radius handle is picked by
    private const float RadiusHandleSize = 0.2f;

    public override List<ViewportObject> GetViewportObjects(AiPositionData data, ViewportContext viewportContext, PropertyNode property)
    {
        var owner = data.GetOwner();
        var visual = viewportContext.EditingContext.CreateAiPositionBillboard();
        var color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Blue);
        visual.Diffuse = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * 0.5f);

        // Same size as the billboard
        var size = vec3.Ones * 2.0f;
        var offset = -vec3.Ones;
        var editableObject = new EditableObject(viewportContext.RenderContext, visual, owner.FullDataPath, offset, size);
        color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.LightBlue);
        editableObject.SelectedColor = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * 0.25f);
        editableObject.UnselectedColor = visual.Diffuse;
        editableObject.SetPosition(data.Coords.ToGlm());

        var coords = property.Find($"[data].AssetData.{nameof(AiPositionData.Coords)}");
        var radius = property.Find($"[data].AssetData.{nameof(AiPositionData.Radius)}");
        var objects = new List<ViewportObject>
        {
            new(editableObject, property.Path, property)
            {
                Position = coords,
                Category = ViewportObjectCategory.AiPositions,
            }
        };
        if (coords == null || radius == null)
        {
            return objects;
        }

        // The radius is dragged by a handle on its ring, whose distance from the position it takes
        var converter = new AiPositionRadiusHandle(coords);
        var handle = new EditableObject(viewportContext.RenderContext, null, $"{owner.FullDataPath}_RADIUS", -vec3.Ones * RadiusHandleSize, vec3.Ones * RadiusHandleSize * 2.0f);
        handle.SetPosition(converter.ToPosition(data.Radius));
        var ring = new AiPositionRadiusVisual(viewportContext.RenderContext, editableObject, handle, data.Radius);
        objects[0] = objects[0] with
        {
            RenderDependencies = [radius],
            Refresh = () =>
            {
                ring.Radius = radius.GetValue<float>();
                return true;
            },
        };
        objects.Add(new ViewportObject(handle, $"{property.Path}_RADIUS", property)
        {
            Position = radius,
            PositionConverter = converter,
            Category = ViewportObjectCategory.AiPositions,
            InspectorFocus = radius,
            RenderDependencies = [coords],
            Refresh = () =>
            {
                handle.SetPosition(converter.ToPosition(radius.GetValue()));
                return true;
            },
        });
        return objects;
    }
}

/// <summary>
/// The handle of an AI position's radius stands on the +X side of its ring, and the radius is how far from the position it's dragged
/// </summary>
internal sealed class AiPositionRadiusHandle(PropertyNode coords) : IPositionConverter
{
    private vec3 Center => coords.GetValue() is Vector3 center ? center.ToGlm() : vec3.Zero;

    public vec3 ToPosition(object? data) => AiPositionRadiusVisual.HandlePosition(Center, data is float radius ? radius : 0.0f);

    public object ToData(vec3 position) => (position - Center).Length;
}
