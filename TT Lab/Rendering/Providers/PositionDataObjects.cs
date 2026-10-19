using System.Collections.Generic;
using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A position's billboard
internal sealed class PositionDataObjects : ViewportObjectProvider<PositionData>
{
    public override List<ViewportObject> GetViewportObjects(PositionData data, ViewportContext viewportContext, PropertyNode property)
    {
        var visual = viewportContext.EditingContext.CreatePositionBillboard();
        var color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Blue);
        visual.Diffuse = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * 0.5f);

        // Same size as the billboard
        var size = vec3.Ones * 2.0f;
        var offset = -vec3.Ones;
        var editableObject = new EditableObject(viewportContext.RenderContext, visual, data.GetOwner().FullDataPath, offset, size);
        color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.LightBlue);
        editableObject.SelectedColor = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * 0.25f);
        editableObject.UnselectedColor = visual.Diffuse;
        editableObject.SetPosition(data.Coords.ToGlm());

        return [new ViewportObject(editableObject, property.Path, property)
        {
            Position = property.Find($"[data].AssetData.{nameof(PositionData.Coords)}"),
            Category = ViewportObjectCategory.Positions,
        }];
    }
}
