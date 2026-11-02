using System;
using System.Reflection;
using Avalonia;
using Nodify;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// Nodify's editor zooming out further than its own least zoom: Nodify keeps <see cref="NodifyEditor.MinViewportZoom"/> at 0.1 or more,
/// and the largest graphs, laid out, are wider than that shows (Fit showed a third of one). A drag going on snaps to the grid given last
/// (<see cref="SnapTo"/>). Its theme and styles are Nodify's editor's
/// </summary>
internal sealed class BlueprintCanvas : NodifyEditor
{
    public const double LeastZoom = 0.02;

    // Nodify's drag takes the editor's GridCellSize as it starts, into its strategy's field: internal, recheck them after updating Nodify
    private static readonly FieldInfo? Strategy = typeof(NodifyEditor).GetField("_draggingStrategy", BindingFlags.NonPublic | BindingFlags.Instance);

    static BlueprintCanvas()
    {
        MinViewportZoomProperty.OverrideMetadata<BlueprintCanvas>(new StyledPropertyMetadata<double>(LeastZoom,
            coerce: (_, value) => Math.Max(LeastZoom, value)));
    }

    protected override Type StyleKeyOverride => typeof(NodifyEditor);

    /// <summary>
    /// The grid the nodes, frames and notes dragged snap to, a drag going on too: Ctrl pressed or let go of during it switches snapping
    /// </summary>
    public void SnapTo(uint cell)
    {
        GridCellSize = cell;
        if (Strategy?.GetValue(this) is { } strategy &&
            strategy.GetType().GetField("_gridCellSize", BindingFlags.NonPublic | BindingFlags.Instance) is { FieldType: var type } field && type == typeof(uint))
        {
            field.SetValue(strategy, cell);
        }
    }
}
