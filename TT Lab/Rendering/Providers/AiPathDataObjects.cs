using System.Collections.Generic;
using System.Linq;
using TT_Lab.AssetData.Instance;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// An AI path's line between the AI positions it joins, following its ends
internal sealed class AiPathDataObjects : ViewportObjectProvider<AiPathData>
{
    public override List<ViewportObject> GetViewportObjects(AiPathData data, ViewportContext viewportContext, PropertyNode property)
    {
        var visual = new AiPathVisual(viewportContext.RenderContext, $"{data.GetOwner().FullDataPath}_AI_PATH");
        UpdateEnds(data, visual);
        var dependencies = new[] { property.Find($"[data].AssetData.{nameof(AiPathData.PathBegin)}"), property.Find($"[data].AssetData.{nameof(AiPathData.PathEnd)}") }
            .OfType<PropertyNode>().ToList();
        return [new ViewportObject(visual, $"AI_PATH_{property.Path}", property)
        {
            Category = ViewportObjectCategory.AiPaths,
            RenderDependencies = dependencies,
            Refresh = () =>
            {
                UpdateEnds(data, visual);
                return true;
            }
        }];
    }

    private static void UpdateEnds(AiPathData data, AiPathVisual visual)
    {
        visual.SetEnds(AiPathData.GetPosition(data.PathBegin), AiPathData.GetPosition(data.PathEnd));
    }
}
