using System.Collections.Generic;
using GlmSharp;
using TT_Lab.Rendering.Providers;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TtLab.Samples.Notes;

// A note in its chunk's scene: a marker of its color where it stands, which the gizmo moves (its Position node), in the scene's Other layer.
// Its color changing makes it again
public sealed class NoteObjects : ViewportObjectProvider<NoteData>
{
    public override List<ViewportObject> GetViewportObjects(NoteData note, ViewportContext viewportContext, PropertyNode property)
    {
        var marker = ViewportVisuals.Marker(viewportContext, note.GetOwner().FullDataPath, System.Drawing.Color.FromArgb(unchecked((int)(0xFF000000 | note.Color))));
        marker.SetPosition(new vec3(note.Position.X, note.Position.Y, note.Position.Z));
        var color = property.Find($"[data].AssetData.{nameof(NoteData.Color)}");
        return
        [
            new ViewportObject(marker, property.Path, property)
            {
                Position = property.Find($"[data].AssetData.{nameof(NoteData.Position)}"),
                Category = ViewportObjectCategory.Other,
                RenderDependencies = color != null ? [color] : [],
                Refresh = () => false,
            },
        ];
    }
}
