using System.Collections.Generic;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A chunk's sky, its meshes drawn around the camera
internal sealed class SkydomeDataObjects : ViewportObjectProvider<SkydomeData>
{
    public override List<ViewportObject> GetViewportObjects(SkydomeData data, ViewportContext viewportContext, PropertyNode property)
    {
        var visual = new Skydome(viewportContext.RenderContext, data, viewportContext.RenderContext.MeshService);
        var editableObject = new EditableObject(viewportContext.RenderContext, visual, "SKYDOME_EDITABLE")
        {
            IsSelectable = false
        };
        var sky = data.GetOwner().URI;
        return [new ViewportObject(editableObject, $"SKYDOME_EDITABLE_{property.Path}", property) { Category = ViewportObjectCategory.Skydome, Draws = uri => uri == sky }];
    }
}
