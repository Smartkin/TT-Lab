using System.Collections.Generic;
using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A trigger's box with its icon
internal sealed class TriggerDataObjects : ViewportObjectProvider<TriggerData>
{
    public override List<ViewportObject> GetViewportObjects(TriggerData trigger, ViewportContext viewportContext, PropertyNode property)
    {
        var visual = BufferGeneration.GetVolumeBuffer(viewportContext.RenderContext).Model!;
        var color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Orange);
        visual.Diffuse = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * BufferGeneration.VolumeOpacity);

        // The cube goes from -1 to 1 before the trigger's scale
        var size = vec3.Ones * 2.0f;
        var offset = -vec3.Ones;
        var editableObject = new EditableObject(viewportContext.RenderContext, visual, trigger.GetOwner().FullDataPath, offset, size);
        color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Yellow);
        editableObject.SelectedColor = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * BufferGeneration.SelectedVolumeOpacity);
        editableObject.UnselectedColor = visual.Diffuse;
        editableObject.SetPosition(trigger.Position.ToGlm());
        editableObject.SetRotation(new quat(trigger.Rotation.ToRadiansGlm()));
        editableObject.SetScale(trigger.Scale.ToGlm());
        editableObject.AddChild(viewportContext.EditingContext.CreateTriggerBillboard());

        return [new ViewportObject(editableObject, $"TRIGGER_{property.Path}", property)
        {
            Position = property.Find($"[data].AssetData.{nameof(TriggerData.Position)}"),
            Rotation = property.Find($"[data].AssetData.{nameof(TriggerData.Rotation)}"),
            Scale = property.Find($"[data].AssetData.{nameof(TriggerData.Scale)}"),
            Category = ViewportObjectCategory.Triggers,
        }];
    }
}
