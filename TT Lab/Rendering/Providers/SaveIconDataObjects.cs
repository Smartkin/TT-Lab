using System.Collections.Generic;
using TT_Lab.AssetData.Global;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// The save icon upright on the floor grid, in the frame its animation panel plays (the object's user data is the preview it shows it with)
internal sealed class SaveIconDataObjects : ViewportObjectProvider<SaveIconData>
{
    public override List<ViewportObject> GetViewportObjects(SaveIconData data, ViewportContext viewportContext, PropertyNode property)
    {
        var context = viewportContext.RenderContext;
        var preview = new SaveIconPreview(context, data.GetOwner().URI, data.Icon);
        var (min, max) = SaveIconPreview.GetBounds(data.Icon);
        var editableObject = new EditableObject(context, preview, "SAVE_ICON_PREVIEW_EDITABLE", min, max - min)
        {
            IsSelectable = false
        };
        return [new ViewportObject(editableObject, $"SAVE_ICON_PREVIEW_{property.Path}", property, preview)];
    }
}
