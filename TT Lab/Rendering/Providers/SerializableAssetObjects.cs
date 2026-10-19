using System.Collections.Generic;
using TT_Lab.Assets;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// An asset shows what its data shows while it has its data loaded
internal sealed class SerializableAssetObjects : ViewportObjectProvider<SerializableAsset>
{
    public override List<ViewportObject> GetViewportObjects(SerializableAsset asset, ViewportContext viewportContext, PropertyNode property)
    {
        var result = new List<ViewportObject>();
        if (asset.LoadedData is { } data)
        {
            result.AddRange(ViewportObjectProviders.Of(data, viewportContext, property));
        }

        return result;
    }
}
