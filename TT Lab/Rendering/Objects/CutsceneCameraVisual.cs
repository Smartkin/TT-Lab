using System;
using GlmSharp;

namespace TT_Lab.Rendering.Objects;

/// <summary>
/// A cutscene's camera where its shot puts it: a frustum along its Z (the way the game's camera looks), as wide as its field of view on the
/// game's 4:3 frame, and a small body behind it, drawn with the editor's lines
/// </summary>
internal sealed class CutsceneCameraVisual(RenderContext context, string name) : Renderable(context, name), IPrimitiveRenderable
{
    private static readonly vec4 FrustumColor = new(1.0f, 0.75f, 0.25f, 1.0f);
    private static readonly vec4 SelectedColor = new(1.0f, 0.95f, 0.5f, 1.0f);
    private const float Reach = 2.5f;

    /// <summary>
    /// The field of view, radians from the frame's top to its bottom
    /// </summary>
    public volatile float FieldOfView = MathF.PI / 4;

    public volatile bool IsHighlighted;

    public void DrawPrimitives(PrimitiveRenderer renderer, FrameCamera camera)
    {
        if (!IsVisible)
        {
            return;
        }

        var world = WorldTransform;
        var color = IsHighlighted ? SelectedColor : FrustumColor;
        var height = MathF.Tan(FieldOfView / 2) * Reach;
        var width = height * AssetData.Cutscenes.CutsceneView.GameAspect;
        var apex = Point(world, vec3.Zero);
        var corners = new[]
        {
            Point(world, new vec3(-width, -height, Reach)), Point(world, new vec3(width, -height, Reach)),
            Point(world, new vec3(width, height, Reach)), Point(world, new vec3(-width, height, Reach))
        };
        for (var corner = 0; corner < corners.Length; corner++)
        {
            renderer.DrawLine(apex, corners[corner], color, 2.0f, PrimitiveLayer.WorldXRay);
            renderer.DrawLine(corners[corner], corners[(corner + 1) % corners.Length], color, 2.0f, PrimitiveLayer.WorldXRay);
        }

        // The frame's top, a triangle over it
        var top = Point(world, new vec3(0, height * 1.4f, Reach));
        renderer.DrawLine(corners[2], top, color, 2.0f, PrimitiveLayer.WorldXRay);
        renderer.DrawLine(top, corners[3], color, 2.0f, PrimitiveLayer.WorldXRay);
        var rotation = quat.FromMat3(new mat3(world)).Normalized;
        renderer.DrawBox(Point(world, new vec3(0, 0, -0.25f)), new vec3(0.2f, 0.2f, 0.25f), rotation, color with { w = 0.5f }, PrimitiveLayer.WorldXRay);
    }

    private static vec3 Point(mat4 world, vec3 local) => (world * new vec4(local, 1.0f)).xyz;
}
