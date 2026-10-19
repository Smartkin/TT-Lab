using System.Collections.Generic;
using System.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A model on its own, drawn again with the materials its parts draw with once another one is picked for a slot
internal sealed class OGIDataObjects : ViewportObjectProvider<OGIData>
{
    public override List<ViewportObject> GetViewportObjects(OGIData data, ViewportContext viewportContext, PropertyNode property)
    {
        var context = viewportContext.RenderContext;
        var ogiRender = new OGI(context, context.SkeletonManager, context.MeshService, data);
        var (offset, size) = data.GetBounds();
        var materials = property.Find($"{nameof(SerializableAsset.AssetData)}.{nameof(OGIData.MaterialSlots)}");
        var viewportObject = new ViewportObject(new EditableObject(context, ogiRender, "OGIRender", offset, size), property.Name, property, ogiRender)
        {
            RenderDependencies = materials == null ? [] : [materials],
            // The meshes are made again with the materials their parts have now, the ones made before are kept by the models' URIs
            Refresh = () =>
            {
                var models = data.RigidModelIds.Append(data.Skin).Append(data.BlendSkin).Where(model => model != LabURI.Empty).ToList();
                context.QueueRenderAction(() => context.MeshService.Forget(models));
                return false;
            }
        };
        return [viewportObject];
    }
}
