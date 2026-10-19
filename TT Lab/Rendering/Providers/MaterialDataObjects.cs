using System.Collections.Generic;
using GlmSharp;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A material's preview, a sphere standing on the floor drawn with it, made again in place whenever the material's data changes
internal sealed class MaterialDataObjects : ViewportObjectProvider<MaterialData>
{
    public override List<ViewportObject> GetViewportObjects(MaterialData material, ViewportContext viewportContext, PropertyNode property)
    {
        var context = viewportContext.RenderContext;
        var preview = new MaterialPreview(context, material);
        var editableObject = new EditableObject(context, preview, "MATERIAL_PREVIEW_EDITABLE", new vec3(-1, 0, -1), new vec3(2, 2, 2))
        {
            IsSelectable = false
        };
        var data = property.Find(nameof(SerializableAsset.AssetData)) ?? property;
        return [new ViewportObject(editableObject, $"MATERIAL_PREVIEW_{property.Path}", property)
        {
            RenderDependencies = [data],
            Refresh = () =>
            {
                preview.Refresh();
                return true;
            }
        }];
    }
}
