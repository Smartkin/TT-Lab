using System.Collections.Generic;
using GlmSharp;
using TT_Lab.AssetData.Instance;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// A path's points, each an object of its own, and the spline through them
internal sealed class PathDataObjects : ViewportObjectProvider<PathData>
{
    public override List<ViewportObject> GetViewportObjects(PathData data, ViewportContext viewportContext, PropertyNode property)
    {
        var owner = data.GetOwner();
        var viewportObjects = new List<ViewportObject>();
        var pointIdx = 0;
        foreach (var point in data.Points)
        {
            var visual = viewportContext.EditingContext.CreatePathBillboard();
            var color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Blue);
            visual.Diffuse = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * 0.5f);

            // Same size as the billboard
            var size = vec3.Ones * 2.0f;
            var offset = -vec3.Ones;
            var editableObject = new EditableObject(viewportContext.RenderContext, visual, $"{owner.FullDataPath}{pointIdx}", offset, size);
            color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.LightBlue);
            editableObject.SelectedColor = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * 0.25f);
            editableObject.UnselectedColor = visual.Diffuse;
            editableObject.SetPosition(point.ToGlm());

            var pointProperty = property.Find($"[data].AssetData.{nameof(PathData.Points)}[{pointIdx++}]")!;
            viewportObjects.Add(new ViewportObject(editableObject, pointProperty.Path, property)
            {
                Position = pointProperty,
                Category = ViewportObjectCategory.Paths,
                InspectorFocus = pointProperty,
                DuplicatedElement = pointProperty,
            });
        }

        var pointsProperty = property.Find($"[data].AssetData.{nameof(PathData.Points)}");
        if (pointsProperty == null)
        {
            return viewportObjects;
        }

        var spline = new PolylineVisual(viewportContext.RenderContext, $"{owner.FullDataPath}_SPLINE");
        spline.SetGeometry(PathGeometry.CreatePath(data.Points));
        var pointCount = data.Points.Count;
        viewportObjects.Add(new ViewportObject(spline, $"PATH_{property.Path}", property)
        {
            Category = ViewportObjectCategory.Paths,
            RenderDependencies = [pointsProperty],
            Refresh = () =>
            {
                // Every point is an object of its own, they have to be made again when points get added or removed
                if (data.Points.Count != pointCount)
                {
                    return false;
                }

                spline.SetGeometry(PathGeometry.CreatePath(data.Points));
                return true;
            }
        });

        return viewportObjects;
    }
}
