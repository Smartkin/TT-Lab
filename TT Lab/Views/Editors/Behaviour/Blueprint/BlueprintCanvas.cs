using System;
using Avalonia;
using Nodify;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// Nodify's editor zooming out further than its own least zoom: Nodify keeps <see cref="NodifyEditor.MinViewportZoom"/> at 0.1 or more,
/// and the largest graphs, laid out, are wider than that shows (Fit showed a third of one). Its theme and styles are Nodify's editor's
/// </summary>
internal sealed class BlueprintCanvas : NodifyEditor
{
    public const double LeastZoom = 0.02;

    static BlueprintCanvas()
    {
        MinViewportZoomProperty.OverrideMetadata<BlueprintCanvas>(new StyledPropertyMetadata<double>(LeastZoom,
            coerce: (_, value) => Math.Max(LeastZoom, value)));
    }

    protected override Type StyleKeyOverride => typeof(NodifyEditor);
}
